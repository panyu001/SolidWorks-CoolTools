using System.Globalization;
using SolidWorks.Interop.sldworks;

namespace CoolTools.Features.HoleDim
{
    /// <summary>
    /// 草图中识别到的一个孔位。
    /// X/Y 是「草图平面局部坐标」的 mm 值，原点就是草图原点，
    /// 不是模型坐标——这样草图建在斜面上时，X 轴/Y 轴仍然是草图自己的方向。
    /// </summary>
    public sealed class HoleDimPoint
    {
        /// <summary>排序后的序号，1 表示最左下（尺寸链起点）。</summary>
        public int Index;

        /// <summary>相对草图原点的 X（mm）。</summary>
        public double XMm;

        /// <summary>相对草图原点的 Y（mm）。</summary>
        public double YMm;

        /// <summary>外圆半径（mm）。实心圆孔时就是孔的半径。</summary>
        public double OuterRadiusMm;

        /// <summary>内圆半径（mm）。只有圆环（同心双圆）才大于 0。</summary>
        public double InnerRadiusMm;

        /// <summary>圆心对应的草图点，标注尺寸时用它参与选择。</summary>
        public ISketchPoint CenterPoint;

        public bool IsRing { get { return InnerRadiusMm > 0; } }

        public bool IsBase;

        public string TypeText { get { return IsRing ? "圆环" : "圆孔"; } }

        public string DiameterText
        {
            get
            {
                if (IsRing)
                {
                    return string.Format(CultureInfo.InvariantCulture, "Ø{0:F2} / Ø{1:F2}",
                        InnerRadiusMm * 2.0, OuterRadiusMm * 2.0);
                }
                return string.Format(CultureInfo.InvariantCulture, "Ø{0:F2}", OuterRadiusMm * 2.0);
            }
        }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0} ({1:F3}, {2:F3}) {3}",
                Index, XMm, YMm, DiameterText);
        }
    }
}
