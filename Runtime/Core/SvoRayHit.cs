namespace SplatCollision
{
    /// <summary>Canonical ray hit with original raw voxel identity.</summary>
    public readonly struct SvoRayHit
    {
        /// <summary>Intersection point in the enclosing API space.</summary>
        public readonly SvoVector3 Point;

        /// <summary>Ray parameter; distance only for a normalized direction.</summary>
        public readonly double Parameter;

        /// <summary>Whether this ray reports leaving occupied space.</summary>
        public readonly bool ExitSolid;

        /// <summary>Raw voxel X, possibly outside the grid for an exit.</summary>
        public readonly int VoxelX, VoxelY, VoxelZ;

        /// <summary>Canonical ray hit with original raw voxel identity.</summary>
        public SvoRayHit(SvoVector3 p, double t, bool exit, int x, int y, int z)
        {
            Point = p;
            Parameter = t;
            ExitSolid = exit;
            VoxelX = x;
            VoxelY = y;
            VoxelZ = z;
        }
    }
}
