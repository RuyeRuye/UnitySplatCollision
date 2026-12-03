using System;

namespace SplatCollision
{
    /// <summary>Reentrant canonical queries; borrowed aliases must remain unchanged.</summary>
    public sealed partial class SvoVoxelCollision
    {
        /// <summary>Immutable candidate direction and U/V sampling axes, replacing numeric column positions with named fields.</summary>
        readonly struct SurfaceCandidate
        {
            internal readonly int X, Y, Z, Ux, Uy, Uz, Vx, Vy, Vz;

            internal SurfaceCandidate(int x, int y, int z, int ux, int uy, int uz, int vx, int vy, int vz)
            {
                X = x; Y = y; Z = z;
                Ux = ux; Uy = uy; Uz = uz;
                Vx = vx; Vy = vy; Vz = vz;
            }
        }

        // Inline value records avoid repeated rectangular-array indexing in scoring; upstream row order and values are retained.
        static readonly SurfaceCandidate[] SurfaceCandidates =
        {
            new SurfaceCandidate(1, 0, 0, 0, 1, 0, 0, 0, 1),
            new SurfaceCandidate(0, 1, 0, 1, 0, 0, 0, 0, 1),
            new SurfaceCandidate(0, 0, 1, 1, 0, 0, 0, 1, 0),
            new SurfaceCandidate(1, 0, 1, 0, 1, 0, -1, 0, 1),
            new SurfaceCandidate(1, 0, -1, 0, 1, 0, 1, 0, 1),
            new SurfaceCandidate(1, 1, 0, 0, 0, 1, -1, 1, 0),
            new SurfaceCandidate(1, -1, 0, 0, 0, 1, 1, 1, 0),
            new SurfaceCandidate(0, 1, 1, 1, 0, 0, 0, -1, 1),
            new SurfaceCandidate(0, 1, -1, 1, 0, 0, 0, 1, 1),
        };

        /// <summary>Occupancy-derived nine-direction estimate, not a stored triangle normal.</summary>
        public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection)
        {
            if (!point.IsFinite || !rayDirection.IsFinite)
                return default;
            point = ApplyLegacyCorrection(point);
            rayDirection = ApplyLegacyCorrection(rayDirection);
            var reader = Data.CaptureReader();
            var metadata = Data.Metadata;
            double nudge = VoxelResolution * .25;
            int x = (int)Math.Floor((point.X + Math.Sign(rayDirection.X) * nudge - metadata.GridMin.X) / VoxelResolution);
            int y = (int)Math.Floor((point.Y + Math.Sign(rayDirection.Y) * nudge - metadata.GridMin.Y) / VoxelResolution);
            int z = (int)Math.Floor((point.Z + Math.Sign(rayDirection.Z) * nudge - metadata.GridMin.Z) / VoxelResolution);
            int bestScore = -1;
            var normal = new SvoVector3(0, 1, 0);
            for (int candidateIndex = 0; candidateIndex < 9; candidateIndex++)
            {
                var candidate = SurfaceCandidates[candidateIndex];
                int dx = candidate.X, dy = candidate.Y, dz = candidate.Z;
                double dot = rayDirection.X * dx + rayDirection.Y * dy + rayDirection.Z * dz;
                if (Math.Abs(dot) < 1e-6)
                    continue;
                int sign = dot < 0 ? 1 : -1, sx = dx * sign, sy = dy * sign, sz = dz * sign;
                int score = ScoreSurfaceCandidate(ref reader, x, y, z, sx, sy, sz, candidate);
                if (score > bestScore)
                {
                    bestScore = score;
                    double magnitude = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) > 1 ? 1 / Math.Sqrt(2) : 1;
                    normal = new SvoVector3(sx * magnitude, sy * magnitude, sz * magnitude);
                }
            }
            return ApplyLegacyCorrection(normal);
        }

        static int ScoreSurfaceCandidate(ref SvoTreeReader reader, int x, int y, int z, int sx, int sy, int sz, in SurfaceCandidate candidate)
        {
            int score = 0;
            for (int depth = 1; depth >= -1; depth--)
            {
                int layer = 0;
                for (int offsetU = -2; offsetU <= 2; offsetU++)
                    for (int offsetV = -2; offsetV <= 2; offsetV++)
                    {
                        int px = x + offsetU * candidate.Ux + offsetV * candidate.Vx - sx * depth;
                        int py = y + offsetU * candidate.Uy + offsetV * candidate.Vy - sy * depth;
                        int pz = z + offsetU * candidate.Uz + offsetV * candidate.Vz - sz * depth;
                        if (reader.IsSolid(px, py, pz) && !reader.IsSolid(px + sx, py + sy, pz + sz))
                            layer++;
                    }
                score = Math.Max(score, layer);
            }
            return score;
        }
    }
}
