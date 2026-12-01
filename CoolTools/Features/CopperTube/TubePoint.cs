namespace CoolTools.Features.CopperTube
{
    /// <summary>
    /// 一个点位。单位 mm。第 1 点固定为原点，其余点为相对于上一点的偏移量。
    /// </summary>
    public sealed class TubePoint
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public TubePoint()
        {
        }

        public TubePoint(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        public override string ToString()
        {
            return string.Format("({0}, {1}, {2})", X, Y, Z);
        }
    }
}
