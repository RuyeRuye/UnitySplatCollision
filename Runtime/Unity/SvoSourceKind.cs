namespace SplatCollision
{
    /// <summary>Inspector binding used by SvoCollider.LoadAsync without an explicit address.</summary>
    public enum SvoSourceKind
    {
        // Existing scenes have no discriminator. Zero must keep their serialized asset binding.
        /// <summary>Self-contained imported SvoCollisionAsset.</summary>
        Asset = 0,
        /// <summary>Absolute HTTP or HTTPS voxel JSON address.</summary>
        Url = 1,
        /// <summary>Voxel JSON path relative to StreamingAssets, including URI-backed platforms.</summary>
        StreamingAssets = 2,
        /// <summary>Absolute native file path on the target device.</summary>
        LocalPath = 3
    }
}
