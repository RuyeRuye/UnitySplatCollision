using System;

namespace SplatCollision
{
    /// <summary>Three-dimensional click-to-fly deltas with FOV standoff, acceleration/braking and blocked detection. No pathfinding.</summary>
    public sealed class SvoFlySource
    {
        SvoVector3 target;
        double yawRate, pitchRate, speed, multiplier = 1, previousDemand;
        SvoProgressTracker progress;

        /// <summary>Creates an independent flight input source with no active target.</summary>
        public SvoFlySource() => progress.Reset();

        /// <summary>Whether a target remains active.</summary>
        public bool IsActive { get; private set; }

        /// <summary>Canonical target point; valid after NavigateTo.</summary>
        public SvoVector3 Target => target;

        /// <summary>Most recent completion reason.</summary>
        public SvoNavigationResult LastResult { get; private set; }

        /// <summary>Begins or redirects a flight. Redirecting preserves turn rates and speed, matching the upstream source.</summary>
        public void NavigateTo(SvoVector3 point, double speedMultiplier = 1)
        {
            if (!point.IsFinite || !SvoMath.Finite(speedMultiplier) || speedMultiplier <= 0)
                throw new ArgumentException("Invalid flight target/speed.");
            if (!IsActive)
                yawRate = pitchRate = speed = 0;
            target = point;
            multiplier = speedMultiplier;
            IsActive = true;
            LastResult = SvoNavigationResult.None;
            progress.Reset();
            previousDemand = 0;
        }

        /// <summary>Cancels an active flight and clears its dynamics.</summary>
        public void Cancel(SvoNavigationResult reason = SvoNavigationResult.Cancelled)
        {
            if (!IsActive)
                return;
            IsActive = false;
            yawRate = pitchRate = speed = 0;
            progress.Reset();
            LastResult = reason;
        }

        /// <summary>Computes frame deltas before motor Tick. FOV is vertical degrees, and distances use canonical units.</summary>
        public SvoFlyInput Update(double dt, SvoVector3 position, double yaw, double pitch, double fov = 90, double unitsPerMeter = 1, double liveSpeedScale = 1)
        {
            if (!SvoMath.Finite(dt) || dt < 0 || !position.IsFinite || !SvoMath.Finite(yaw) || !SvoMath.Finite(pitch) || !SvoMath.Finite(fov) || !SvoMath.Finite(unitsPerMeter) || unitsPerMeter <= 0 || !SvoMath.Finite(liveSpeedScale) || liveSpeedScale <= 0)
                throw new ArgumentException("Invalid flight navigation update.");
            if (!IsActive)
                return default;
            var delta = target - position;
            double distance = delta.Length;
            double halfFov = SvoMath.Clamp(fov, 15, 120) * Math.PI / 180 * .5;
            double stop = SvoMath.Clamp(.75 / Math.Tan(halfFov), .75, 4) * unitsPerMeter, remaining = Math.Max(0, distance - stop);
            if (remaining <= .03 * unitsPerMeter && speed <= .05 * unitsPerMeter)
            {
                Cancel(SvoNavigationResult.Arrived);
                return default;
            }
            if (dt <= 0)
                return default;
            // Very close redirects may retain old forward speed; avoid the upstream 0/0 direction singularity.
            if (distance <= 1e-15)
            {
                speed = Math.Max(0, speed - 8 * unitsPerMeter * dt);
                return default;
            }
            var direction = delta * (1 / distance);
            double yawDiff = SvoTargetNavigation.GetYawDiffToTarget(delta.X, delta.Z, yaw);
            double pitchDiff = SvoTargetNavigation.GetPitchToDirection(direction.Y) - pitch;
            double alpha = 1 - Math.Exp(-16 * dt);
            yawRate = SvoTargetNavigation.SmoothTurnRate(yawRate, yawDiff, 180, 4, alpha);
            pitchRate = SvoTargetNavigation.SmoothTurnRate(pitchRate, pitchDiff, 180, 4, alpha);
            double yawStep = SvoTargetNavigation.ClampTurnStep(yawRate, yawDiff, dt), pitchStep = SvoTargetNavigation.ClampTurnStep(pitchRate, pitchDiff, dt);
            yawRate = yawStep / dt;
            pitchRate = pitchStep / dt;
            SvoFlyMotor.Basis(yaw + yawStep, pitch + pitchStep, out var forward, out _, out _);
            double alignment = SvoMath.Clamp(SvoVector3.Dot(forward, direction), 0, 1), t = SvoMath.Clamp((alignment - .05) / .9, 0, 1), alignmentScale = t * t * (3 - 2 * t);
            double maximum = Math.Min(4 * unitsPerMeter * multiplier * liveSpeedScale, Math.Min(Math.Sqrt(2 * 8 * unitsPerMeter * remaining), remaining * 1.75));
            speed = SvoTargetNavigation.Approach(speed, maximum, (maximum > speed ? 6 * unitsPerMeter * alignmentScale : 8 * unitsPerMeter) * dt);
            double move = Math.Min(speed * dt, remaining * (1 - Math.Exp(-1.75 * dt)));
            bool trackProgress = alignment > .5 && (liveSpeedScale == 1 && multiplier == 1 ? speed > .25 * unitsPerMeter : previousDemand > 1e-12);
            double blockedSpeed = liveSpeedScale == 1 && multiplier == 1 ? .25 * unitsPerMeter : Math.Min(.25 * unitsPerMeter, previousDemand * .15);
            if (progress.Evaluate(distance, dt, blockedSpeed, .5, trackProgress))
                Cancel(SvoNavigationResult.Blocked);
            if (IsActive)
            {
                progress.RecordDistance(distance);
                previousDemand = move / dt;
            }
            return new SvoFlyInput { MoveForward = move > 0 ? move : 0, YawDelta = yawStep, PitchDelta = pitchStep };
        }
    }
}
