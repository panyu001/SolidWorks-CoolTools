using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.HeatExchanger
{
    public sealed class HxBuildResult
    {
        public bool Ok;
        public string Message = "";
        public readonly StringBuilder Log = new StringBuilder();
        /// <summary>实际建模用的零件（可能是新建的），供窗体继续复用。</summary>
        public IModelDoc2 Model;
    }

    /// <summary>
    /// 简化换热器建模核心：
    ///   1. 按参数算出全部孔位（mm -> m）
    ///   2. 翅片：每片一个「矩形 + 全部孔」的草图，中面拉伸一个片厚
    ///   3. 铜管：一个「全部孔的双圆（外径/内径）」草图，中面拉伸成贯穿整个片组的空心管
    ///   4. 端板：同翅片，放在管两端
    /// 所有特征统一以 HX_ 开头命名，重新生成时会先自动清掉上一批。
    ///
    /// 说明：本版不生成 U 形弯头，管为直管贯穿；弯头后续可用 TubeBuilder 的扫描方案补上。
    /// </summary>
    public sealed class HeatExchangerBuilder
    {
        private const double MmToM = 0.001;
        private const string Prefix = "HX_";

        public HxBuildResult Build(ISldWorks swApp, HxParams p, IModelDoc2 targetModel)
        {
            var result = new HxBuildResult();
            StringBuilder log = result.Log;

            if (swApp == null) return Fail(result, "没有连接到 SOLIDWORKS。");
            if (p == null) return Fail(result, "参数为空。");

            string error = p.Validate();
            if (error != null) return Fail(result, error);

            try
            {
                IModelDoc2 model = ResolveModel(swApp, targetModel, log);
                if (model == null) return Fail(result, "无法获取或新建零件。");
                result.Model = model;
                log.AppendLine("目标零件：" + model.GetTitle());

                int removed = DeletePrevious(model, log);
                if (removed > 0) log.AppendLine("已清除上次生成的 " + removed + " 个特征。");

                IFeature front = GetFrontPlane(model);
                if (front == null) return Fail(result, "找不到前视基准面，无法定位草图。");

                double m = MmToM;
                double extra = p.TubeExtraLength * m;
                double stack = p.StackWidth * m;
                double tubeSpan = stack + 2 * extra;
                double finThickness = p.FinThickness * m;
                double halfOuter = p.TubeOuterDia * m / 2.0;
                double halfInner = halfOuter - p.TubeWall * m;

                // ---------- 孔位（mm -> m） ----------
                int n = p.HoleCount;
                double[] cx = new double[n];
                double[] cy = new double[n];
                int k = 0;
                for (int r = 0; r < p.Rows; r++)
                {
                    for (int c = 0; c < p.Columns; c++)
                    {
                        cx[k] = p.HoleX(c, r) * m;
                        cy[k] = p.HoleY(r) * m;
                        k++;
                    }
                }

                double x0, y0, x1, y1;
                p.GetFinRect(out x0, out y0, out x1, out y1);
                x0 *= m; y0 *= m; x1 *= m; y1 *= m;
                log.AppendLine(string.Format("孔位 {0} 个（{1} 排 × {2} 列），翅片 {3:F1} × {4:F1} mm。",
                    n, p.Rows, p.Columns, (x1 - x0) / m, (y1 - y0) / m));

                // ---------- 1. 翅片 ----------
                int finOk = 0;
                for (int i = 0; i < p.FinCount; i++)
                {
                    double z = extra + i * p.FinPitch * m;
                    IFeature fin = BuildSheet(model, front, z, finThickness,
                        x0, y0, x1, y1, cx, cy, halfOuter, -1, true,
                        Prefix + "Fin" + (i + 1), log);
                    if (fin != null) finOk++;
                }
                log.AppendLine(string.Format("翅片：{0}/{1} 片，片厚 {2:F2} mm，片距 {3:F2} mm，片组宽 {4:F2} mm。",
                    finOk, p.FinCount, p.FinThickness, p.FinPitch, stack / m));

                if (finOk == 0) return Fail(result, "翅片全部生成失败，详见日志。");

                // ---------- 2. 铜管（一个特征，多实体空心管） ----------
                IFeature tubes = BuildSheet(model, front, tubeSpan / 2.0, tubeSpan,
                    x0, y0, x1, y1, cx, cy, halfOuter, halfInner, false,
                    Prefix + "Tubes", log);
                if (tubes == null) return Fail(result, "铜管生成失败，详见日志。");
                log.AppendLine(string.Format("铜管：{0} 根，外径 {1:F2} mm，壁厚 {2:F2} mm，长 {3:F2} mm。",
                    n, p.TubeOuterDia, p.TubeWall, tubeSpan / m));

                // ---------- 3. 端板 ----------
                if (p.GenerateEndPlates)
                {
                    double plateThickness = p.EndPlateThickness * m;
                    IFeature front2 = BuildSheet(model, front, plateThickness / 2.0, plateThickness,
                        x0, y0, x1, y1, cx, cy, halfOuter, -1, true, Prefix + "EndPlate1", log);
                    IFeature rear = BuildSheet(model, front, tubeSpan - plateThickness / 2.0, plateThickness,
                        x0, y0, x1, y1, cx, cy, halfOuter, -1, true, Prefix + "EndPlate2", log);
                    log.AppendLine("端板：" + (front2 != null && rear != null ? "2 块" : "部分失败") +
                        string.Format("，厚 {0:F2} mm。", p.EndPlateThickness));
                }

                model.ClearSelection2(true);
                model.EditRebuild3();
                try { model.ViewZoomtofit2(); } catch { }

                WriteProperties(model, p, log);

                result.Ok = true;
                result.Message = "简化换热器生成完成（翅片 + 直管 + 端板）。";
                return result;
            }
            catch (Exception ex)
            {
                return Fail(result, ex.Message);
            }
        }

        #region 建模

        /// <summary>
        /// 建一片「板」：可选外轮廓矩形 + 一组孔，然后以 planeZ 为中面拉伸 thickness。
        /// innerRadius &gt; 0 时每个孔再画一个内圆，拉伸后得到空心管。
        /// </summary>
        private IFeature BuildSheet(IModelDoc2 model, IFeature front, double planeZ, double thickness,
            double x0, double y0, double x1, double y1, double[] cx, double[] cy,
            double outerRadius, double innerRadius, bool withOutline, string name, StringBuilder log)
        {
            IFeature plane = CreatePlaneAt(model, front, planeZ, name + "_Plane", log);
            if (plane == null)
            {
                log.AppendLine(name + "：基准面创建失败。");
                return null;
            }

            model.ClearSelection2(true);
            if (!plane.Select2(false, 0))
            {
                log.AppendLine(name + "：基准面选择失败。");
                return null;
            }

            ISketchManager sm = model.SketchManager;
            sm.InsertSketch(true);

            bool oldDisplay = true;
            try
            {
                oldDisplay = sm.DisplayWhenAdded;
                sm.DisplayWhenAdded = false;
            }
            catch { }

            try
            {
                if (withOutline) sm.CreateCornerRectangle(x0, y0, 0, x1, y1, 0);
                for (int i = 0; i < cx.Length; i++)
                {
                    sm.CreateCircleByRadius(cx[i], cy[i], 0, outerRadius);
                    if (innerRadius > 0) sm.CreateCircleByRadius(cx[i], cy[i], 0, innerRadius);
                }
            }
            catch (Exception ex)
            {
                log.AppendLine(name + "：草图绘制异常 " + ex.Message);
            }
            finally
            {
                try { sm.DisplayWhenAdded = oldDisplay; } catch { }
            }

            sm.InsertSketch(true);
            model.ClearSelection2(true);
            model.EditRebuild3();

            // 草图也打上 HX_ 前缀，否则「清除上次生成」删掉拉伸后，
            // 残留的草图会挡住基准面的删除（草图是基准面的子特征）。
            IFeature created = model.FeatureByPositionReverse(0) as IFeature;
            if (created != null)
            {
                try { created.Name = name + "_Sketch"; } catch { }
            }

            return ExtrudeMidPlane(model, thickness, name, log);
        }

        /// <summary>选中上一步的草图，以中面（两侧对称）方式拉伸。</summary>
        private IFeature ExtrudeMidPlane(IModelDoc2 model, double thickness, string name, StringBuilder log)
        {
            IFeature sketch = model.FeatureByPositionReverse(0) as IFeature;
            if (sketch == null)
            {
                log.AppendLine(name + "：取不到草图。");
                return null;
            }

            model.ClearSelection2(true);
            if (!sketch.Select2(false, 0))
            {
                log.AppendLine(name + "：草图选择失败。");
                return null;
            }

            IFeature feat = model.FeatureManager.FeatureExtrusion3(
                true,   // Sd：单一方向
                false,  // Flip：不反向
                false,  // Dir：不朝另一侧
                (int)swEndConditions_e.swEndCondMidPlane,
                (int)swEndConditions_e.swEndCondBlind,
                thickness, 0.0,
                false, false,       // Dchk1 / Dchk2：无拔模
                false, false,       // Ddir1 / Ddir2
                0.0, 0.0,           // Dang1 / Dang2
                false, false,       // OffsetReverse1 / OffsetReverse2
                false, false,       // TranslateSurface1 / TranslateSurface2
                false,              // Merge：保持多实体，方便后续拆装配
                true, true,         // UseFeatScope / UseAutoSelect
                (int)swStartConditions_e.swStartSketchPlane, 0.0, false);

            if (feat == null)
            {
                log.AppendLine(name + "：拉伸失败。");
                return null;
            }

            try { feat.Name = name; } catch { }
            return feat;
        }

        /// <summary>
        /// 在距前视基准面 z（m）处建一个平行基准面；z 为 0 时直接用前视基准面。
        /// 注意：偏移全部取正值，因此即使基准面法向朝内，整个模型仍然自洽。
        /// </summary>
        private IFeature CreatePlaneAt(IModelDoc2 model, IFeature front, double z, string name, StringBuilder log)
        {
            if (Math.Abs(z) < 1e-9) return front;

            model.ClearSelection2(true);
            if (!front.Select2(false, 0))
            {
                log.AppendLine(name + "：前视基准面选择失败。");
                return null;
            }

            object rp = model.FeatureManager.InsertRefPlane(
                (int)swRefPlaneReferenceConstraints_e.swRefPlaneReferenceConstraint_Distance, z,
                0, 0.0, 0, 0.0);

            model.ClearSelection2(true);
            if (rp == null)
            {
                log.AppendLine(name + "：基准面偏移 " + (z / MmToM).ToString("F2") + " mm 失败。");
                return null;
            }

            IFeature feat = model.FeatureByPositionReverse(0) as IFeature;
            if (feat != null)
            {
                try { feat.Name = name; } catch { }
            }
            return feat;
        }

        #endregion

        #region 文档与特征

        private static IModelDoc2 ResolveModel(ISldWorks swApp, IModelDoc2 targetModel, StringBuilder log)
        {
            IModelDoc2 model = null;

            try
            {
                IModelDoc2 active = targetModel ?? (swApp.IActiveDoc2 as IModelDoc2);
                if (active != null && (active as IPartDoc) != null)
                {
                    model = active;
                }
            }
            catch { }

            if (model == null)
            {
                try { model = swApp.INewPart() as IModelDoc2; }
                catch { }
            }

            if (model == null)
            {
                string template = swApp.GetUserPreferenceStringValue(
                    (int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
                if (!string.IsNullOrEmpty(template) && File.Exists(template))
                {
                    model = (IModelDoc2)swApp.NewDocument(template, 0, 0, 0);
                }
            }

            if (model != null) log.AppendLine("使用零件：" + model.GetTitle());
            return model;
        }

        /// <summary>默认前视基准面 = 特征树里第一个 RefPlane（与界面语言无关）。</summary>
        private static IFeature GetFrontPlane(IModelDoc2 model)
        {
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                string type = feat.GetTypeName2() ?? "";
                if (string.Equals(type, "RefPlane", StringComparison.OrdinalIgnoreCase)) return feat;
                feat = feat.IGetNextFeature();
            }
            return null;
        }

        /// <summary>删除上一批以 HX_ 开头的特征，返回删除数量。</summary>
        public int DeletePrevious(IModelDoc2 model, StringBuilder log)
        {
            if (model == null) return 0;

            var names = new List<string>();
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                string name = "";
                try { name = feat.Name ?? ""; } catch { }
                if (name.StartsWith(Prefix, StringComparison.Ordinal)) names.Add(name);
                feat = feat.IGetNextFeature();
            }

            int removed = 0;
            for (int i = names.Count - 1; i >= 0; i--)
            {
                IFeature target = FindByName(model, names[i]);
                if (target == null) continue;

                model.ClearSelection2(true);
                try
                {
                    if (target.Select2(false, 0))
                    {
                        model.EditDelete();
                        removed++;
                    }
                }
                catch (Exception ex)
                {
                    if (log != null) log.AppendLine("删除 " + names[i] + " 失败：" + ex.Message);
                }
            }

            model.ClearSelection2(true);
            return removed;
        }

        private static IFeature FindByName(IModelDoc2 model, string name)
        {
            IFeature feat = model.IFirstFeature();
            while (feat != null)
            {
                string current = "";
                try { current = feat.Name ?? ""; } catch { }
                if (string.Equals(current, name, StringComparison.Ordinal)) return feat;
                feat = feat.IGetNextFeature();
            }
            return null;
        }

        /// <summary>把参数写进零件自定义属性，方便以后「从当前零件恢复参数」。</summary>
        private static void WriteProperties(IModelDoc2 model, HxParams p, StringBuilder log)
        {
            try
            {
                CustomPropertyManager cpm = model.Extension.CustomPropertyManager[""];
                if (cpm == null) return;

                int text = (int)swCustomInfoType_e.swCustomInfoText;
                cpm.Add3(Prefix + "Rows", text, p.Rows.ToString(), 1);
                cpm.Add3(Prefix + "Columns", text, p.Columns.ToString(), 1);
                cpm.Add3(Prefix + "TubePitch", text, F(p.TubePitch), 1);
                cpm.Add3(Prefix + "RowPitch", text, F(p.RowPitch), 1);
                cpm.Add3(Prefix + "Staggered", text, p.Staggered ? "1" : "0", 1);
                cpm.Add3(Prefix + "TubeDia", text, F(p.TubeOuterDia), 1);
                cpm.Add3(Prefix + "TubeWall", text, F(p.TubeWall), 1);
                cpm.Add3(Prefix + "TubeExtra", text, F(p.TubeExtraLength), 1);
                cpm.Add3(Prefix + "FinCount", text, p.FinCount.ToString(), 1);
                cpm.Add3(Prefix + "FinPitch", text, F(p.FinPitch), 1);
                cpm.Add3(Prefix + "FinThickness", text, F(p.FinThickness), 1);
                cpm.Add3(Prefix + "FinMargin", text, F(p.FinMargin), 1);
                cpm.Add3(Prefix + "EndPlate", text, p.GenerateEndPlates ? "1" : "0", 1);
                cpm.Add3(Prefix + "EndPlateThickness", text, F(p.EndPlateThickness), 1);
                log.AppendLine("参数已写入零件自定义属性。");
            }
            catch (Exception ex)
            {
                log.AppendLine("写入自定义属性失败：" + ex.Message);
            }
        }

        private static string F(double value)
        {
            return value.ToString("F4", System.Globalization.CultureInfo.InvariantCulture);
        }

        private static HxBuildResult Fail(HxBuildResult result, string message)
        {
            result.Ok = false;
            result.Message = message;
            result.Log.AppendLine("错误：" + message);
            return result;
        }

        #endregion
    }
}
