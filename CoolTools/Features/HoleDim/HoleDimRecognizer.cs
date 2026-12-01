using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.HoleDim
{
    /// <summary>一次识别的结果。</summary>
    public sealed class HoleDimResult
    {
        public bool Ok;
        public string Message = "";
        public readonly StringBuilder Log = new StringBuilder();

        public IModelDoc2 Model;
        public ISketch Sketch;

        /// <summary>草图原点，用来标「基准孔相对原点」的 X/Y 尺寸。可能为 null。</summary>
        public ISketchPoint OriginPoint;

        /// <summary>识别到的孔位，已按「先 X 后 Y」升序排好，[0] 即最左下基准孔。</summary>
        public readonly List<HoleDimPoint> Holes = new List<HoleDimPoint>();

        /// <summary>草图约束状态（swSketchConstrainedStatus_e），-1 表示没读到。</summary>
        public int ConstrainedStatus = -1;

        public string ConstrainedStatusText
        {
            get
            {
                if (ConstrainedStatus < 0) return "未知";
                if (ConstrainedStatus == 0) return "完全定义";
                if (ConstrainedStatus == 1) return "欠定义";
                if (ConstrainedStatus == 2) return "过定义";
                return "状态码 " + ConstrainedStatus;
            }
        }
    }

    /// <summary>
    /// 识别当前正在编辑的草图里的圆孔与圆环：
    /// 草图中的整圆在 API 里是「首尾点重合的 swSketchARC」，
    /// 圆心取 ISketchArc.GetCenterPoint2()，再通过 ModelToSketchTransform
    /// 换算成草图平面局部坐标（mm），这样原点/轴向跟草图自己一致。
    /// 同心双圆会合并成一个「圆环」孔位。
    /// </summary>
    public sealed class HoleDimRecognizer
    {
        /// <summary>整圆判定：首尾点距离小于 1e-6 m（0.001 mm）。</summary>
        private const double SamePointTol = 1e-6;

        /// <summary>同心圆归并容差（mm）。</summary>
        private const double CenterTolMm = 0.005;

        private sealed class CircleGeom
        {
            public double XMm;
            public double YMm;
            public double RadiusMm;
            public ISketchPoint Center;
        }

        public HoleDimResult Recognize(ISldWorks swApp)
        {
            HoleDimResult result = RecognizeCore(swApp);
            WriteLog(result);
            return result;
        }

        private HoleDimResult RecognizeCore(ISldWorks swApp)
        {
            var result = new HoleDimResult();

            if (swApp == null)
            {
                result.Message = "没有连接到 SOLIDWORKS。";
                return result;
            }

            try
            {
                IModelDoc2 model = swApp.IActiveDoc2 as IModelDoc2;
                result.Model = model;
                if (model == null)
                {
                    result.Message = "没有打开的文档。";
                    return result;
                }

                if (model.GetType() != (int)swDocumentTypes_e.swDocPART)
                {
                    result.Message = "当前文档不是零件，暂只支持零件草图。";
                    return result;
                }

                ISketch sketch = model.SketchManager.ActiveSketch as ISketch;
                result.Sketch = sketch;
                if (sketch == null)
                {
                    result.Message = "请先双击进入草图编辑状态，再点「识别当前草图」。";
                    return result;
                }

                IMathUtility mathUtil = swApp.GetMathUtility() as IMathUtility;
                if (mathUtil == null)
                {
                    result.Message = "无法获取 IMathUtility，不能换算草图坐标。";
                    return result;
                }

                result.Log.AppendLine("零件：" + model.GetTitle());
                result.Log.AppendLine("3D 草图：" + (sketch.Is3D() ? "是" : "否"));

                try { result.ConstrainedStatus = sketch.GetConstrainedStatus(); }
                catch { }

                result.OriginPoint = FindOriginPoint(sketch);
                if (result.OriginPoint == null) result.Log.AppendLine("未找到草图原点，基准孔将不标注到原点。");

                object raw = sketch.GetSketchSegments();
                Array segments = raw as Array;
                int segCount = segments == null ? 0 : segments.Length;
                result.Log.AppendLine("草图实体数：" + segCount);

                List<CircleGeom> circles = ReadCircles(sketch, mathUtil, segments, result.Log);
                if (circles.Count == 0)
                {
                    result.Message = "草图里没有找到整圆（圆孔或圆环），圆弧不当作孔。";
                    return result;
                }

                MergeConcentric(circles, result.Holes);
                SortByLeftBottom(result.Holes);

                int ringCount = 0;
                foreach (HoleDimPoint hole in result.Holes)
                {
                    if (hole.IsRing) ringCount++;
                }

                result.Ok = true;
                result.Message = string.Format(
                    "识别完成：{0} 个孔位（圆环 {1} 个），基准孔 #{2} 位于 ({3:F3}, {4:F3}) mm，草图{5}。",
                    result.Holes.Count, ringCount, result.Holes[0].Index,
                    result.Holes[0].XMm, result.Holes[0].YMm, result.ConstrainedStatusText);

                result.Log.AppendLine("圆实体 " + circles.Count + " 个 -> 孔位 " + result.Holes.Count +
                    " 个（圆环 " + ringCount + " 个）");
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "识别失败：" + ex.Message;
                result.Log.AppendLine(ex.ToString());
                return result;
            }
        }

        #region 读取几何

        private static List<CircleGeom> ReadCircles(ISketch sketch, IMathUtility mathUtil, Array segments, StringBuilder log)
        {
            var circles = new List<CircleGeom>();
            if (segments == null) return circles;

            int arcs = 0, skippedArc = 0;

            foreach (object item in segments)
            {
                try
                {
                    SketchSegment seg = item as SketchSegment;
                    if (seg == null) continue;
                    if (seg.GetType() != (int)swSketchSegments_e.swSketchARC) continue;

                    arcs++;

                    ISketchArc arc = seg as ISketchArc;
                    if (arc == null) continue;

                    ISketchPoint start = arc.GetStartPoint2() as ISketchPoint;
                    ISketchPoint end = arc.GetEndPoint2() as ISketchPoint;
                    if (start == null || end == null) continue;

                    double radius = arc.GetRadius();
                    if (radius <= 1e-9) continue;

                    // 首尾不重合的是圆弧（圆角、腰形孔端部等），不当作孔
                    if (!SamePoint(start, end)) { skippedArc++; continue; }

                    ISketchPoint center = arc.GetCenterPoint2() as ISketchPoint;
                    if (center == null) continue;

                    double lx, ly;
                    if (!ToSketchMm(mathUtil, sketch, center.X, center.Y, center.Z, out lx, out ly))
                    {
                        log.AppendLine("  圆心坐标换算失败，已跳过：" + center.X + ", " + center.Y);
                        continue;
                    }

                    circles.Add(new CircleGeom
                    {
                        XMm = lx,
                        YMm = ly,
                        RadiusMm = radius * 1000.0,
                        Center = center
                    });
                }
                catch (Exception ex)
                {
                    log.AppendLine("  读取实体异常：" + ex.Message);
                }
            }

            log.AppendLine("圆弧实体 " + arcs + " 个，其中非整圆跳过 " + skippedArc + " 个。");
            return circles;
        }

        /// <summary>把同心圆合并：半径大的当外圆，小的当内圆，得到一个「圆环」孔位。</summary>
        private static void MergeConcentric(List<CircleGeom> circles, List<HoleDimPoint> holes)
        {
            foreach (CircleGeom c in circles)
            {
                HoleDimPoint hit = null;
                foreach (HoleDimPoint h in holes)
                {
                    if (Math.Abs(h.XMm - c.XMm) <= CenterTolMm &&
                        Math.Abs(h.YMm - c.YMm) <= CenterTolMm)
                    {
                        hit = h;
                        break;
                    }
                }

                if (hit == null)
                {
                    holes.Add(new HoleDimPoint
                    {
                        XMm = c.XMm,
                        YMm = c.YMm,
                        OuterRadiusMm = c.RadiusMm,
                        CenterPoint = c.Center
                    });
                }
                else if (c.RadiusMm > hit.OuterRadiusMm)
                {
                    hit.InnerRadiusMm = hit.OuterRadiusMm;
                    hit.OuterRadiusMm = c.RadiusMm;
                }
                else if (c.RadiusMm > hit.InnerRadiusMm)
                {
                    hit.InnerRadiusMm = c.RadiusMm;
                }
            }
        }

        /// <summary>先按 X 升序、X 相同再按 Y 升序：第一个就是最左下角，作为尺寸链基准。</summary>
        private static void SortByLeftBottom(List<HoleDimPoint> holes)
        {
            holes.Sort(delegate (HoleDimPoint a, HoleDimPoint b)
            {
                int c = a.XMm.CompareTo(b.XMm);
                return c != 0 ? c : a.YMm.CompareTo(b.YMm);
            });

            for (int i = 0; i < holes.Count; i++)
            {
                holes[i].Index = i + 1;
                holes[i].IsBase = (i == 0);
            }
        }

        private static ISketchPoint FindOriginPoint(ISketch sketch)
        {
            try
            {
                object raw = sketch.GetSketchPoints2();
                Array points = raw as Array;
                if (points == null) return null;

                foreach (object item in points)
                {
                    ISketchPoint p = item as ISketchPoint;
                    if (p == null) continue;
                    if (p.Type == (int)swSketchPointType_e.swSketchPointType_Origin) return p;
                }
            }
            catch
            {
                // 拿不到原点不影响识别，只是基准尺寸改标到孔之间的链
            }
            return null;
        }

        #endregion

        #region 坐标换算

        /// <summary>模型坐标（米）-> 草图平面局部坐标（mm）。</summary>
        internal static bool ToSketchMm(IMathUtility mathUtil, ISketch sketch,
            double x, double y, double z, out double sxMm, out double syMm)
        {
            sxMm = x * 1000.0;
            syMm = y * 1000.0;

            try
            {
                MathTransform xform = sketch.ModelToSketchTransform as MathTransform;
                if (xform == null) return false;

                MathPoint model = mathUtil.CreatePoint(new double[] { x, y, z }) as MathPoint;
                if (model == null) return false;

                MathPoint local = model.MultiplyTransform(xform) as MathPoint;
                if (local == null) return false;

                double[] data = local.ArrayData as double[];
                if (data == null || data.Length < 2) return false;

                sxMm = data[0] * 1000.0;
                syMm = data[1] * 1000.0;
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>草图平面局部坐标（mm）-> 模型坐标（米），AddDimension2 要模型坐标。</summary>
        internal static bool ToModelMeters(IMathUtility mathUtil, ISketch sketch,
            double sxMm, double syMm, out double x, out double y, out double z)
        {
            x = sxMm / 1000.0;
            y = syMm / 1000.0;
            z = 0.0;

            try
            {
                MathTransform xform = sketch.ModelToSketchTransform as MathTransform;
                if (xform == null) return false;

                MathTransform inverse = xform.Inverse() as MathTransform;
                if (inverse == null) return false;

                MathPoint local = mathUtil.CreatePoint(new double[] { sxMm / 1000.0, syMm / 1000.0, 0.0 }) as MathPoint;
                if (local == null) return false;

                MathPoint model = local.MultiplyTransform(inverse) as MathPoint;
                if (model == null) return false;

                double[] data = model.ArrayData as double[];
                if (data == null || data.Length < 3) return false;

                x = data[0];
                y = data[1];
                z = data[2];
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool SamePoint(ISketchPoint a, ISketchPoint b)
        {
            double dx = a.X - b.X;
            double dy = a.Y - b.Y;
            double dz = a.Z - b.Z;
            return dx * dx + dy * dy + dz * dz < SamePointTol * SamePointTol;
        }

        #endregion

        private static void WriteLog(HoleDimResult result)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "CoolTools_holeDim.log");
                using (var writer = new StreamWriter(path, true, Encoding.UTF8))
                {
                    writer.WriteLine("==== " + DateTime.Now.ToString("HH:mm:ss") + " ====");
                    writer.Write(result.Log.ToString());
                    writer.WriteLine("result: " + result.Message);
                }
            }
            catch
            {
                // 写日志失败不影响功能
            }
        }
    }
}
