using System;

namespace SplatCollision
{
    /// <summary>Display-frame input. Movement is a delta (keyboard uses normalized axes * 4 * dt).</summary>
    public struct SvoWalkInput
    {
        /// <summary>Frame displacements along local right/forward, and yaw/pitch look deltas in degrees.</summary>
        public double MoveRight, MoveForward, YawDelta, PitchDelta;

        /// <summary>Held jump signal; release is required before another jump.</summary>
        public bool JumpHeld;

        /// <summary>Normalizes horizontal axes and converts to display-frame displacement.</summary>
        public static SvoWalkInput FromAxes(double x, double forward, bool jump, double dt, double multiplier = 1)
        {
            double length = Math.Sqrt(x * x + forward * forward);
            double scale = length > 1 ? 1 / length : 1;
            return new SvoWalkInput { MoveRight = x * scale * 4 * dt * multiplier, MoveForward = forward * scale * 4 * dt * multiplier, JumpHeld = jump };
        }
    }
}
