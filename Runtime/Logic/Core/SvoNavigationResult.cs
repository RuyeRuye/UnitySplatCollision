namespace SplatCollision
{
    /// <summary>Target termination reason, not a pathfinding result.</summary>
    public enum SvoNavigationResult
    {
        /// <summary>No completed target result yet.</summary>
        None,

        /// <summary>Reached the defined target standoff.</summary>
        Arrived,

        /// <summary>Progress stayed below the threshold for the required duration.</summary>
        Blocked,

        /// <summary>The caller or lifecycle cancelled this operation.</summary>
        Cancelled,
    }
}
