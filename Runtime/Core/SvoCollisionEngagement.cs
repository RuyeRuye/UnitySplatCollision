namespace SplatCollision
{
    /// <summary>Distinguishes real SVO attachment from held/unavailable fallback.</summary>
    public enum SvoCollisionEngagement
    {
        /// <summary>No collision provider is attached.</summary>
        Unavailable,

        /// <summary>Collision is pendingCollision; fallback or unrestricted escape remains activeCollision.</summary>
        Held,

        /// <summary>Real SVO collision is activeCollision.</summary>
        Engaged,
    }
}
