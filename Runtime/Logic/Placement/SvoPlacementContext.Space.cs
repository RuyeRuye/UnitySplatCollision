using System;

namespace SplatCollision
{
    public sealed partial class SvoPlacementContext
    {
        const int MaxSpaceChecks = 262144;

        bool SpaceFitsBudget(in SvoPlacementSpace space)
        {
            if (!space.IsEnabled) return true;
            double width = space.Kind == SvoPlacementSpaceKind.Cylinder ? 2 * space.Radius : space.Size.X;
            double depth = space.Kind == SvoPlacementSpaceKind.Cylinder ? 2 * space.Radius : space.Size.Z;
            double height = space.Kind == SvoPlacementSpaceKind.Cylinder ? space.Height : space.Size.Y;
            return (width / resolution + 2) * (depth / resolution + 2) * (height / resolution + 2 * request.SupportTolerance / resolution + 6) <= 16384;
        }

        bool ReadSpaceSolid(ref SvoTreeReader reader, int cx, int cy, int cz, out bool value)
        {
            value = false;
            if (spaceChecks >= MaxSpaceChecks)
            {
                status = SvoPlacementStatus.SearchLimit;
                return false;
            }
            spaceChecks++;
            value = reader.IsSolid(metadata.LegacyFlipXY ? metadata.SizeX - 1 - cx : cx, metadata.LegacyFlipXY ? metadata.SizeY - 1 - cy : cy, cz);
            return true;
        }

        bool Clearance(in SvoPlacementCandidate candidate, in SvoPlacementSpace space)
        {
            if (!space.IsEnabled) return true;
            bool circle = space.Kind == SvoPlacementSpaceKind.Cylinder;
            var foot = candidate.FootPosition;
            var size = circle ? new SvoVector3(space.Radius * 2, space.Height, space.Radius * 2) : space.Size;
            var center = foot + (circle ? new SvoVector3(0, space.Height * .5, 0) : space.CenterOffset);
            var a = center - size * .5;
            var b = center + size * .5;
            var max = min + new SvoVector3(metadata.SizeX, metadata.SizeY, metadata.SizeZ) * resolution;
            if (!a.IsFinite || !b.IsFinite || a.X < min.X || a.Y < min.Y || a.Z < min.Z || b.X > max.X || b.Y > max.Y || b.Z > max.Z) return false;
            int ax = Low(a.X, min.X, metadata.SizeX), bx = High(b.X, min.X, metadata.SizeX);
            int az = Low(a.Z, min.Z, metadata.SizeZ), bz = High(b.Z, min.Z, metadata.SizeZ);
            int ay = Low(a.Y, min.Y, metadata.SizeY), by = High(b.Y, min.Y, metadata.SizeY);
            int sy0 = Low(candidate.SurfacePoint.Y - request.SupportTolerance - resolution, min.Y, metadata.SizeY);
            int sy1 = High(candidate.SurfacePoint.Y + request.SupportTolerance, min.Y, metadata.SizeY);
            var reader = queries.Data.CaptureReader();
            for (int zz = az; zz <= bz; zz++)
                for (int xx = ax; xx <= bx; xx++)
                {
                    double vx = min.X + xx * resolution, vz = min.Z + zz * resolution;
                    if (circle)
                    {
                        double dx = center.X - SvoMath.Clamp(center.X, vx, vx + resolution);
                        double dz = center.Z - SvoMath.Clamp(center.Z, vz, vz + resolution);
                        if (dx * dx + dz * dz >= space.Radius * space.Radius) continue;
                    }
                    else if (vx >= b.X || vx + resolution <= a.X || vz >= b.Z || vz + resolution <= a.Z) continue;
                    // Strict volume intersection: a voxel merely touching the boundary is clear.
                    for (int yy = ay; yy <= by; yy++)
                    {
                        double vy = min.Y + yy * resolution;
                        if (vy >= b.Y || vy + resolution <= a.Y) continue;
                        if (!ReadSpaceSolid(ref reader, xx, yy, zz, out bool solid) || solid) return false;
                    }
                    bool supported = false;
                    for (int yy = sy0; yy <= sy1; yy++)
                    {
                        double top = min.Y + (yy + 1) * resolution;
                        if (Math.Abs(top - candidate.SurfacePoint.Y) > request.SupportTolerance) continue;
                        if (!ReadSpaceSolid(ref reader, xx, yy, zz, out bool solid) || !ReadSpaceSolid(ref reader, xx, yy + 1, zz, out bool above)) return false;
                        if (solid && !above) { supported = true; break; }
                    }
                    if (!supported) return false;
                }
            return true;
        }
    }
}
