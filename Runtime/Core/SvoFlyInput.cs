namespace SplatCollision
{
    /// <summary>Display-frame flight deltas in camera-local right/up/forward axes; angles use degrees.</summary>
    public struct SvoFlyInput
    {
        /// <summary>Local displacements in data units; positive forward follows the full camera pitch.</summary>
        public double MoveRight, MoveUp, MoveForward;

        /// <summary>Positive yaw turns canonical left; positive pitch looks up.</summary>
        public double YawDelta, PitchDelta;
    }
}
