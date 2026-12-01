using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HoleDim
{
    /// <summary>尺寸链生成参数。</summary>
    public sealed class HoleDimOptions
    {
        /// <summary>Y 方向相差多少 mm 以内算同一行。用于把孔分成水平方向的若干排。</summary>
        public double RowToleranceMm = 0.5;

        /// <summary>水平（X）尺寸线离孔中心的距离，mm。</summary>
        public double XOffsetMm = 12.0;

        /// <summary>垂直（Y）尺寸线离孔中心的距离，mm。</summary>
        public double YOffsetMm = 12.0;

        /// <summary>是否把基准孔标到草图原点（X、Y 各一个尺寸）。</summary>
        public bool DimensionToOrigin = true;
    }

    public sealed class HoleDimBuildResult
    {
        public bool Ok;
        public string Message = "";
        public readonly StringBuilder Log = new StringBuilder();
        public int Added;
        public int Skipped;
        public int Failed;
    }

    /// <summary>
    /// 按「最左下角孔为基准、相邻孔依次串联」生成草图尺寸链：
    ///   1. 基准孔 -> 草图原点：X、Y 两个尺寸；
    ///   2. 每一排孔内，从左到右逐段标水平尺寸（A→B→C）；
    ///   3. 相邻两排之间，排首孔相对上一排排首孔标竖直尺寸。
    /// 全部用 AddDimension2 加在草图里，是真正的草图尺寸（可编辑、可驱动几何）。
    /// </summary>
    public sealed class HoleDimBuilder
    {
        /// <summary>尺寸最小可标注差值（mm），差太小的方向直接跳过，否则 SolidWorks 会生成 0 值尺寸。</summary>
        private const double MinDeltaMm = 0.001;

        public HoleDimBuildResult Build(ISldWorks swApp, HoleDimResult rec, HoleDimOptions options)
        {
            HoleDimBuildResult result = BuildCore(swApp, rec, options);
            WriteLog(result);
            return result;
        }

        private HoleDimBuildResult BuildCore(ISldWorks swApp, HoleDimResult rec, HoleDimOptions options)
        {
            var result = new HoleDimBuildResult();

            if (swApp == null || rec == null || rec.Model == null || rec.Sketch == null)
            {
                result.Message = "没有可标注的草图，请先识别当前草图。";
                return result;
            }

            if (rec.Holes.Count == 0)
            {
                result.Message = "没有识别到孔位。";
                return result;
            }

            // 已完全定义 / 过定义的草图再加尺寸必然冲突，直接拦住，避免把草图搞乱
            if (rec.ConstrainedStatus == 2)
            {
                result.Message = "草图已经过定义，无法再加尺寸链。请先删除多余约束。";
                return result;
            }
            if (rec.ConstrainedStatus == 0)
            {
                result.Message = "草图已经完全定义，说明孔位已有尺寸。请先删掉已有尺寸，或在未标注的草图上使用。";
                return result;
            }

            try
            {
                IModelDoc2 model = rec.Model;
                ISketch sketch = rec.Sketch;
                IMathUtility mathUtil = swApp.GetMathUtility() as IMathUtility;
                if (mathUtil == null)
                {
                    result.Message = "无法获取 IMathUtility。";
                    return result;
                }

                model.ClearSelection2(true);

                HoleDimPoint baseHole = rec.Holes[0];
                List<List<HoleDimPoint>> rows = GroupRows(rec.Holes, options.RowToleranceMm);
                MoveBaseRowFirst(rows, baseHole);

                result.Log.AppendLine("孔位分 " + rows.Count + " 排，基准孔 #" + baseHole.Index +
                    " 在 (" + baseHole.XMm.ToString("F3", CultureInfo.InvariantCulture) + ", " +
                    baseHole.YMm.ToString("F3", CultureInfo.InvariantCulture) + ") mm");

                // 1. 基准孔 -> 草图原点
                if (options.DimensionToOrigin && rec.OriginPoint != null)
                {
                    double ox, oy;
                    if (!HoleDimRecognizer.ToSketchMm(mathUtil, sketch,
                            rec.OriginPoint.X, rec.OriginPoint.Y, rec.OriginPoint.Z, out ox, out oy))
                    {
                        ox = 0.0;
                        oy = 0.0;
                    }

                    AddLinear(model, sketch, mathUtil, result,
                        baseHole.CenterPoint, baseHole.XMm, baseHole.YMm,
                        rec.OriginPoint, ox, oy,
                        true, options.XOffsetMm, true,
                        "基准孔# " + baseHole.Index + " -> 原点 X");

                    AddLinear(model, sketch, mathUtil, result,
                        baseHole.CenterPoint, baseHole.XMm, baseHole.YMm,
                        rec.OriginPoint, ox, oy,
                        false, options.YOffsetMm, false,
                        "基准孔# " + baseHole.Index + " -> 原点 Y");
                }
                else if (options.DimensionToOrigin)
                {
                    result.Log.AppendLine("未找到草图原点，跳过基准孔到原点的尺寸。");
                }

                // 2. 每排内部：从左到右串联
                for (int r = 0; r < rows.Count; r++)
                {
                    List<HoleDimPoint> row = rows[r];

                    for (int j = 1; j < row.Count; j++)
                    {
                        HoleDimPoint a = row[j - 1];
                        HoleDimPoint b = row[j];
                        AddLinear(model, sketch, mathUtil, result,
                            a.CenterPoint, a.XMm, a.YMm,
                            b.CenterPoint, b.XMm, b.YMm,
                            true, options.XOffsetMm, true,
                            "第" + (r + 1) + "排 # " + a.Index + " -> # " + b.Index + " X");
                    }
                }

                // 3. 相邻两排：排首孔之间标竖直尺寸，X 不同时补水平尺寸
                for (int r = 1; r < rows.Count; r++)
                {
                    HoleDimPoint prev = rows[r - 1][0];
                    HoleDimPoint cur = rows[r][0];

                    AddLinear(model, sketch, mathUtil, result,
                        prev.CenterPoint, prev.XMm, prev.YMm,
                        cur.CenterPoint, cur.XMm, cur.YMm,
                        false, options.YOffsetMm, false,
                        "第" + r + "排->第" + (r + 1) + "排 # " + prev.Index + " -> # " + cur.Index + " Y");

                    AddLinear(model, sketch, mathUtil, result,
                        prev.CenterPoint, prev.XMm, prev.YMm,
                        cur.CenterPoint, cur.XMm, cur.YMm,
                        true, options.XOffsetMm, true,
                        "第" + r + "排->第" + (r + 1) + "排 # " + prev.Index + " -> # " + cur.Index + " X");
                }

                model.ClearSelection2(true);

                result.Ok = result.Added > 0;
                result.Message = string.Format(
                    "尺寸链生成完成：新增 {0} 个尺寸，跳过 {1} 个，失败 {2} 个。草图当前{3}。",
                    result.Added, result.Skipped, result.Failed, ReadStatusText(sketch));
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "生成尺寸链失败：" + ex.Message;
                result.Log.AppendLine(ex.ToString());
                return result;
            }
        }

        #region 排序

        /// <summary>按 Y 把孔分排（Y 差在容差内算同一排），排内按 X 升序。</summary>
        private static List<List<HoleDimPoint>> GroupRows(List<HoleDimPoint> holes, double toleranceMm)
        {
            double tol = toleranceMm > 0 ? toleranceMm : 0.001;

            var sorted = new List<HoleDimPoint>(holes);
            sorted.Sort(delegate (HoleDimPoint a, HoleDimPoint b)
            {
                int c = a.YMm.CompareTo(b.YMm);
                return c != 0 ? c : a.XMm.CompareTo(b.XMm);
            });

            var rows = new List<List<HoleDimPoint>>();
            foreach (HoleDimPoint hole in sorted)
            {
                if (rows.Count == 0 || Math.Abs(hole.YMm - rows[rows.Count - 1][0].YMm) > tol)
                {
                    rows.Add(new List<HoleDimPoint>());
                }
                rows[rows.Count - 1].Add(hole);
            }

            foreach (List<HoleDimPoint> row in rows)
            {
                row.Sort(delegate (HoleDimPoint a, HoleDimPoint b) { return a.XMm.CompareTo(b.XMm); });
            }

            return rows;
        }

        /// <summary>把基准孔所在的排移到最前，保证尺寸链从最左下角开始。</summary>
        private static void MoveBaseRowFirst(List<List<HoleDimPoint>> rows, HoleDimPoint baseHole)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (!rows[i].Contains(baseHole)) continue;
                if (i == 0) return;

                List<HoleDimPoint> row = rows[i];
                rows.RemoveAt(i);
                rows.Insert(0, row);
                return;
            }
        }

        #endregion

        #region 加尺寸

        /// <summary>
        /// 在草图里加一个线性尺寸。horizontal=true 标 X 距离，false 标 Y 距离。
        /// 坐标全部是草图平面局部坐标（mm），内部再换算成 AddDimension2 需要的模型坐标（米）。
        /// </summary>
        private static void AddLinear(IModelDoc2 model, ISketch sketch, IMathUtility mathUtil,
            HoleDimBuildResult result,
            ISketchPoint pa, double ax, double ay,
            ISketchPoint pb, double bx, double by,
            bool horizontal, double offsetMm, bool placeBelow, string tag)
        {
            double minX = Math.Min(ax, bx), maxX = Math.Max(ax, bx);
            double minY = Math.Min(ay, by), maxY = Math.Max(ay, by);

            double placeX, placeY;
            if (horizontal)
            {
                if (maxX - minX <= MinDeltaMm)
                {
                    result.Skipped++;
                    result.Log.AppendLine("跳过（X 相同）：" + tag);
                    return;
                }
                placeX = (minX + maxX) / 2.0;
                placeY = placeBelow ? minY - offsetMm : maxY + offsetMm;
            }
            else
            {
                if (maxY - minY <= MinDeltaMm)
                {
                    result.Skipped++;
                    result.Log.AppendLine("跳过（Y 相同）：" + tag);
                    return;
                }
                placeY = (minY + maxY) / 2.0;
                placeX = minX - offsetMm;
            }

            double mx, my, mz;
            if (!HoleDimRecognizer.ToModelMeters(mathUtil, sketch, placeX, placeY, out mx, out my, out mz))
            {
                result.Failed++;
                result.Log.AppendLine("失败（坐标换算）：" + tag);
                return;
            }

            model.ClearSelection2(true);

            if (!SelectPoint(model, pa))
            {
                result.Failed++;
                result.Log.AppendLine("失败（选不中第一个点）：" + tag);
                model.ClearSelection2(true);
                return;
            }

            if (!SelectPoint(model, pb))
            {
                result.Failed++;
                result.Log.AppendLine("失败（选不中第二个点）：" + tag);
                model.ClearSelection2(true);
                return;
            }

            try
            {
                object disp = model.AddDimension2(mx, my, mz);
                if (disp == null)
                {
                    result.Failed++;
                    result.Log.AppendLine("失败（AddDimension2 返回空）：" + tag);
                }
                else
                {
                    result.Added++;
                    result.Log.AppendLine("已加尺寸：" + tag + " = " +
                        (horizontal ? (maxX - minX) : (maxY - minY)).ToString("F3", CultureInfo.InvariantCulture) + " mm");
                }
            }
            catch (Exception ex)
            {
                result.Failed++;
                result.Log.AppendLine("失败（" + ex.Message + "）：" + tag);
            }
            finally
            {
                model.ClearSelection2(true);
            }
        }

        private static bool SelectPoint(IModelDoc2 model, ISketchPoint point)
        {
            if (point == null) return false;

            try
            {
                if (point.Select4(true, null)) return true;
            }
            catch
            {
                // Select4 对某些圆心点会失败，退回按坐标选择
            }

            try
            {
                return model.Extension.SelectByID2("", "SKETCHPOINT",
                    point.X, point.Y, point.Z, true, 0, null, 0);
            }
            catch
            {
                return false;
            }
        }

        #endregion

        private static string ReadStatusText(ISketch sketch)
        {
            try
            {
                int status = sketch.GetConstrainedStatus();
                if (status == 0) return "完全定义";
                if (status == 1) return "欠定义";
                if (status == 2) return "过定义";
                return "状态码 " + status;
            }
            catch
            {
                return "状态未知";
            }
        }

        private static void WriteLog(HoleDimBuildResult result)
        {
            try
            {
                string path = Path.Combine(Path.GetTempPath(), "CoolTools_holeDimBuild.log");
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
