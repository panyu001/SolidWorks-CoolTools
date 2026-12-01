using System;

namespace CoolTools.Features.HeatExchanger
{
    /// <summary>
    /// 参数化换热器（翅片管式冷凝器 / 蒸发器）的几何参数。
    /// 所有长度单位均为 mm，建模时统一乘 0.001 转成 m。
    ///
    /// 坐标约定（与 SOLIDWORKS 前视基准面一致）：
    ///   X —— 沿翅片长度方向，孔位按「管间距」递增
    ///   Y —— 沿翅片高度方向，孔位按「排间距」递增
    ///   Z —— 管的走向，翅片沿 Z 排布
    /// 第 1 排第 1 个孔固定为原点 (0, 0)，翅片矩形由孔位包围盒 + 孔边距算出。
    /// </summary>
    public sealed class HxParams
    {
        /// <summary>排数（4 排 / 5 排就是这里填 4 或 5）。</summary>
        public int Rows = 4;

        /// <summary>每排孔数（= 每排铜管根数）。</summary>
        public int Columns = 20;

        /// <summary>管间距 S1：同一排相邻两孔的中心距。</summary>
        public double TubePitch = 25.0;

        /// <summary>排间距 S2：相邻两排孔的中心距。</summary>
        public double RowPitch = 22.0;

        /// <summary>叉排布孔：奇数排整体沿 X 偏移半个管间距。</summary>
        public bool Staggered = true;

        /// <summary>铜管外径。</summary>
        public double TubeOuterDia = 9.52;

        /// <summary>铜管壁厚（用于生成空心管）。</summary>
        public double TubeWall = 0.35;

        /// <summary>管两端伸出翅片组 + 端板的长度。</summary>
        public double TubeExtraLength = 12.0;

        /// <summary>翅片片数。</summary>
        public int FinCount = 5;

        /// <summary>片距：相邻两片翅片的中心距。</summary>
        public double FinPitch = 2.5;

        /// <summary>单片刻片厚度。</summary>
        public double FinThickness = 0.12;

        /// <summary>孔中心到翅片边缘的距离。</summary>
        public double FinMargin = 8.0;

        /// <summary>是否生成两侧端板。</summary>
        public bool GenerateEndPlates = true;

        /// <summary>端板厚度。</summary>
        public double EndPlateThickness = 1.5;

        /// <summary>总孔数（= 铜管根数）。</summary>
        public int HoleCount { get { return Rows * Columns; } }

        /// <summary>第 col 列、第 row 排孔位的 X（叉排时奇数排偏移半个管间距）。</summary>
        public double HoleX(int col, int row)
        {
            double x = col * TubePitch;
            if (Staggered && (row % 2) == 1) x += TubePitch / 2.0;
            return x;
        }

        /// <summary>第 row 排孔位的 Y。</summary>
        public double HoleY(int row)
        {
            return row * RowPitch;
        }

        /// <summary>翅片组的 Z 向总宽（首片外表面到末片外表面）。</summary>
        public double StackWidth
        {
            get
            {
                if (FinCount <= 1) return FinThickness;
                return (FinCount - 1) * FinPitch + FinThickness;
            }
        }

        /// <summary>管长 = 翅片组宽 + 两端伸出长度。</summary>
        public double TubeSpan
        {
            get { return StackWidth + 2 * TubeExtraLength; }
        }

        /// <summary>按孔位包围盒 + 孔边距算出翅片矩形（左下 / 右上）。</summary>
        public void GetFinRect(out double x0, out double y0, out double x1, out double y1)
        {
            double minX = double.MaxValue, maxX = double.MinValue;
            double minY = double.MaxValue, maxY = double.MinValue;

            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    double x = HoleX(c, r);
                    double y = HoleY(r);
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }

            if (minX > maxX)
            {
                minX = maxX = 0;
                minY = maxY = 0;
            }

            x0 = minX - FinMargin;
            y0 = minY - FinMargin;
            x1 = maxX + FinMargin;
            y1 = maxY + FinMargin;
        }

        /// <summary>生成前预检。返回 null 表示通过，否则返回可直接显示的中文错误。</summary>
        public string Validate()
        {
            if (Rows < 1 || Rows > 50) return "排数应在 1~50 之间。";
            if (Columns < 1 || Columns > 200) return "每排孔数应在 1~200 之间。";
            if (TubeOuterDia <= 0) return "管外径必须大于 0。";
            if (TubeWall <= 0 || TubeWall * 2 >= TubeOuterDia) return "壁厚必须大于 0 且小于外径的一半。";
            if (TubePitch <= TubeOuterDia) return "管间距必须大于管外径，否则相邻两孔会连成一片。";
            if (RowPitch < TubeOuterDia * 0.9) return "排间距过小，相邻两排管子会干涉（建议不小于管外径）。";
            if (FinMargin <= TubeOuterDia / 2.0) return "孔边距必须大于管半径，否则孔会切到翅片边缘。";
            if (FinCount < 1 || FinCount > 200) return "翅片片数应在 1~200 之间。";
            if (FinThickness <= 0) return "翅片厚度必须大于 0。";
            if (FinPitch <= FinThickness) return "片距必须大于翅片厚度。";
            if (TubeExtraLength < 0) return "管端伸出长度不能为负。";
            if (GenerateEndPlates && EndPlateThickness <= 0) return "端板厚度必须大于 0。";
            return null;
        }
    }
}
