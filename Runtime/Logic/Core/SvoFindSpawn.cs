using System;

namespace SplatCollision
{
    // collision/find-spawn.ts: voxel-spaced Chebyshev shells; independent of camera/motor state.
    internal static class SvoFindSpawn
    {
        internal static bool TryFindSphereSpawn(ISvoCollision collision, SvoVector3 origin, double radius, out SvoVector3 result)
        {
            result = origin;
            double step = collision.VoxelResolution, reach = 3 * radius, bestDistSquared = double.PositiveInfinity;
            if (!SvoMath.Finite(step) || step <= 0)
                return false;
            // Bound entry work for pathological radius/resolution ratios; failure honestly leaves collision Held.
            double cells = Math.Ceiling(reach / step);
            if (cells > 32)
                return !collision.QuerySphere(origin, radius, out _);
            bool found = false;
            for (int shell = 0; shell <= (int)cells; shell++)
            {
                if (shell * step * (shell * step) >= bestDistSquared)
                    break;
                for (int dy = -shell; dy <= shell; dy++)
                    for (int dz = -shell; dz <= shell; dz++)
                    {
                        int stride = Math.Abs(dy) == shell || Math.Abs(dz) == shell ? 1 : 2 * shell;
                        for (int dx = -shell; dx <= shell; dx += stride)
                        {
                            double distanceSquared = (dx * dx + dy * dy + dz * dz) * step * step;
                            if (distanceSquared >= bestDistSquared || distanceSquared > reach * reach)
                                continue;
                            var candidate = new SvoVector3(origin.X + dx * step, origin.Y + dy * step, origin.Z + dz * step);
                            if (collision.QuerySphere(candidate, radius, out _))
                                continue;
                            bestDistSquared = distanceSquared;
                            result = candidate;
                            found = true;
                        }
                    }
            }
            return found;
        }
    }
}
