using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

namespace CoolTools.Features.CopperTube
{
    /// <summary>
    /// 设计文档的读写与校验。
    /// 权威副本：零件自定义属性（跟着 .SLDPRT 走，未保存的零件也能用）。
    /// 人读副本：零件旁的 &lt;零件名&gt;.cooltools.json（零件已保存时才写）。
    /// </summary>
    public static class DesignStore
    {
        public const string PropDesign = "CT_Design";
        public const string PropHash = "CT_Hash";
        public const string PropHashAlgo = "CT_HashAlgo";
        public const string PropVersion = "CT_Version";

        // 旧版本字段，继续写，保证老零件仍能被读
        public const string PropPoints = "CT_Points";
        public const string PropRadius = "CT_Radius";
        public const string PropOuter = "CT_OuterDia";
        public const string PropWall = "CT_Wall";

        public static DesignRecord Load(IModelDoc2 model, StringBuilder log)
        {
            if (model == null) return null;

            DesignRecord record = null;
            try
            {
                CustomPropertyManager cpm = model.Extension.CustomPropertyManager[""];
                if (cpm != null)
                {
                    string json = ReadString(cpm, PropDesign);
                    if (!string.IsNullOrEmpty(json))
                    {
                        record = DesignRecord.FromJson(json);
                        if (record == null && log != null)
                            log.AppendLine("设计文档（CT_Design）解析失败，尝试其它来源。");
                    }

                    if (record == null) record = LoadLegacy(cpm);
                }
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("读取设计文档失败：" + ex.Message);
            }

            if (record == null) record = LoadSidecar(model, log);
            return record;
        }

        /// <summary>把设计文档写入零件（自定义属性 + 可选 JSON 副本）。</summary>
        public static void Save(IModelDoc2 model, DesignRecord record, StringBuilder log)
        {
            if (model == null || record == null) return;

            string json = record.ToJson();
            try
            {
                CustomPropertyManager cpm = model.Extension.CustomPropertyManager[""];
                if (cpm != null && !string.IsNullOrEmpty(json))
                {
                    Add(cpm, PropDesign, json);
                    Add(cpm, PropHash, record.Hash ?? "");
                    Add(cpm, PropHashAlgo, record.HashAlgo ?? DesignRecord.HashAlgoV1);
                    Add(cpm, PropVersion, record.Version.ToString(CultureInfo.InvariantCulture));

                    // 兼容字段：老版本插件/其它工具可能只认这几个
                    Add(cpm, PropPoints, RelativePointsText(record));
                    Add(cpm, PropRadius, DesignRecord.F(record.BendRadiusMm));
                    Add(cpm, PropOuter, DesignRecord.F(record.OuterDiameterMm));
                    Add(cpm, PropWall, DesignRecord.F(record.WallThicknessMm));

                    if (log != null) log.AppendLine("设计文档已写入零件自定义属性（含尺寸链、绝对坐标、指纹）。");
                }
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("写入自定义属性失败：" + ex.Message);
            }

            WriteSidecar(model, json, log);
        }

        /// <summary>校验：重新计算当前几何的指纹，与设计文档里的指纹比对。</summary>
        public static DesignCheck Verify(IModelDoc2 model, DesignRecord record)
        {
            var check = new DesignCheck();
            if (model == null)
            {
                check.Status = DesignStatus.None;
                check.Message = "没有零件，无法校验。";
                return check;
            }
            if (record == null || record.Points == null || record.Points.Count < 2)
            {
                check.Status = DesignStatus.None;
                check.Message = "不是 Cool Tools 生成的对象：没有设计文档。";
                return check;
            }

            check.StoredHash = record.Hash ?? "";
            check.Add("设计记录：" + record.Points.Count + " 个点位，R=" +
                DesignRecord.F(record.BendRadiusMm) + " mm，外径 " +
                DesignRecord.F(record.OuterDiameterMm) + " mm，壁厚 " +
                DesignRecord.F(record.WallThicknessMm) + " mm");

            if (string.IsNullOrEmpty(record.Hash))
            {
                check.Status = DesignStatus.Legacy;
                check.Message = "旧版本生成（有设计记录但没有指纹），建议用当前插件重新生成以建立指纹。";
                return check;
            }

            string geometry = SketchGeometry.Snapshot(model, null);
            string actual = record.ComputeHash(geometry);
            check.ActualHash = actual;

            SketchStats stats = SketchGeometry.GetStats(model);
            check.Add("实际几何：" + stats.LineCount + " 段直线，" + stats.ArcCount + " 段圆弧" +
                (stats.ArcCount > 0 ? "，首个圆弧半径 " + DesignRecord.F(stats.FirstArcRadiusMm) + " mm" : ""));

            if (string.Equals(record.Hash, actual, StringComparison.OrdinalIgnoreCase))
            {
                check.Status = DesignStatus.Verified;
                check.Message = "哈希校验通过：该零件由 Cool Tools 生成，未检测到人为改动。";
                return check;
            }

            check.Status = DesignStatus.Modified;
            check.Message = "哈希校验失败：该零件在生成后被改动过（几何或参数已与设计文档不符）。";
            int expectLines = record.Points.Count - 1;
            check.Add("预期至少 " + expectLines + " 段直线（点位 " + record.Points.Count + " 个），实际 " + stats.LineCount + " 段。");
            if (stats.ArcCount > 0 && Math.Abs(stats.FirstArcRadiusMm - record.BendRadiusMm) > 0.01)
            {
                check.Add("圆弧半径与记录不一致：记录 " + DesignRecord.F(record.BendRadiusMm) +
                    " mm，实际 " + DesignRecord.F(stats.FirstArcRadiusMm) + " mm。");
            }
            return check;
        }

        /// <summary>零件旁的设计文档路径；零件未保存时返回 null。</summary>
        public static string SidecarPath(IModelDoc2 model)
        {
            try
            {
                string path = model == null ? null : model.GetPathName();
                if (string.IsNullOrEmpty(path)) return null;
                return Path.ChangeExtension(path, ".cooltools.json");
            }
            catch
            {
                return null;
            }
        }

        #region 内部实现

        private static DesignRecord LoadLegacy(CustomPropertyManager cpm)
        {
            string text = ReadString(cpm, PropPoints);
            if (string.IsNullOrEmpty(text)) return null;

            List<TubePoint> points = ParseLegacyPoints(text);
            if (points.Count < 2) return null;

            var record = DesignRecord.Create(points,
                ReadDouble(cpm, PropRadius, 15.0),
                ReadDouble(cpm, PropOuter, 12.0),
                ReadDouble(cpm, PropWall, 1.0));
            record.Hash = "";          // 老数据没有指纹
            record.CreatedAt = "";
            return record;
        }

        private static DesignRecord LoadSidecar(IModelDoc2 model, StringBuilder log)
        {
            try
            {
                string path = SidecarPath(model);
                if (path == null || !File.Exists(path)) return null;
                string json = File.ReadAllText(path, Encoding.UTF8);
                DesignRecord record = DesignRecord.FromJson(json);
                if (record != null && log != null)
                    log.AppendLine("从设计文档副本读取：" + path);
                return record;
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("读取设计文档副本失败：" + ex.Message);
                return null;
            }
        }

        private static void WriteSidecar(IModelDoc2 model, string json, StringBuilder log)
        {
            try
            {
                string path = SidecarPath(model);
                if (path == null)
                {
                    if (log != null) log.AppendLine("零件尚未保存，设计文档只写入了零件属性（保存零件后可再生成一次以生成 .cooltools.json）。");
                    return;
                }
                File.WriteAllText(path, json ?? "", new UTF8Encoding(false));
                if (log != null) log.AppendLine("设计文档副本已写出：" + path);
            }
            catch (Exception ex)
            {
                if (log != null) log.AppendLine("写出设计文档副本失败：" + ex.Message);
            }
        }

        private static string RelativePointsText(DesignRecord record)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < record.Points.Count; i++)
            {
                if (i > 0) sb.Append(";");
                DesignPoint p = record.Points[i];
                sb.Append(DesignRecord.F(p.X)).Append(",")
                  .Append(DesignRecord.F(p.Y)).Append(",")
                  .Append(DesignRecord.F(p.Z));
            }
            return sb.ToString();
        }

        private static List<TubePoint> ParseLegacyPoints(string text)
        {
            var list = new List<TubePoint>();
            string[] groups = text.Split(';');
            foreach (string group in groups)
            {
                string[] xyz = group.Split(',');
                if (xyz.Length != 3) continue;
                double x, y, z;
                if (!double.TryParse(xyz[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x)) continue;
                if (!double.TryParse(xyz[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y)) continue;
                if (!double.TryParse(xyz[2], NumberStyles.Float, CultureInfo.InvariantCulture, out z)) continue;
                list.Add(new TubePoint(x, y, z));
            }
            return list;
        }

        private static string ReadString(CustomPropertyManager cpm, string name)
        {
            try
            {
                string val = "", resolved = "";
                if (!cpm.Get4(name, false, out val, out resolved)) return "";
                if (!string.IsNullOrEmpty(resolved)) return resolved;
                return val ?? "";
            }
            catch
            {
                return "";
            }
        }

        private static double ReadDouble(CustomPropertyManager cpm, string name, double fallback)
        {
            string text = ReadString(cpm, name);
            double value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return value;
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value)) return value;
            return fallback;
        }

        private static void Add(CustomPropertyManager cpm, string name, string value)
        {
            cpm.Add3(name, (int)swCustomInfoType_e.swCustomInfoText, value ?? "", 1);
        }

        #endregion
    }
}
