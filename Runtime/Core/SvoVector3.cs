using System;

namespace SplatCollision
{
    /// <summary>Engine-independent double precision vector in normalized Viewer coordinates.</summary>
    public readonly struct SvoVector3
    {
        /// <summary>Vector components in the enclosing API coordinate space.</summary>
        public readonly double X, Y, Z;

        /// <summary>Double vector in canonical Viewer space unless the API states otherwise.</summary>
        public SvoVector3(double x, double y, double z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>Squared Euclidean length.</summary>
        public double LengthSquared => X * X + Y * Y + Z * Z;

        /// <summary>Euclidean length.</summary>
        public double Length => Math.Sqrt(LengthSquared);

        /// <summary>Whether every component is finite.</summary>
        public bool IsFinite => SvoMath.Finite(X) && SvoMath.Finite(Y) && SvoMath.Finite(Z);

        /// <summary>Unit vector, or zero for a near-zero vector.</summary>
        public SvoVector3 Normalized
        {
            get
            {
                double length = Length;
                return length > 1e-15 ? this / length : default;
            }
        }

        /// <summary>Componentwise vector arithmetic; both operands must use the same coordinate space.</summary>
        public static SvoVector3 operator +(SvoVector3 a, SvoVector3 b) => new SvoVector3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

        /// <summary>Componentwise vector arithmetic; both operands must use the same coordinate space.</summary>
        public static SvoVector3 operator -(SvoVector3 a, SvoVector3 b) => new SvoVector3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

        /// <summary>Componentwise vector arithmetic; both operands must use the same coordinate space.</summary>
        public static SvoVector3 operator -(SvoVector3 a) => new SvoVector3(-a.X, -a.Y, -a.Z);

        /// <summary>Componentwise vector arithmetic; both operands must use the same coordinate space.</summary>
        public static SvoVector3 operator *(SvoVector3 a, double s) => new SvoVector3(a.X * s, a.Y * s, a.Z * s);

        /// <summary>Componentwise vector arithmetic; both operands must use the same coordinate space.</summary>
        public static SvoVector3 operator /(SvoVector3 a, double s) => a * (1 / s);

        /// <summary>Dot product.</summary>
        public static double Dot(SvoVector3 a, SvoVector3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        /// <summary>Right-handed cross product in the enclosing coordinate space.</summary>
        public static SvoVector3 Cross(SvoVector3 a, SvoVector3 b) => new SvoVector3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        /// <summary>Unclamped linear interpolation.</summary>
        public static SvoVector3 Lerp(SvoVector3 a, SvoVector3 b, double t) => a + (b - a) * t;

        /// <inheritdoc/>
        public override string ToString() => $"({X:G9}, {Y:G9}, {Z:G9})";
    }
}
