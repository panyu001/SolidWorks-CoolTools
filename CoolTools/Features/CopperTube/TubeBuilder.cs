using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.CopperTube
{
    public sealed class BuildResult
    {
        public bool Ok;
        public string Message = "";
        public readonly StringBuilder Log = new StringBuilder();

        /// <summary>生成后立刻做一次指纹校验的结果。</summary>
        public DesignStatus DesignStatus = DesignStatus.None;
        public string DesignMessage = "";
        public string DesignHash = "";
        public DesignCheck Check;
    }

    /// <summary>
    /// 铜管件建模核心：
    ///   1. 相对坐标 -> 绝对坐标（mm -> m）
    ///   2. 计算每个拐角的相切圆角（切点 + 圆心）
    ///   3. 画 3D 草图（直线 + 圆弧）
    ///   4. 在起始段垂直基准面上画双圆轮廓（外径 / 内径）
    ///   5. 扫描成铜管
    /// </summary>
    public sealed class TubeBuilder
    {
        private const double MmToM = 0.001;
        private const double Eps = 1e-9;

        /// <summary>
        /// 生成前预检：确认每个拐角都能算出有效相切圆弧、每段线容得下两端切点距离。
        /// 返回 null 表示通过；否则返回可直接显示的中文错误。
        /// </summary>
        public static string ValidateGeometry(IList<TubePoint> points, double radiusMm)
        {
            if (points == null || points.Count < 2)
                return "至少需要 2 个点位。";
            if (radiusMm <= 0)
                return "弯曲半径必须大于 0。";

            int n = points.Count;
            var pts = new V3[n];
            double ax = 0, ay = 0, az = 0;
            pts[0] = new V3(0, 0, 0);
            for (int i = 1; i < n; i++)
            {
                ax += points[i].X;
                ay += points[i].Y;
                az += points[i].Z;
                pts[i] = new V3(ax, ay, az);
            }

            var dirs = new V3[n - 1];
            var lengths = new double[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                V3 d = Sub(pts[i + 1], pts[i]);
                double len = Len(d);
                if (len < 1e-6)
                {
                    return string.Format("第 {0} 点与第 {1} 点重合，无法生成路径。", i + 1, i + 2);
                }
                lengths[i] = len;
                dirs[i] = Mul(d, 1.0 / len);
            }

            var trim = new double[n];
            for (int i = 1; i < n - 1; i++)
            {
                double cos = Dot(dirs[i - 1], dirs[i]);
                cos = Math.Max(-1.0, Math.Min(1.0, cos));
                double phi = Math.Acos(cos);

                if (phi < 1e-4)
                {
                    continue;
                }
                if (phi > Math.PI - 1e-4)
                {
                    return string.Format("第 {0} 点是 180° 折返，无法生成有效相切圆弧。请调整该点位。", i + 1);
                }

                double t = radiusMm / Math.Tan(phi / 2.0);
                if (double.IsNaN(t) || double.IsInfinity(t) || t <= 0)
                {
                    return string.Format("第 {0} 点圆角计算失败，请调整点位或弯曲半径。", i + 1);
                }
                trim[i] = t;

                V3 bisector = Norm(Sub(dirs[i], dirs[i - 1]));
                V3 center = Add(pts[i], Mul(bisector, radiusMm / Math.Sin(phi / 2.0)));
                V3 a = Sub(pts[i], Mul(dirs[i - 1], t));
                V3 b = Add(pts[i], Mul(dirs[i], t));

                double da = Len(Sub(a, center));
                double db = Len(Sub(b, center));
                if (Math.Abs(da - radiusMm) > 1e-4 || Math.Abs(db - radiusMm) > 1e-4)
                {
                    return string.Format("第 {0} 点圆弧几何无法闭合（圆心到切点距离不等于 R）。请调整点位或弯曲半径。", i + 1);
                }

                V3 radialA = Norm(Sub(a, center));
                V3 radialB = Norm(Sub(b, center));
                V3 midDir = Norm(Add(radialA, radialB));
                if (Len(midDir) < 0.5 || double.IsNaN(midDir.X) || double.IsNaN(midDir.Y) || double.IsNaN(midDir.Z))
                {
                    return string.Format("第 {0} 点无法确定圆弧中点，请调整点位。", i + 1);
                }
            }

            for (int i = 0; i < n - 1; i++)
            {
                double need = trim[i] + trim[i + 1];
                if (need > lengths[i] - 1e-6)
                {
                    return string.Format(
                        "第 {0} 段（第 {1} 点 → 第 {2} 点）长度 {3:F2} mm，" +
                        "两端圆角需要 {4:F2} mm（左 {5:F2} + 右 {6:F2}），超出 {7:F2} mm。" +
                        "请加大该段点位间距，或减小弯曲半径 R。",
                        i + 1, i + 1, i + 2, lengths[i], need, trim[i], trim[i + 1], need - lengths[i]);
                }
            }

            return null;
        }

        public BuildResult Build(ISldWorks swApp, IList<TubePoint> points,
            double bendRadiusMm, double outerDiameterMm, double wallThicknessMm, IModelDoc2 targetModel)
        {
            BuildResult result = BuildCore(swApp, points, bendRadiusMm, outerDiameterMm, wallThicknessMm, targetModel);
            try
            {
                string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CopperTubeAddIn_build.log");
                using (var writer = new System.IO.StreamWriter(path, true, System.Text.Encoding.UTF8))
                {
                    writer.WriteLine("==== " + System.DateTime.Now.ToString("HH:mm:ss") + " ====");
                    writer.Write(result.Log.ToString());
                    writer.WriteLine("result: " + result.Message);
                }
            }
            catch { }
            return result;
        }

        private BuildResult BuildCore(ISldWorks swApp, IList<TubePoint> points,
            double bendRadiusMm, double outerDiameterMm, double wallThicknessMm, IModelDoc2 targetModel)
        {
            var result = new BuildResult();
            StringBuilder log = result.Log;

            if (swApp == null) return Fail(result, "没有连接到 SOLIDWORKS。");
            if (points == null || points.Count < 2) return Fail(result, "至少需要 2 个点位。");
            if (bendRadiusMm <= 0) return Fail(result, "弯曲半径必须大于 0。");
            if (outerDiameterMm <= 0) return Fail(result, "外径必须大于 0。");
            if (wallThicknessMm <= 0) return Fail(result, "壁厚必须大于 0。");
            if (wallThicknessMm * 2 >= outerDiameterMm) return Fail(result, "壁厚必须小于外径的一半。");

            string geometryError = ValidateGeometry(points, bendRadiusMm);
            if (geometryError != null) return Fail(result, "圆角预检失败：" + geometryError);
            log.AppendLine("圆角预检通过，所有拐角均可生成相切圆弧。");

            try
            {
                // ---------- 1. mm -> m，相对坐标累加成绝对坐标 ----------
                int n = points.Count;
                var pts = new V3[n];
                double ax = 0, ay = 0, az = 0;
                pts[0] = new V3(0, 0, 0);
                for (int i = 1; i < n; i++)
                {
                    ax += points[i].X * MmToM;
                    ay += points[i].Y * MmToM;
                    az += points[i].Z * MmToM;
                    pts[i] = new V3(ax, ay, az);
                }

                // ---------- 2. 每段单位方向 ----------
                var dirs = new V3[n - 1];
                for (int i = 0; i < n - 1; i++)
                {
                    V3 d = Sub(pts[i + 1], pts[i]);
                    double len = Len(d);
                    if (len < 1e-6)
                    {
                        return Fail(result, string.Format("第 {0} 点与第 {1} 点重合，无法生成路径。", i + 1, i + 2));
                    }
                    dirs[i] = Mul(d, 1.0 / len);
                }

                // ---------- 3. 拐角圆角：切点距离 T = R / tan(phi/2) ----------
                double radius = bendRadiusMm * MmToM;
                var trim = new double[n];
                var isCorner = new bool[n];
                var cornerPhi = new double[n];

                for (int i = 1; i < n - 1; i++)
                {
                    double cos = Dot(dirs[i - 1], dirs[i]);
                    cos = Math.Max(-1.0, Math.Min(1.0, cos));
                    double phi = Math.Acos(cos);
                    if (phi < 1e-4 || phi > Math.PI - 1e-4)
                    {
                        log.AppendLine(string.Format("提示：第 {0} 点是直线段，跳过圆角。", i + 1));
                        continue;
                    }

                    isCorner[i] = true;
                    cornerPhi[i] = phi;
                    trim[i] = radius / Math.Tan(phi / 2.0);
                }

                for (int i = 0; i < n - 1; i++)
                {
                    double len = Len(Sub(pts[i + 1], pts[i]));
                    if (trim[i] + trim[i + 1] > len - Eps)
                    {
                        return Fail(result, string.Format(
                            "第 {0} 段长度 {1:F2} mm，容不下两端 R={2:F2} mm 的圆角。请加大点位间距，或减小弯曲半径。",
                            i + 1, len / MmToM, bendRadiusMm));
                    }
                }

                // ---------- 4. 直接用当前零件，不再另建 ----------
                IModelDoc2 model = null;

                try
                {
                    IModelDoc2 active = targetModel ?? (swApp.IActiveDoc2 as IModelDoc2);
                    if (active != null && (active as IPartDoc) != null)
                    {
                        model = active;
                        log.AppendLine("使用当前零件：" + model.GetTitle());
                    }
                }
                catch
                {
                    // 活动文档不可用才新建
                }

                // 用户可能没有配置零件模板（注册表里是内置占位符 ~BLANK_PART_TEMPLATE.prtdot），
                // 所以优先用 INewPart 直接创建空白零件，再退回模板方式。
                if (model == null)
                {
                    try
                    {
                        model = swApp.INewPart() as IModelDoc2;
                    }
                    catch
                    {
                        // 继续尝试下面的模板方式
                    }
                }

                if (model == null)
                {
                    string template = swApp.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
                    if (!string.IsNullOrEmpty(template) && File.Exists(template))
                    {
                        model = (IModelDoc2)swApp.NewDocument(template, 0, 0, 0);
                    }
                }

                if (model == null) return Fail(result, "新建零件失败：没有可用模板，SOLIDWORKS 也可能正忙。");
                if (!log.ToString().Contains("使用当前零件"))
                {
                    log.AppendLine("已新建零件：" + model.GetTitle());
                }

                // ---------- 4.5 已有设计文档：先删掉上次生成的特征，避免重复叠几何 ----------
                DesignRecord previous = DesignStore.Load(model, log);
                if (previous != null)
                {
                    log.AppendLine("检测到设计文档（" + previous.Points.Count + " 个点位），按“重新生成”处理。");
                    DeletePreviousFeatures(model, previous, log);
                }

                // ---------- 5. 画 3D 草图 ----------
                ISketchManager sm = model.SketchManager;
                model.ClearSelection2(true);
                sm.Insert3DSketch(true);

                SketchSegment firstSeg = null;
                int arcCount = 0;
                var created = new System.Collections.Generic.List<SketchSegment>();

                for (int i = 0; i < n - 1; i++)
                {
                    V3 a = Add(pts[i], Mul(dirs[i], trim[i]));
                    V3 b = Sub(pts[i + 1], Mul(dirs[i], trim[i + 1]));

                    SketchSegment seg = sm.CreateLine(a.X, a.Y, a.Z, b.X, b.Y, b.Z);
                    if (seg != null) created.Add(seg);
                    if (i == 0) firstSeg = seg;

                    if (i >= n - 2 || !isCorner[i + 1]) continue;

                    // 拐点 i+1 处的相切圆弧
                    double phi = cornerPhi[i + 1];
                    V3 bisector = Norm(Sub(dirs[i + 1], dirs[i]));
                    V3 center = Add(pts[i + 1], Mul(bisector, radius / Math.Sin(phi / 2.0)));
                    V3 ta = Sub(pts[i + 1], Mul(dirs[i], trim[i + 1]));
                    V3 tb = Add(pts[i + 1], Mul(dirs[i + 1], trim[i + 1]));

                    // Create3PointArc 参数顺序是：起点、终点、弧上一点。
                    // 起点/终点必须是两端切点，弧上一点取劣弧中点。
                    V3 radialA = Sub(ta, center);
                    V3 radialB = Sub(tb, center);
                    V3 midDir = Norm(Add(Norm(radialA), Norm(radialB)));
                    V3 mid = Add(center, Mul(midDir, radius));

                    SketchSegment arc = sm.Create3PointArc(
                        ta.X, ta.Y, ta.Z,
                        tb.X, tb.Y, tb.Z,
                        mid.X, mid.Y, mid.Z);

                    if (arc == null)
                    {
                        return Fail(result, string.Format(
                            "第 {0} 点圆弧创建失败，请调整点位或弯曲半径。", i + 2));
                    }

                    // 校验实际生成的圆弧端点是否就是预期切点，避免“大圆弧/断线”
                    V3 actualStart = StartOf(arc);
                    V3 actualEnd = EndOf(arc);
                    double startErr = Len(Sub(actualStart, ta)) * 1000.0;
                    double endErr = Len(Sub(actualEnd, tb)) * 1000.0;
                    bool reversed = Len(Sub(actualStart, tb)) * 1000.0 < 0.01 &&
                                    Len(Sub(actualEnd, ta)) * 1000.0 < 0.01;

                    if (reversed)
                    {
                        log.AppendLine(string.Format("第 {0} 点圆弧端点反向，已按反向继续。", i + 2));
                    }
                    else if (startErr > 0.01 || endErr > 0.01)
                    {
                        return Fail(result, string.Format(
                            "第 {0} 点圆弧端点与直线的切点不一致（起点偏差 {1:F3} mm，终点偏差 {2:F3} mm）。" +
                            "请调整点位或弯曲半径。", i + 2, startErr, endErr));
                    }

                    created.Add(arc);
                    arcCount++;
                }

                // ---------- 5.5 把每个点位的绝对坐标标注到 3D 草图 ----------
                // 圆弧让原始拐点在草图上消失了，所以这里按拐点坐标补构造点并标注绝对值。
                int dimCount = AnnotateAbsoluteCoordinates(model, pts, log);

                // 3D 草图仍然保留为 3D 草图；给全部实体加固定约束，使坐标完全定义
                model.ClearSelection2(true);
                foreach (SketchSegment entity in created)
                {
                    try { entity.Select4(true, null); }
                    catch { }
                }
                try
                {
                    model.SketchAddConstraints("sgFIXED");
                    log.AppendLine("已对 3D 草图实体添加固定约束（sgFIXED）。");
                }
                catch (Exception ex)
                {
                    log.AppendLine("固定约束添加失败：" + ex.Message);
                }
                model.ClearSelection2(true);

                sm.Insert3DSketch(false);
                model.ClearSelection2(true);
                model.EditRebuild3();

                log.AppendLine(string.Format("已生成 3D 草图：{0} 段直线，{1} 段圆角圆弧（R = {2} mm），{3} 个绝对坐标尺寸。",
                    n - 1, arcCount, bendRadiusMm, dimCount));

                // 设计文档（尺寸链 + 绝对坐标 + 指纹）放到扫描成功之后统一写入：
                // 指纹需要包含扫描参数，必须等扫描特征建立完才能算准。

                double maxGap = 0.0;
                for (int i = 0; i < created.Count - 1; i++)
                {
                    V3 a = EndOf(created[i]);
                    V3 b = StartOf(created[i + 1]);
                    double gap = Len(Sub(a, b)) * 1000.0;
                    if (gap > maxGap) maxGap = gap;
                }
                log.AppendLine("草图相邻实体最大间隙: " + maxGap.ToString("F4") + " mm");

                IFeature path = model.FeatureByPositionReverse(0) as IFeature;
                if (path == null) return Fail(result, "取不到 3D 草图特征。");
                string pathName = RenameFeature(path, "CoolTools_Path", log);

                // ---------- 6. 扫描 ----------
                // 主方案：选中 3D 草图路径 + 内置圆形轮廓 + 薄壁，不需要基准面或轮廓草图
                string error;
                IFeature sweep = TrySweepThin(model, path, outerDiameterMm, wallThicknessMm, log, out error);
                if (sweep == null)
                {
                    log.AppendLine("圆形轮廓薄壁扫描未成功（" + error + "），改用双圆轮廓扫描再试一次。");
                    sweep = TrySweepWithTwoCircles(model, firstSeg, path, outerDiameterMm, wallThicknessMm, log, out error);
                }

                if (sweep == null)
                {
                    log.AppendLine("扫描失败：" + error);
                    return Fail(result, "3D 草图已生成，但扫描失败，详见日志。");
                }

                model.ClearSelection2(true);
                model.EditRebuild3();
                log.AppendLine("扫描成功：" + sweep.Name);

                // ---------- 7. 设计文档 + 几何指纹 ----------
                string sweepName = RenameFeature(sweep, "CoolTools_Sweep", log);

                DesignRecord record = DesignRecord.Create(points, bendRadiusMm, outerDiameterMm, wallThicknessMm);
                if (previous != null) record.CreatedAt = previous.CreatedAt;
                if (string.IsNullOrEmpty(record.CreatedAt)) record.CreatedAt = Stamp();
                record.UpdatedAt = Stamp();
                record.PathFeature = pathName;
                record.SweepFeature = sweepName;
                record.HashAt = Stamp();

                string geometry = SketchGeometry.Snapshot(model, log);
                record.Hash = record.ComputeHash(geometry);
                DesignStore.Save(model, record, log);
                log.AppendLine("几何指纹：" + record.Hash);

                DesignCheck check = DesignStore.Verify(model, record);
                result.Check = check;
                result.DesignStatus = check.Status;
                result.DesignMessage = check.Message;
                result.DesignHash = record.Hash;

                result.Ok = true;
                result.Message = "铜管件生成完成（" + record.Points.Count + " 个点位，" +
                    arcCount + " 段圆角，指纹 " + DesignRecord.ShortHash(record.Hash) + "）。";
                return result;
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
        }

        #region 设计文档 / 标注 / 重建

        /// <summary>重新生成前，把上一次插件生成的特征删掉（先扫描、后草图，避免父级缺失）。</summary>
        private static void DeletePreviousFeatures(IModelDoc2 model, DesignRecord record, StringBuilder log)
        {
            TryDeleteFeature(model, record.SweepFeature, "BODYFEATURE", log);
            TryDeleteFeature(model, record.PathFeature, "SKETCH", log);

            // 记录里没有特征名（老版本/兜底）时按约定名再试一次
            TryDeleteFeature(model, "CoolTools_Sweep", "BODYFEATURE", log);
            TryDeleteFeature(model, "CoolTools_Path", "SKETCH", log);
        }

        private static bool TryDeleteFeature(IModelDoc2 model, string name, string type, StringBuilder log)
        {
            if (string.IsNullOrEmpty(name)) return false;
            try
            {
                model.ClearSelection2(true);
                bool selected = model.Extension.SelectByID2(name, type, 0, 0, 0, false, 0, null, 0);
                if (!selected)
                {
                    selected = model.Extension.SelectByID2(name + "@" + model.GetTitle(), type, 0, 0, 0, false, 0, null, 0);
                }
                if (!selected) return false;

                model.EditDelete();
                model.ClearSelection2(true);
                log.AppendLine("已删除上次生成的特征：" + name);
                return true;
            }
            catch (Exception ex)
            {
                log.AppendLine("删除旧特征失败（" + name + "）：" + ex.Message);
                return false;
            }
        }

        private static string RenameFeature(IFeature feature, string name, StringBuilder log)
        {
            if (feature == null) return null;
            try
            {
                feature.Name = name;
                log.AppendLine("特征命名：" + feature.Name);
                return feature.Name;
            }
            catch (Exception ex)
            {
                log.AppendLine("特征命名失败：" + ex.Message);
                return feature.Name;
            }
        }

        /// <summary>
        /// 在每个拐点的绝对坐标处放一个构造点，并沿 X/Y/Z 三个方向标注绝对值。
        /// 圆角把原始拐点吃掉了，所以在草图上补点，方便人直接读到坐标。
        /// 标注失败不影响建模（坐标始终完整记录在设计文档里）。
        /// </summary>
        private static int AnnotateAbsoluteCoordinates(IModelDoc2 model, V3[] absolutePoints, StringBuilder log)
        {
            if (absolutePoints == null || absolutePoints.Length == 0) return 0;

            int pointCount = 0;
            int dimCount = 0;
            ISketchManager sm = model.SketchManager;

            foreach (V3 p in absolutePoints)
            {
                SketchPoint point = null;
                try { point = sm.CreatePoint(p.X, p.Y, p.Z); }
                catch { }
                if (point == null) continue;

                pointCount++;
                if (TryAddAxisDimension(model, point, 0)) dimCount++;
                if (TryAddAxisDimension(model, point, 1)) dimCount++;
                if (TryAddAxisDimension(model, point, 2)) dimCount++;
            }

            log.AppendLine("已放置 " + pointCount + " 个点位构造点，自动标注 " + dimCount + " 个绝对坐标尺寸。");
            if (dimCount < pointCount * 3)
            {
                log.AppendLine("提示：部分 3D 草图坐标尺寸未能自动标注（SOLIDWORKS 对 3D 标注的选择比较敏感），" +
                    "点位绝对坐标已完整记录在设计文档中。");
            }
            return dimCount;
        }

        /// <summary>axis: 0=X, 1=Y, 2=Z。</summary>
        private static bool TryAddAxisDimension(IModelDoc2 model, SketchPoint point, int axis)
        {
            try
            {
                model.ClearSelection2(true);
                if (!point.Select4(true, null)) return false;

                double x = point.X, y = point.Y, z = point.Z;
                object dim;
                switch (axis)
                {
                    case 0: dim = model.SketchManager.AddAlongXDimension(x, y + 0.01, z); break;
                    case 1: dim = model.SketchManager.AddAlongYDimension(x + 0.01, y, z); break;
                    default: dim = model.SketchManager.AddAlongZDimension(x + 0.01, y, z + 0.01); break;
                }

                model.ClearSelection2(true);
                return dim != null;
            }
            catch
            {
                return false;
            }
        }

        private static string Stamp()
        {
            return DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        }

        #endregion

        #region 扫描

        /// <summary>
        /// 主方案：起始点建垂直基准面，画外径圆 + 内径圆，扫描成空心铜管。
        /// 优点：外径、壁厚完全按输入，几何可控。
        /// </summary>
        private IFeature TrySweepWithTwoCircles(IModelDoc2 model, SketchSegment firstSeg, IFeature path,
            double outerDiameterMm, double wallThicknessMm, StringBuilder log, out string error)
        {
            error = null;
            try
            {
                object planeObj = CreateNormalPlane(model, firstSeg, log);
                if (planeObj == null)
                {
                    error = "未能创建垂直于起始段的基准面";
                    return null;
                }

                if (!SelectObject(model, planeObj))
                {
                    error = "未能选中基准面";
                    return null;
                }

                ISketchManager sm = model.SketchManager;
                sm.InsertSketch(true);

                double rOuter = outerDiameterMm * MmToM / 2.0;
                double rInner = rOuter - wallThicknessMm * MmToM;
                sm.CreateCircleByRadius(0, 0, 0, rOuter);
                sm.CreateCircleByRadius(0, 0, 0, rInner);
                sm.InsertSketch(true);
                model.ClearSelection2(true);

                IFeature profile = model.FeatureByPositionReverse(0) as IFeature;
                if (profile == null)
                {
                    error = "取不到轮廓草图";
                    return null;
                }

                object def = model.FeatureManager.CreateDefinition((int)swFeatureNameID_e.swFmSweep);
                ISweepFeatureData data = def as ISweepFeatureData;
                if (data == null)
                {
                    error = "创建扫描数据对象失败";
                    return null;
                }

                data.Profile = profile;
                data.Path = path;
                data.Merge = true;
                data.AdvancedSmoothing = true;

                IFeature feat = model.FeatureManager.CreateFeature(data);
                if (feat == null)
                {
                    error = "CreateFeature 返回空";
                    return null;
                }

                return feat;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return null;
            }
        }

        /// <summary>
        /// 备选方案：圆形轮廓 + 薄壁特征（不需要轮廓草图）。
        /// </summary>
        private IFeature TrySweepThin(IModelDoc2 model, IFeature path,
            double outerDiameterMm, double wallThicknessMm, StringBuilder log, out string error)
        {
            error = null;
            string lastError = "未尝试";
            int[] marks = new int[] { 1, 2, 4 };

            foreach (int mark in marks)
            {
                try
                {
                    model.ClearSelection2(true);
                    bool selected = model.Extension.SelectByID2(path.Name, "SKETCH",
                        0, 0, 0, false, mark, null, 0);
                    if (!selected)
                    {
                        selected = model.Extension.SelectByID2(path.Name + "@" + model.GetTitle(), "SKETCH",
                            0, 0, 0, false, mark, null, 0);
                    }
                    log.AppendLine("扫描路径选择 Mark=" + mark + ": " + selected + " (" + path.Name + ")");
                    if (!selected)
                    {
                        lastError = "Mark=" + mark + " 未能选中路径";
                        continue;
                    }

                    object def = model.FeatureManager.CreateDefinition((int)swFeatureNameID_e.swFmSweep);
                    ISweepFeatureData data = def as ISweepFeatureData;
                    if (data == null)
                    {
                        lastError = "Mark=" + mark + " 创建扫描数据对象失败";
                        continue;
                    }

                    data.AdvancedSmoothing = false;
                    data.AutoSelect = true;
                    data.CircularProfile = true;
                    data.D1ReverseTwistDir = false;
                    data.EndTangencyType = 0;
                    data.FeatureScope = true;
                    data.MaintainTangency = false;
                    data.Merge = true;
                    data.MergeSmoothFaces = true;
                    data.PathAlignmentType = 0;
                    data.StartTangencyType = 0;
                    data.ThinFeature = true;
                    data.ThinWallType = 0;
                    data.TwistControlType = 0;
                    data.CircularProfileDiameter = outerDiameterMm * MmToM;
                    data.SetTwistAngle(0);
                    data.SetWallThickness(true, wallThicknessMm * MmToM);

                    IFeature feat = model.FeatureManager.CreateFeature(data);
                    if (feat != null)
                    {
                        log.AppendLine("扫描创建成功，路径 Mark=" + mark);
                        return feat;
                    }

                    object msgs = null;
                    string featureType = "";
                    int code = -1;
                    try
                    {
                        code = model.FeatureManager.GetCreateFeatureErrors(out msgs, out featureType);
                    }
                    catch { }

                    string detail = DescribeMessages(msgs);
                    log.AppendLine("Mark=" + mark + " CreateFeature 失败: code=" + code +
                        ", feature=" + featureType + ", messages=" + detail);
                    lastError = "Mark=" + mark + " 创建失败: " + detail;
                }
                catch (Exception ex)
                {
                    lastError = "Mark=" + mark + " 异常: " + ex.Message;
                    log.AppendLine(lastError);
                }
            }

            error = lastError;
            return null;
        }

        /// <summary>
        /// 用「起始线段 + 起点」建垂直于起始段的基准面（点在该面上，草图原点就是起点）。
        /// </summary>
        private object CreateNormalPlane(IModelDoc2 model, SketchSegment firstSeg, StringBuilder log)
        {
            if (firstSeg == null)
            {
                log.AppendLine("取不到起始线段，无法建立基准面。");
                return null;
            }

            ISketchLine line = firstSeg as ISketchLine;
            ISketchPoint pt = line != null ? line.GetStartPoint2() as ISketchPoint : null;

            string segName = "";
            try { segName = firstSeg.GetName(); }
            catch { }
            string ptName = System.Text.RegularExpressions.Regex.Replace(segName, @"Line(\d+)", "Point$1");

            // 尝试 1：先选线（垂直），再选点（重合）
            model.ClearSelection2(true);
            bool okSeg = firstSeg.Select4(false, null);
            bool okPt = pt != null && pt.Select4(true, null);
            if (!okSeg || !okPt)
            {
                model.ClearSelection2(true);
                okSeg = !string.IsNullOrEmpty(segName) &&
                    model.Extension.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, false, 0, null, 0);
                okPt = !string.IsNullOrEmpty(ptName) &&
                    model.Extension.SelectByID2(ptName, "EXTSKETCHPOINT", 0, 0, 0, true, 0, null, 0);
            }
            log.AppendLine("基准面选择(线+点): seg=" + okSeg + ", pt=" + okPt +
                ", segName=" + segName + ", ptName=" + ptName);

            if (okSeg && okPt)
            {
                object rp = model.FeatureManager.InsertRefPlane(
                    (int)swRefPlaneReferenceConstraints_e.swRefPlaneReferenceConstraint_Perpendicular, 0.0,
                    (int)swRefPlaneReferenceConstraints_e.swRefPlaneReferenceConstraint_Coincident, 0.0,
                    0, 0.0);
                model.ClearSelection2(true);
                if (rp != null)
                {
                    log.AppendLine("已建立垂直于起始段的基准面（线+点）。");
                    return rp;
                }
                log.AppendLine("约束顺序(线+点)未成功，换顺序重试。");
            }

            // 尝试 2：先选点（重合），再选线（垂直）
            model.ClearSelection2(true);
            okPt = pt != null && pt.Select4(false, null);
            okSeg = firstSeg.Select4(true, null);
            if (!okPt || !okSeg)
            {
                model.ClearSelection2(true);
                okPt = !string.IsNullOrEmpty(ptName) &&
                    model.Extension.SelectByID2(ptName, "EXTSKETCHPOINT", 0, 0, 0, false, 0, null, 0);
                okSeg = !string.IsNullOrEmpty(segName) &&
                    model.Extension.SelectByID2(segName, "EXTSKETCHSEGMENT", 0, 0, 0, true, 0, null, 0);
            }
            log.AppendLine("基准面选择(点+线): pt=" + okPt + ", seg=" + okSeg);

            if (okPt && okSeg)
            {
                object rp = model.FeatureManager.InsertRefPlane(
                    (int)swRefPlaneReferenceConstraints_e.swRefPlaneReferenceConstraint_Coincident, 0.0,
                    (int)swRefPlaneReferenceConstraints_e.swRefPlaneReferenceConstraint_Perpendicular, 0.0,
                    0, 0.0);
                model.ClearSelection2(true);
                if (rp != null)
                {
                    log.AppendLine("已建立垂直于起始段的基准面（点+线）。");
                    return rp;
                }
            }

            log.AppendLine("基准面未建立，请检查起始线段与起点选择。");
            return null;
        }

        private static bool SelectObject(IModelDoc2 model, object obj)
        {
            model.ClearSelection2(true);

            IFeature feat = obj as IFeature;
            if (feat != null && feat.Select2(false, 0)) return true;

            try
            {
                dynamic d = obj;
                if ((bool)d.Select2(false, 0)) return true;
            }
            catch
            {
                // 忽略，走名称选择
            }

            for (int i = 1; i <= 3; i++)
            {
                if (model.Extension.SelectByID2("Plane" + i, "PLANE", 0, 0, 0, false, 0, null, 0)) return true;
            }

            return false;
        }

        #endregion

        #region 向量工具

        private struct V3
        {
            public readonly double X;
            public readonly double Y;
            public readonly double Z;

            public V3(double x, double y, double z)
            {
                X = x;
                Y = y;
                Z = z;
            }
        }

        private static V3 Add(V3 a, V3 b) { return new V3(a.X + b.X, a.Y + b.Y, a.Z + b.Z); }
        private static V3 Sub(V3 a, V3 b) { return new V3(a.X - b.X, a.Y - b.Y, a.Z - b.Z); }
        private static V3 Mul(V3 a, double k) { return new V3(a.X * k, a.Y * k, a.Z * k); }
        private static double Dot(V3 a, V3 b) { return a.X * b.X + a.Y * b.Y + a.Z * b.Z; }

        private static V3 Cross(V3 a, V3 b)
        {
            return new V3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        }

        private static double Len(V3 a) { return Math.Sqrt(Dot(a, a)); }

        private static V3 Norm(V3 a)
        {
            double len = Len(a);
            return len < Eps ? a : Mul(a, 1.0 / len);
        }

        private static V3 StartOf(SketchSegment seg)
        {
            ISketchLine line = seg as ISketchLine;
            if (line != null)
            {
                ISketchPoint p = line.GetStartPoint2() as ISketchPoint;
                if (p != null) return new V3(p.X, p.Y, p.Z);
            }
            ISketchArc arc = seg as ISketchArc;
            if (arc != null)
            {
                ISketchPoint p = arc.GetStartPoint2() as ISketchPoint;
                if (p != null) return new V3(p.X, p.Y, p.Z);
            }
            return new V3(0, 0, 0);
        }

        private static V3 EndOf(SketchSegment seg)
        {
            ISketchLine line = seg as ISketchLine;
            if (line != null)
            {
                ISketchPoint p = line.GetEndPoint2() as ISketchPoint;
                if (p != null) return new V3(p.X, p.Y, p.Z);
            }
            ISketchArc arc = seg as ISketchArc;
            if (arc != null)
            {
                ISketchPoint p = arc.GetEndPoint2() as ISketchPoint;
                if (p != null) return new V3(p.X, p.Y, p.Z);
            }
            return new V3(0, 0, 0);
        }

        private static string DescribeMessages(object messages)
        {
            if (messages == null) return "(none)";
            Array arr = messages as Array;
            if (arr == null) return messages.ToString();
            var parts = new System.Collections.Generic.List<string>();
            foreach (object item in arr)
            {
                if (item != null) parts.Add(item.ToString());
            }
            return parts.Count == 0 ? "(empty)" : string.Join(" | ", parts.ToArray());
        }

        private static BuildResult Fail(BuildResult result, string message)
        {
            result.Ok = false;
            result.Message = message;
            result.Log.AppendLine("错误：" + message);
            return result;
        }

        #endregion
    }
}
