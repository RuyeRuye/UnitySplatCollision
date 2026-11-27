using System;

namespace SplatCollision
{
    internal sealed partial class ScalarReferenceQueries
    {
        static readonly int[,] Candidates ={
            {1,0,0,0,1,0,0,0,1},{0,1,0,1,0,0,0,0,1},{0,0,1,1,0,0,0,1,0},
            {1,0,1,0,1,0,-1,0,1},{1,0,-1,0,1,0,1,0,1},
            {1,1,0,0,0,1,-1,1,0},{1,-1,0,0,0,1,1,1,0},
            {0,1,1,1,0,0,0,-1,1},{0,1,-1,1,0,0,0,1,1}};

        /// <summary>Occupancy-derived nine-direction estimate, not a stored triangle normal.</summary>
        public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection)
        {
            if (!point.IsFinite || !rayDirection.IsFinite)
                return default;
            point = Flip(point);
            rayDirection = Flip(rayDirection);
            var m = Data.Metadata;
            double nudge = VoxelResolution * .25;
            int x = (int)Math.Floor((point.X + Math.Sign(rayDirection.X) * nudge - m.GridMin.X) / VoxelResolution);
            int y = (int)Math.Floor((point.Y + Math.Sign(rayDirection.Y) * nudge - m.GridMin.Y) / VoxelResolution);
            int z = (int)Math.Floor((point.Z + Math.Sign(rayDirection.Z) * nudge - m.GridMin.Z) / VoxelResolution);
            int best = -1;
            var normal = new SvoVector3(0, 1, 0);
            for (int c = 0; c < 9; c++)
            {
                int dx = Candidates[c, 0], dy = Candidates[c, 1], dz = Candidates[c, 2];
                double dot = rayDirection.X * dx + rayDirection.Y * dy + rayDirection.Z * dz;
                if (Math.Abs(dot) < 1e-6)
                    continue;
                int sign = dot < 0 ? 1 : -1, sx = dx * sign, sy = dy * sign, sz = dz * sign, score = 0;
                for (int depth = 1; depth >= -1; depth--)
                {
                    int layer = 0;
                    for (int a = -2; a <= 2; a++)
                        for (int b = -2; b <= 2; b++)
                        {
                            int px = x + a * Candidates[c, 3] + b * Candidates[c, 6] - sx * depth;
                            int py = y + a * Candidates[c, 4] + b * Candidates[c, 7] - sy * depth;
                            int pz = z + a * Candidates[c, 5] + b * Candidates[c, 8] - sz * depth;
                            if (IsRawVoxelSolid(px, py, pz) && !IsRawVoxelSolid(px + sx, py + sy, pz + sz))
                                layer++;
                        }
                    score = Math.Max(score, layer);
                }
                if (score > best)
                {
                    best = score;
                    double mag = Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) > 1 ? 1 / Math.Sqrt(2) : 1;
                    normal = new SvoVector3(sx * mag, sy * mag, sz * mag);
                }
            }
            return Flip(normal);
        }
    }
}
