using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CoolTools.Features.CopperTube
{
    /// <summary>设计文档的校验状态。</summary>
    public enum DesignStatus
    {
        /// <summary>没有设计记录（不是本插件生成，或记录被删）。</summary>
        None,
        /// <summary>旧版本生成，只有点位没有指纹。</summary>
        Legacy,
        /// <summary>指纹一致：插件生成且未被人为改动。</summary>
        Verified,
        /// <summary>指纹不一致：检测到人为改动。</summary>
        Modified
    }

    /// <summary>
    /// 设计文档里的一个点位。
    /// X/Y/Z 是相对上一点的偏移（mm，尺寸链），AX/AY/AZ 是累加后的绝对坐标（mm）。
    /// </summary>
    public sealed class DesignPoint
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double AX { get; set; }
        public double AY { get; set; }
        public double AZ { get; set; }

        public DesignPoint()
        {
        }

        public DesignPoint(double x, double y, double z, double ax, double ay, double az)
        {
            X = x; Y = y; Z = z;
            AX = ax; AY = ay; AZ = az;
        }
    }

    /// <summary>
    /// 铜管件的设计文档。写入零件自定义属性（CT_Design），同时镜像到零件旁的
    /// &lt;零件名&gt;.cooltools.json，方便人直接看。
    /// 关键内容：尺寸链（相对偏移）、绝对坐标、半径/外径/壁厚、生成出的特征名、几何指纹。
    /// </summary>
    public sealed class DesignRecord
    {
        public const int CurrentVersion = 1;
        public const string HashAlgoV1 = "sha256-v1";

        public int Version { get; set; }
        public string Tool { get; set; }
        public string Feature { get; set; }
        public string CreatedAt { get; set; }
        public string UpdatedAt { get; set; }
        public List<DesignPoint> Points { get; set; }

        public double BendRadiusMm { get; set; }
        public double OuterDiameterMm { get; set; }
        public double WallThicknessMm { get; set; }

        /// <summary>生成出来的 3D 草图特征名（重新生成时按名删除）。</summary>
        public string PathFeature { get; set; }
        /// <summary>生成出来的扫描特征名。</summary>
        public string SweepFeature { get; set; }

        public string Hash { get; set; }
        public string HashAlgo { get; set; }
        public string HashAt { get; set; }

        public DesignRecord()
        {
            Version = CurrentVersion;
            Tool = "Cool Tools";
            Feature = "CopperTube";
            HashAlgo = HashAlgoV1;
            Points = new List<DesignPoint>();
        }

        /// <summary>由点位表 + 参数构造（自动累加绝对坐标）。</summary>
        public static DesignRecord Create(IList<TubePoint> points, double radiusMm,
            double outerDiameterMm, double wallThicknessMm)
        {
            var record = new DesignRecord();
            double ax = 0, ay = 0, az = 0;
            for (int i = 0; i < points.Count; i++)
            {
                if (i > 0)
                {
                    ax += points[i].X;
                    ay += points[i].Y;
                    az += points[i].Z;
                }
                record.Points.Add(new DesignPoint(points[i].X, points[i].Y, points[i].Z, ax, ay, az));
            }

            record.BendRadiusMm = radiusMm;
            record.OuterDiameterMm = outerDiameterMm;
            record.WallThicknessMm = wallThicknessMm;
            return record;
        }

        /// <summary>点位表（相对坐标），用于回填界面。</summary>
        public List<TubePoint> ToTubePoints()
        {
            var list = new List<TubePoint>();
            if (Points == null) return list;
            foreach (DesignPoint p in Points)
            {
                list.Add(new TubePoint(p.X, p.Y, p.Z));
            }
            return list;
        }

        public string ToJson()
        {
            try
            {
                var serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                return serializer.Serialize(this);
            }
            catch
            {
                return null;
            }
        }

        public static DesignRecord FromJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var serializer = new JavaScriptSerializer();
                serializer.MaxJsonLength = 4 * 1024 * 1024;
                DesignRecord record = serializer.Deserialize<DesignRecord>(json);
                if (record == null) return null;
                if (record.Points == null) record.Points = new List<DesignPoint>();
                return record;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 指纹的“设计意图”部分：只由设计文档里的数值决定，改了点位/半径/壁厚就会变。
        /// </summary>
        public string CanonicalText()
        {
            var sb = new StringBuilder();
            sb.Append("v").Append(Version);
            sb.Append("|R=").Append(F(BendRadiusMm));
            sb.Append("|OD=").Append(F(OuterDiameterMm));
            sb.Append("|W=").Append(F(WallThicknessMm));
            sb.Append("|N=").Append(Points == null ? 0 : Points.Count);

            if (Points != null)
            {
                foreach (DesignPoint p in Points)
                {
                    sb.Append("|P=").Append(F(p.X)).Append(",").Append(F(p.Y)).Append(",").Append(F(p.Z));
                    sb.Append("@").Append(F(p.AX)).Append(",").Append(F(p.AY)).Append(",").Append(F(p.AZ));
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 计算几何指纹：设计意图 + 模型里实际画出来的几何（由 SketchGeometry 提供）。
        /// 任一侧被改动都会导致指纹变化。
        /// </summary>
        public string ComputeHash(string geometryText)
        {
            string text = CanonicalText() + "\nGEO|" + (geometryText ?? "");
            return Sha256Hex(text);
        }

        public static string Sha256Hex(string text)
        {
            using (var sha = SHA256.Create())
            {
                byte[] bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (byte b in bytes)
                {
                    sb.Append(b.ToString("x2", CultureInfo.InvariantCulture));
                }
                return sb.ToString();
            }
        }

        public static string ShortHash(string hex)
        {
            if (string.IsNullOrEmpty(hex)) return "(无)";
            if (hex.Length <= 16) return hex;
            return hex.Substring(0, 8) + "…" + hex.Substring(hex.Length - 4);
        }

        public static string F(double value)
        {
            return value.ToString("F4", CultureInfo.InvariantCulture);
        }
    }

    /// <summary>校验结果。</summary>
    public sealed class DesignCheck
    {
        public DesignStatus Status = DesignStatus.None;
        public string Message = "";
        public string StoredHash = "";
        public string ActualHash = "";
        public readonly List<string> Details = new List<string>();

        public void Add(string line)
        {
            if (!string.IsNullOrEmpty(line)) Details.Add(line);
        }
    }
}
