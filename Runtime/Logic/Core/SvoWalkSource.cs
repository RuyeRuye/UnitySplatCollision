using System;

namespace SplatCollision
{
    /// <summary>Horizontal target steering with arrival/blocked detection; no route planning.</summary>
    public sealed class SvoWalkSource
    {
        SvoVector3 target;
        double yawRate, multiplier = 1, previousDemand;
        SvoProgressTracker progress;

        /// <summary>Creates an independent walking input source with no active target.</summary>
        public SvoWalkSource() => progress.Reset();

        /// <summary>Whether automatic target steering remains active.</summary>
        public bool IsActive { get; private set; }

        /// <summary>Canonical target, retained after completion for diagnostics.</summary>
        public SvoVector3 Target => target;

        /// <summary>Most recent target completion reason.</summary>
        public SvoNavigationResult LastResult { get; private set; }

        /// <summary>Begins/redirects canonical steering with a positive speed multiplier.</summary>
        public void NavigateTo(SvoVector3 point, double speedMultiplier = 1)
        {
            if (!point.IsFinite || !SvoMath.Finite(speedMultiplier) || speedMultiplier <= 0)
                throw new ArgumentException("Invalid navigation target/speed.");
            target = point;
            multiplier = speedMultiplier;
            IsActive = true;
            LastResult = SvoNavigationResult.None;
            progress.Reset();
            previousDemand = 0;
        }

        /// <summary>Cancels target steering and queued navigation input.</summary>
        public void Cancel(SvoNavigationResult reason = SvoNavigationResult.Cancelled)
        {
            if (!IsActive)
                return;
            IsActive = false;
            yawRate = 0;
            progress.Reset();
            LastResult = reason;
        }

        /// <summary>Produces target steering deltas from the current canonical eye pose; does not move the actor.</summary>
        public SvoWalkInput Update(double dt, SvoVector3 displayPosition, double yaw, double unitsPerMeter = 1, double liveSpeedScale = 1)
        {
            if (!SvoMath.Finite(dt) || dt < 0 || !displayPosition.IsFinite || !SvoMath.Finite(yaw) || !SvoMath.Finite(unitsPerMeter) || unitsPerMeter <= 0 || !SvoMath.Finite(liveSpeedScale) || liveSpeedScale <= 0)
                throw new ArgumentException("Invalid navigation update.");
            if (!IsActive)
                return default;
            double dx = target.X - displayPosition.X, dz = target.Z - displayPosition.Z, distance = Math.Sqrt(dx * dx + dz * dz);
            if (distance < .5 * unitsPerMeter)
            {
                Cancel(SvoNavigationResult.Arrived);
                return default;
            }
            // Scaled motion is judged against the previous command, not a newly changed modifier.
            double blockedSpeed = liveSpeedScale == 1 && multiplier == 1 ? .6 * unitsPerMeter : Math.Min(.6 * unitsPerMeter, previousDemand * .15);
            if (progress.Evaluate(distance, dt, blockedSpeed, .2))
            {
                Cancel(SvoNavigationResult.Blocked);
                return default;
            }
            progress.RecordDistance(distance);
            double difference = SvoTargetNavigation.GetYawDiffToTarget(dx, dz, yaw);
            if (dt > 0)
                yawRate = SvoTargetNavigation.SmoothTurnRate(yawRate, difference, 192, 5, 1 - Math.Exp(-20 * dt));
            double step = SvoTargetNavigation.ClampTurnStep(yawRate, difference, dt);
            yawRate = dt > 0 ? step / dt : yawRate;
            double forward = 4 * multiplier * dt * Math.Max(0, Math.Cos(difference * Math.PI / 180));
            if (liveSpeedScale != 1) forward *= liveSpeedScale;
            previousDemand = dt > 0 ? forward / dt : previousDemand;
            return new SvoWalkInput { YawDelta = step, MoveForward = forward };
        }
    }
}
