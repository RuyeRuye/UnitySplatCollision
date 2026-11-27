using System;

namespace SplatCollision
{
    internal static class SvoMath
    {
        internal static bool Finite(double x) => !double.IsNaN(x) && !double.IsInfinity(x);

        internal static double Clamp(double v, double min, double max) => Math.Max(min, Math.Min(max, v));

        internal static double ShortestAngle(double a) => ((a % 360 + 540) % 360) - 180;

        internal static double Wrap(double a) => (a % 360 + 360) % 360;

        internal static int PopCount(uint n)
        {
            n -= (n >> 1) & 0x55555555u;
            n = (n & 0x33333333u) + ((n >> 2) & 0x33333333u);
            return (int)((((n + (n >> 4)) & 0x0f0f0f0fu) * 0x01010101u) >> 24);
        }
    }
}
