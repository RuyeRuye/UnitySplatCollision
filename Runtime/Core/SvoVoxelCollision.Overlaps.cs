using System;

namespace SplatCollision
{
    /// <summary>Reentrant canonical queries; borrowed aliases must remain unchanged.</summary>
    public sealed partial class SvoVoxelCollision
    {
        /// <summary>True for strict geometric penetration; exact tangency is clear. No iterative correction is computed.</summary>
        public bool OverlapsSphere(SvoVector3 center, double radius) => OverlapsCapsule(center, 0, radius);

        /// <summary>Tests an inner-segment-half-height capsule in canonical space; radius includes any desired safety margin.</summary>
        public bool OverlapsCapsule(SvoVector3 center, double halfHeight, double radius)
        {
            if (!center.IsFinite || !SvoMath.Finite(halfHeight) || !SvoMath.Finite(radius) || radius <= 0 || halfHeight < 0)
                return false;
            center = ApplyLegacyCorrection(center);
            var m = Data.Metadata;
            if (m.NodeCount == 0)
                return false;
            double r = m.VoxelResolution, bottom = center.Y - halfHeight, top = center.Y + halfHeight;
            int x0 = Lower(center.X - radius, m.GridMin.X, r), x1 = Upper(center.X + radius, m.GridMin.X, r, m.SizeX);
            int y0 = Lower(bottom - radius, m.GridMin.Y, r), y1 = Upper(top + radius, m.GridMin.Y, r, m.SizeY);
            int z0 = Lower(center.Z - radius, m.GridMin.Z, r), z1 = Upper(center.Z + radius, m.GridMin.Z, r, m.SizeZ);
            var reader = Data.CaptureReader();
            for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        if (!reader.IsSolid(x, y, z))
                        {
                            if (reader.Kind == 0)
                                x = Math.Min(x1, reader.MaxX - 1);
                            continue;
                        }
                        double vx = m.GridMin.X + x * r, vy = m.GridMin.Y + y * r, vz = m.GridMin.Z + z * r;
                        double dx = center.X - SvoMath.Clamp(center.X, vx, vx + r), dz = center.Z - SvoMath.Clamp(center.Z, vz, vz + r);
                        double dy = top < vy ? vy - top : bottom > vy + r ? bottom - (vy + r) : 0;
                        if (dx * dx + dy * dy + dz * dz < radius * radius)
                            return true;
                    }
            return false;
        }
    }
}
