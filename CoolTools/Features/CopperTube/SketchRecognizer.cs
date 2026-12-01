using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.CopperTube
{
    public sealed class RecognizedTube
    {
        public bool Ok;
        public string Message = "";
        public readonly StringBuilder Log = new StringBuilder();
        public readonly List<TubePoint> Points = new List<TubePoint>();
        public double BendRadiusMm = 15.0;
        public double OuterDiameterMm = 12.0;
        public double WallThicknessMm = 1.0;

        /// <summary>设计文档校验状态：Verified = 插件生成且未改动。</summary>
        public DesignStatus DesignStatus = DesignStatus.None;
        public string DesignMessage = "";
        public DesignCheck DesignCheck;
        public DesignRecord Record;
    }

    /// <summary>
    /// 从当前零件里的 3D 草图反推点位：
    /// 直线段是圆角后的切线，圆弧两侧直线的交点就是原始拐点。
    /// </summary>
    public sealed class SketchRecognizer
    {
        private const double Tol = 1e-6;

        private struct V3
        {
            public double X, Y, Z;
            public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        }

        private sealed class Seg
        {
            public int Type;
            public V3 Start;
            public V3 End;
            public V3 Center;
            public double Radius;
        }

        public RecognizedTube Recognize(ISldWorks swApp)
        {
            return Recognize(swApp, swApp == null ? null : swApp.IActiveDoc2 as IModelDoc2);
        }

        public RecognizedTube Recognize(ISldWorks swApp, IModelDoc2 targetModel)
        {
            RecognizedTube result = RecognizeCore(swApp, targetModel);
            try
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CopperTubeAddIn_recognize.log");
                using (var writer = new System.IO.StreamWriter(path, true, Encoding.UTF8))
                {
                    writer.WriteLine("==== " + DateTime.Now.ToString("HH:mm:ss") + " ====");
                    writer.Write(result.Log.ToString());
                    writer.WriteLine("result: " + result.Message);
                }
            }
            catch { }
            return result;
        }

        private RecognizedTube RecognizeCore(ISldWorks swApp, IModelDoc2 targetModel)
        {
            var result = new RecognizedTube();
            if (swApp == null)
            {
                result.Message = "没有连接到 SOLIDWORKS。";
                return result;
            }

            try
            {
                IModelDoc2 model = targetModel;
                result.Log.AppendLine("当前文档: " + (model == null ? "无" : model.GetTitle()));
                if (model == null)
                {
                    result.Message = "没有打开的零件。";
                    return result;
                }

                // 1) 设计文档优先：尺寸链与绝对坐标都在里面，可以原样恢复（并校验指纹）
                DesignRecord record = DesignStore.Load(model, result.Log);
                if (record != null && record.Points != null && record.Points.Count >= 2)
                {
                    result.Record = record;
                    result.Points.AddRange(record.ToTubePoints());
                    result.BendRadiusMm = record.BendRadiusMm;
                    result.OuterDiameterMm = record.OuterDiameterMm;
                    result.WallThicknessMm = record.WallThicknessMm;

                    DesignCheck check = DesignStore.Verify(model, record);
                    result.DesignCheck = check;
                    result.DesignStatus = check.Status;
                    result.DesignMessage = check.Message;
                    result.Log.AppendLine(check.Message);
                    foreach (string line in check.Details)
                    {
                        result.Log.AppendLine("  " + line);
                    }

                    result.Ok = true;
                    result.Message = "已从设计文档恢复 " + result.Points.Count + " 个点位（指纹 " +
                        DesignRecord.ShortHash(check.StoredHash) + "）。";
                    return result;
                }

                result.Log.AppendLine("没有设计文档，按 3D 草图几何反推点位。");

                ISketch sketch = Find3DSketch(model, result.Log);
                if (sketch == null)
                {
                    result.Message = "当前零件中找不到 3D 草图。";
                    return result;
                }

                List<Seg> segments = ReadSegments(sketch);
                if (segments.Count == 0)
                {
                    result.Message = "3D 草图里没有线段或圆弧。";
                    return result;
                }

                List<V3> absolute = RestoreVertices(segments);
                if (absolute.Count < 2)
                {
                    result.Message = "无法从草图还原点位。";
                    return result;
                }

                // 绝对坐标(米) -> 相对上一点的偏移(mm)
                for (int i = 0; i < absolute.Count; i++)
                {
                    V3 rel = i == 0
                        ? new V3(0, 0, 0)
                        : new V3(
                            (absolute[i].X - absolute[i - 1].X) * 1000.0,
                            (absolute[i].Y - absolute[i - 1].Y) * 1000.0,
                            (absolute[i].Z - absolute[i - 1].Z) * 1000.0);
                    result.Points.Add(new TubePoint(rel.X, rel.Y, rel.Z));
                }

                foreach (Seg s in segments)
                {
                    if (s.Type != (int)swSketchSegments_e.swSketchARC) continue;
                    result.BendRadiusMm = s.Radius * 1000.0;
                    break;
                }

                ReadSweepParameters(model, result);
                result.DesignStatus = DesignStatus.None;
                result.DesignMessage = "没有设计文档：该零件不是 Cool Tools 生成的。" +
                    "点位由几何反推（相邻直线交点 = 原始拐点），坐标可信但没有可校验的指纹。";
                result.Ok = true;
                result.Message = "识别完成：" + result.Points.Count + " 个点位（几何反推，无设计文档）。";
                result.Log.AppendLine("从 3D 草图识别到 " + segments.Count + " 个实体，还原 " +
                    result.Points.Count + " 个点位。");
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "识别失败：" + ex.Message;
                result.Log.AppendLine(result.Message);
                return result;
            }
        }

        // 旧版本只用 CT_Points 保存点位，现在统一由 DesignStore 读取（含 legacy 兼容），这里不再重复实现。

        private static ISketch Find3DSketch(IModelDoc2 model, StringBuilder log)
        {
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                try
                {
                    string type = feat.GetTypeName2();
                    string name = feat.Name;
                    log.AppendLine("特征: " + name + " | type=" + type);

                    if (type.IndexOf("Sketch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("草图", StringComparison.Ordinal) >= 0)
                    {
                        ISketch sketch = feat.GetSpecificFeature2() as ISketch;
                        if (sketch == null) sketch = feat.GetSpecificFeature() as ISketch;
                        if (sketch != null)
                        {
                            log.AppendLine("  草图 Is3D=" + sketch.Is3D() + ", 实体数=" +
                                (sketch.GetSketchSegments() as Array == null ? 0 :
                                 ((Array)sketch.GetSketchSegments()).Length));
                            if (sketch.Is3D()) return sketch;
                        }
                    }
                }
                catch (Exception ex)
                {
                    log.AppendLine("  特征读取异常: " + ex.Message);
                }

                feat = feat.IGetNextFeature();
            }
            return null;
        }

        private static List<Seg> ReadSegments(ISketch sketch)
        {
            var list = new List<Seg>();
            object raw = sketch.GetSketchSegments();
            Array arr = raw as Array;
            if (arr == null) return list;

            foreach (object item in arr)
            {
                SketchSegment seg = item as SketchSegment;
                if (seg == null) continue;
                int type = seg.GetType();

                if (type == (int)swSketchSegments_e.swSketchLINE)
                {
                    ISketchLine line = seg as ISketchLine;
                    if (line == null) continue;
                    list.Add(new Seg
                    {
                        Type = type,
                        Start = PointOf(line.GetStartPoint2() as ISketchPoint),
                        End = PointOf(line.GetEndPoint2() as ISketchPoint)
                    });
                }
                else if (type == (int)swSketchSegments_e.swSketchARC)
                {
                    ISketchArc arc = seg as ISketchArc;
                    if (arc == null) continue;
                    list.Add(new Seg
                    {
                        Type = type,
                        Start = PointOf(arc.GetStartPoint2() as ISketchPoint),
                        End = PointOf(arc.GetEndPoint2() as ISketchPoint),
                        Center = PointOf(arc.GetCenterPoint2() as ISketchPoint),
                        Radius = arc.GetRadius()
                    });
                }
            }
            return list;
        }

        private static V3 PointOf(ISketchPoint p)
        {
            if (p == null) return new V3(0, 0, 0);
            return new V3(p.X, p.Y, p.Z);
        }

        private static List<V3> RestoreVertices(List<Seg> segments)
        {
            var result = new List<V3>();

            // 先按首尾相接重排（API 返回顺序通常已是创建顺序）
            List<Seg> ordered = OrderChain(segments);

            var corners = new List<V3>();
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ordered[i].Type != (int)swSketchSegments_e.swSketchARC) continue;
                if (i == 0 || i >= ordered.Count - 1) continue;
                Seg prev = ordered[i - 1];
                Seg next = ordered[i + 1];
                if (prev.Type != (int)swSketchSegments_e.swSketchLINE ||
                    next.Type != (int)swSketchSegments_e.swSketchLINE) continue;

                corners.Add(Intersect(prev.Start, prev.End, next.Start, next.End));
            }

            if (corners.Count > 0)
            {
                result.Add(ordered[0].Start);
                result.AddRange(corners);
                result.Add(ordered[ordered.Count - 1].End);
            }
            else
            {
                result.Add(ordered[0].Start);
                foreach (Seg s in ordered)
                {
                    if (s.Type == (int)swSketchSegments_e.swSketchLINE) result.Add(s.End);
                }
            }

            return result;
        }

        private static List<Seg> OrderChain(List<Seg> segments)
        {
            var used = new bool[segments.Count];
            var ordered = new List<Seg>();

            int index = 0;
            for (int i = 0; i < segments.Count; i++)
            {
                bool isStart = true;
                for (int j = 0; j < segments.Count; j++)
                {
                    if (i == j) continue;
                    if (Near(segments[i].Start, segments[j].End)) { isStart = false; break; }
                }
                if (isStart) { index = i; break; }
            }

            ordered.Add(segments[index]);
            used[index] = true;

            while (ordered.Count < segments.Count)
            {
                V3 tail = ordered[ordered.Count - 1].End;
                int found = -1;
                for (int i = 0; i < segments.Count; i++)
                {
                    if (used[i]) continue;
                    if (Near(segments[i].Start, tail)) { found = i; break; }
                }
                if (found < 0)
                {
                    for (int i = 0; i < segments.Count; i++)
                    {
                        if (!used[i]) { found = i; break; }
                    }
                }
                if (found < 0) break;
                ordered.Add(segments[found]);
                used[found] = true;
            }

            return ordered;
        }

        private static V3 Intersect(V3 p1, V3 p2, V3 q1, V3 q2)
        {
            V3 d1 = new V3(p2.X - p1.X, p2.Y - p1.Y, p2.Z - p1.Z);
            V3 d2 = new V3(q2.X - q1.X, q2.Y - q1.Y, q2.Z - q1.Z);
            V3 n = Cross(d1, d2);
            double n2 = Dot(n, n);
            if (n2 < 1e-18) return new V3((p2.X + q1.X) / 2, (p2.Y + q1.Y) / 2, (p2.Z + q1.Z) / 2);

            V3 w = new V3(q1.X - p1.X, q1.Y - p1.Y, q1.Z - p1.Z);
            double t = Dot(Cross(w, d2), n) / n2;
            return new V3(p1.X + d1.X * t, p1.Y + d1.Y * t, p1.Z + d1.Z * t);
        }

        private static void ReadSweepParameters(IModelDoc2 model, RecognizedTube result)
        {
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                try
                {
                    string type = feat.GetTypeName2();
                    if (type == "Sweep" || type == "Swept" || type.Contains("Sweep"))
                    {
                        ISweepFeatureData data = feat.GetDefinition() as ISweepFeatureData;
                        if (data != null)
                        {
                            if (data.CircularProfileDiameter > 1e-9)
                                result.OuterDiameterMm = data.CircularProfileDiameter * 1000.0;
                            double wall = data.GetWallThickness(true);
                            if (wall > 1e-9) result.WallThicknessMm = wall * 1000.0;
                            result.Log.AppendLine("识别到扫描参数：外径 " +
                                result.OuterDiameterMm.ToString("F2") + " mm，壁厚 " +
                                result.WallThicknessMm.ToString("F2") + " mm。");
                            return;
                        }
                    }
                }
                catch { }
                feat = feat.IGetNextFeature();
            }
            result.Log.AppendLine("未识别到扫描参数，保留当前界面数值。");
        }

        private static bool Near(V3 a, V3 b)
        {
            double dx = a.X - b.X, dy = a.Y - b.Y, dz = a.Z - b.Z;
            return dx * dx + dy * dy + dz * dz < Tol * Tol;
        }

        private static V3 Cross(V3 a, V3 b)
        {
            return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

        private static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }
    }
}
