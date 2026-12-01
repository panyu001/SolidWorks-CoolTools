using System;

namespace CoolTools.Features.RouteMark
{
    /// <summary>标记类型：管路起点 / 终点。留空表示已清除。</summary>
    public enum RouteMarkKind
    {
        None = 0,
        Start = 1,
        End = 2
    }

    /// <summary>标记挂在哪个实体上。用户选边线或选面都可以。</summary>
    public enum RouteMarkEntityKind
    {
        Edge = 0,
        Face = 1
    }

    /// <summary>
    /// 标记的几何类型：
    ///   Circle   —— 圆形边线 / 圆形端面，圆心 + 轴向 + 半径可以直接当管路端口的原点与方向；
    ///   Cylinder —— 圆柱面，轴线一点 + 轴向 + 半径，用来描述整段管身。
    /// </summary>
    public enum RouteMarkShape
    {
        Circle = 0,
        Cylinder = 1
    }

    /// <summary>
    /// 一条线路标记。坐标一律是“当前文档”的坐标系、单位米：
    /// 零件里就是零件坐标；装配体里已经用组件的 Transform2 换算到装配体坐标。
    /// 注意 Attribute 里存的是组件局部坐标，所以组件挪动后读回来的位置会跟着更新。
    /// </summary>
    public sealed class RouteMark
    {
        public RouteMarkKind Kind = RouteMarkKind.None;
        public RouteMarkEntityKind EntityKind = RouteMarkEntityKind.Edge;
        public RouteMarkShape Shape = RouteMarkShape.Circle;

        /// <summary>所属组件名（装配体里才有值；零件里为空）。</summary>
        public string ComponentName;

        /// <summary>圆心（Circle）或轴线上一点（Cylinder），文档坐标，米。</summary>
        public double Cx, Cy, Cz;

        /// <summary>轴向（单位向量），也是管路从这个端点进出的方向。</summary>
        public double Ax, Ay, Az;

        /// <summary>圆半径 / 圆柱半径，米。</summary>
        public double Radius;

        public double[] Center { get { return new double[] { Cx, Cy, Cz }; } }

        public double[] Axis { get { return new double[] { Ax, Ay, Az }; } }

        public bool IsValid { get { return Kind != RouteMarkKind.None && Radius > 0; } }

        public string KindText
        {
            get
            {
                if (Kind == RouteMarkKind.Start) return "起点";
                if (Kind == RouteMarkKind.End) return "终点";
                return "未标记";
            }
        }

        public string ShapeText
        {
            get
            {
                if (Shape == RouteMarkShape.Cylinder) return "圆柱面";
                return EntityKind == RouteMarkEntityKind.Face ? "圆形面" : "圆形边线";
            }
        }

        public override string ToString()
        {
            string where = string.IsNullOrEmpty(ComponentName) ? "" : "［" + ComponentName + "］";
            return string.Format("{0}｜{1}{2}｜圆心({3:F1}, {4:F1}, {5:F1}) 半径{6:F2} 轴({7:F2}, {8:F2}, {9:F2})",
                KindText, where, ShapeText,
                Cx * 1000.0, Cy * 1000.0, Cz * 1000.0,
                Radius * 1000.0,
                Ax, Ay, Az);
        }
    }
}
