using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.CopperTube
{
    /// <summary>草图几何统计，用于比对差异时给人看的说明。</summary>
    public sealed class SketchStats
    {
        public int LineCount;
        public int ArcCount;
        public double FirstArcRadiusMm;
        public bool Found3DSketch;
    }

    /// <summary>
    /// 把零件里“实际存在的几何”压成一段规范化文本，供指纹比对。
    /// 与设计文档无关：人为拖动端点、改圆弧半径、改扫描直径都会改变这段文本。
    /// 段序不稳定，所以统一排序后再拼接，保证同样几何得到同样文本。
    /// </summary>
    public static class SketchGeometry
    {
        public static string Snapshot(IModelDoc2 model, StringBuilder log)
        {
            if (model == null) return "";

            var tokens = new List<string>();
            ISketch sketch = Find3DSketch(model);
            if (sketch != null)
            {
                ReadSegmentTokens(sketch, tokens);
                tokens.Sort(StringComparer.Ordinal);
            }
            else if (log != null)
            {
                log.AppendLine("指纹：没有找到 3D 草图。");
            }

            string sweep = SweepText(model);
            var sb = new StringBuilder();
            sb.Append("SK=").Append(string.Join("|", tokens.ToArray()));
            if (!string.IsNullOrEmpty(sweep))
            {
                sb.Append(";SW=").Append(sweep);
            }
            return sb.ToString();
        }

        public static SketchStats GetStats(IModelDoc2 model)
        {
            var stats = new SketchStats();
            ISketch sketch = Find3DSketch(model);
            if (sketch == null) return stats;

            stats.Found3DSketch = true;
            List<string> tokens = new List<string>();
            ReadSegmentTokens(sketch, tokens);
            foreach (string token in tokens)
            {
                if (token.StartsWith("L:", StringComparison.Ordinal)) stats.LineCount++;
                else stats.ArcCount++;
            }

            object raw = sketch.GetSketchSegments();
            Array arr = raw as Array;
            if (arr != null)
            {
                foreach (object item in arr)
                {
                    ISketchArc arc = item as ISketchArc;
                    if (arc == null) continue;
                    stats.FirstArcRadiusMm = Mm(arc.GetRadius());
                    break;
                }
            }
            return stats;
        }

        public static ISketch Find3DSketch(IModelDoc2 model)
        {
            if (model == null) return null;
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                try
                {
                    string type = feat.GetTypeName2() ?? "";
                    string name = feat.Name ?? "";
                    if (type.IndexOf("Sketch", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("草图", StringComparison.Ordinal) >= 0)
                    {
                        ISketch sketch = feat.GetSpecificFeature2() as ISketch;
                        if (sketch == null) sketch = feat.GetSpecificFeature() as ISketch;
                        if (sketch != null && sketch.Is3D()) return sketch;
                    }
                }
                catch
                {
                    // 忽略单个特征的读取异常
                }
                feat = feat.IGetNextFeature();
            }
            return null;
        }

        /// <summary>扫描特征的圆形轮廓直径与薄壁厚度（读不到就不参与指纹）。</summary>
        public static string SweepText(IModelDoc2 model)
        {
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                try
                {
                    string type = feat.GetTypeName2() ?? "";
                    if (type.IndexOf("Sweep", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        ISweepFeatureData data = feat.GetDefinition() as ISweepFeatureData;
                        if (data != null)
                        {
                            string od = "?";
                            string wall = "?";
                            try
                            {
                                if (data.CircularProfileDiameter > 1e-9)
                                    od = DesignRecord.F(Mm(data.CircularProfileDiameter));
                            }
                            catch { }
                            try
                            {
                                double w = data.GetWallThickness(true);
                                if (w > 1e-9) wall = DesignRecord.F(Mm(w));
                            }
                            catch { }
                            return "od=" + od + ",w=" + wall;
                        }
                    }
                }
                catch { }
                feat = feat.IGetNextFeature();
            }
            return "";
        }

        private static void ReadSegmentTokens(ISketch sketch, List<string> tokens)
        {
            object raw = sketch.GetSketchSegments();
            Array arr = raw as Array;
            if (arr == null) return;

            foreach (object item in arr)
            {
                SketchSegment seg = item as SketchSegment;
                if (seg == null) continue;

                ISketchLine line = seg as ISketchLine;
                if (line != null)
                {
                    V3 a = PointOf(line.GetStartPoint2() as ISketchPoint);
                    V3 b = PointOf(line.GetEndPoint2() as ISketchPoint);
                    tokens.Add("L:" + Ordered(a, b));
                    continue;
                }

                ISketchArc arc = seg as ISketchArc;
                if (arc != null)
                {
                    V3 a = PointOf(arc.GetStartPoint2() as ISketchPoint);
                    V3 b = PointOf(arc.GetEndPoint2() as ISketchPoint);
                    V3 c = PointOf(arc.GetCenterPoint2() as ISketchPoint);
                    tokens.Add("A:" + Ordered(a, b) +
                        ";c=" + DesignRecord.F(Mm(c.X)) + "," + DesignRecord.F(Mm(c.Y)) + "," + DesignRecord.F(Mm(c.Z)) +
                        ";r=" + DesignRecord.F(Mm(arc.GetRadius())));
                }
            }
        }

        private struct V3
        {
            public double X, Y, Z;
            public V3(double x, double y, double z) { X = x; Y = y; Z = z; }
        }

        private static V3 PointOf(ISketchPoint p)
        {
            return p == null ? new V3(0, 0, 0) : new V3(p.X, p.Y, p.Z);
        }

        /// <summary>两个端点按坐标排序后拼接，消除方向差异。</summary>
        private static string Ordered(V3 a, V3 b)
        {
            string sa = DesignRecord.F(Mm(a.X)) + "," + DesignRecord.F(Mm(a.Y)) + "," + DesignRecord.F(Mm(a.Z));
            string sb = DesignRecord.F(Mm(b.X)) + "," + DesignRecord.F(Mm(b.Y)) + "," + DesignRecord.F(Mm(b.Z));
            return string.CompareOrdinal(sa, sb) <= 0 ? sa + ">" + sb : sb + ">" + sa;
        }

        public static double Mm(double meters)
        {
            return Math.Round(meters * 1000.0, 4);
        }
    }
}
