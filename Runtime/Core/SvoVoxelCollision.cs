using System;

namespace SplatCollision
{
    /// <summary>Allocation-free, reentrant queries over immutable data; public space includes legacy correction.</summary>
    public sealed partial class SvoVoxelCollision : ISvoCollision
    {
        /// <summary>Shared validated packed data; no per-instance payload copy.</summary>
        public SvoCollisionData Data { get; }

        /// <summary>Edge length of one finest voxel in canonical/source units.</summary>
        public double VoxelResolution => Data.Metadata.VoxelResolution;

        SvoVector3 ApplyLegacyCorrection(SvoVector3 v) => Data.Metadata.LegacyFlipXY ? new SvoVector3(-v.X, -v.Y, v.Z) : v;

        /// <summary>Reentrant canonical queries; borrowed aliases must remain unchanged.</summary>
        public SvoVoxelCollision(SvoCollisionData data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>Queries p=origin+direction*t up to maxParameter; inside-solid defaults to t=0, exitSolid returns its first exit.</summary>
        public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false)
        {
            hit = default;
            if (!origin.IsFinite || !direction.IsFinite || direction.LengthSquared < 1e-30 || double.IsNaN(maxParameter) || maxParameter < 0)
                return false;
            if (!QueryRayRaw(ApplyLegacyCorrection(origin), ApplyLegacyCorrection(direction), maxParameter, out var rawHit, exitSolid))
                return false;
            hit = new SvoRayHit(ApplyLegacyCorrection(rawHit.Point), rawHit.Parameter, rawHit.ExitSolid, rawHit.VoxelX, rawHit.VoxelY, rawHit.VoxelZ);
            return true;
        }

        bool QueryRayRaw(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid)
        {
            hit = default;
            var metadata = Data.Metadata;
            if (metadata.NodeCount == 0)
                return false;
            var reader = Data.CaptureReader();
            double resolution = metadata.VoxelResolution, tNear = 0, tFar = maxParameter;
            if (!Slab(origin.X, direction.X, metadata.GridMin.X, metadata.GridMin.X + metadata.SizeX * resolution, ref tNear, ref tFar) ||
               !Slab(origin.Y, direction.Y, metadata.GridMin.Y, metadata.GridMin.Y + metadata.SizeY * resolution, ref tNear, ref tFar) ||
               !Slab(origin.Z, direction.Z, metadata.GridMin.Z, metadata.GridMin.Z + metadata.SizeZ * resolution, ref tNear, ref tFar))
                return false;
            int ix = Index(origin.X + direction.X * tNear, metadata.GridMin.X, resolution, metadata.SizeX);
            int iy = Index(origin.Y + direction.Y * tNear, metadata.GridMin.Y, resolution, metadata.SizeY);
            int iz = Index(origin.Z + direction.Z * tNear, metadata.GridMin.Z, resolution, metadata.SizeZ);
            int stepX = Math.Sign(direction.X), stepY = Math.Sign(direction.Y), stepZ = Math.Sign(direction.Z);
            double tMaxX = Boundary(origin.X, direction.X, metadata.GridMin.X, ix, resolution);
            double tMaxY = Boundary(origin.Y, direction.Y, metadata.GridMin.Y, iy, resolution);
            double tMaxZ = Boundary(origin.Z, direction.Z, metadata.GridMin.Z, iz, resolution);
            double tDeltaX = Delta(direction.X, resolution);
            double tDeltaY = Delta(direction.Y, resolution);
            double tDeltaZ = Delta(direction.Z, resolution);
            double currentT = tNear;
            bool inside = exitSolid && tNear == 0 && reader.IsSolid(ix, iy, iz);
            long maxSteps = (long)metadata.SizeX + metadata.SizeY + metadata.SizeZ;
            long stepCount = 0;
            while (stepCount < maxSteps)
            {
                if (reader.IsSolid(ix, iy, iz) != inside)
                {
                    hit = new SvoRayHit(origin + direction * currentT, currentT, inside, ix, iy, iz);
                    return true;
                }
                // Uniform terminal regions need no further occupancy lookups. Keep scalar boundary additions
                // (rather than currentT += n*delta) so rounding, tied intermediate cells and exitSolid IDs stay identical.
                bool uniformRegion = reader.Kind == (inside ? 1 : 0);
                do
                {
                    stepCount++;
                    // Strict comparisons preserve the upstream Z, then Y, then X tie order.
                    if (tMaxX < tMaxY)
                    {
                        if (tMaxX < tMaxZ)
                        {
                            currentT = tMaxX;
                            ix += stepX;
                            tMaxX += tDeltaX;
                        }
                        else
                        {
                            currentT = tMaxZ;
                            iz += stepZ;
                            tMaxZ += tDeltaZ;
                        }
                    }
                    else if (tMaxY < tMaxZ)
                    {
                        currentT = tMaxY;
                        iy += stepY;
                        tMaxY += tDeltaY;
                    }
                    else
                    {
                        currentT = tMaxZ;
                        iz += stepZ;
                        tMaxZ += tDeltaZ;
                    }
                    bool outside = ix < 0 || iy < 0 || iz < 0 || ix >= metadata.SizeX || iy >= metadata.SizeY || iz >= metadata.SizeZ;
                    if (outside && inside && currentT <= maxParameter)
                    {
                        hit = new SvoRayHit(origin + direction * currentT, currentT, true, ix, iy, iz);
                        return true;
                    }
                    if (outside || currentT > maxParameter)
                        return false;
                }
                while (uniformRegion && stepCount < maxSteps && ix >= reader.MinX && ix < reader.MaxX && iy >= reader.MinY && iy < reader.MaxY && iz >= reader.MinZ && iz < reader.MaxZ);
            }
            return false;
        }

        static bool Slab(double o, double d, double min, double max, ref double near, ref double far)
        {
            if (Math.Abs(d) <= 1e-12)
                return o >= min && o < max;
            double a = (min - o) / d, b = (max - o) / d;
            if (a > b)
            {
                double tmp = a;
                a = b;
                b = tmp;
            }
            near = Math.Max(near, a);
            far = Math.Min(far, b);
            return near <= far;
        }

        static int Index(double p, double min, double r, int size) => (int)SvoMath.Clamp(Math.Floor((p - min) / r), 0, size - 1);

        static double Boundary(double o, double d, double min, int cell, double r) => Math.Abs(d) > 1e-12 ? (min + (cell + (d > 0 ? 1 : 0)) * r - o) / d : double.PositiveInfinity;

        static double Delta(double d, double r) => Math.Abs(d) > 1e-12 ? r * Math.Abs(1 / d) : double.PositiveInfinity;
    }
}
