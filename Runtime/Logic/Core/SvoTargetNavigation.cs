using System;

namespace SplatCollision
{
    // Corresponds to cameras/target-navigation.ts; inputs and returned deltas stay engine-independent.
    internal static class SvoTargetNavigation
    {
        internal static double Approach(double value, double target, double maxDelta) => value < target ? Math.Min(target, value + maxDelta) : Math.Max(target, value - maxDelta);

        internal static double GetYawToTarget(double dx, double dz) => Math.Atan2(-dx, -dz) * 180 / Math.PI;

        internal static double GetYawDiffToTarget(double dx, double dz, double yaw) => SvoMath.ShortestAngle(GetYawToTarget(dx, dz) - yaw);

        internal static double GetPitchToDirection(double directionY) => Math.Asin(SvoMath.Clamp(directionY, -1, 1)) * 180 / Math.PI;

        // The caller supplies the existing smoothing expression, shared by Fly's two axes.
        internal static double SmoothTurnRate(double currentRate, double angleDiff, double maxTurnRate, double turnGain, double smoothing) => currentRate + (SvoMath.Clamp(angleDiff * turnGain, -maxTurnRate, maxTurnRate) - currentRate) * smoothing;

        internal static double ClampTurnStep(double rate, double remaining, double dt)
        {
            double step = rate * dt;
            if (Math.Abs(remaining) < 1e-4)
                return 0;
            return Math.Sign(step) == Math.Sign(remaining) && Math.Abs(step) > Math.Abs(remaining) ? remaining : step;
        }
    }

    // Value-owned per source. Reset explicitly initializes Infinity; default(struct) is not a begun search.
    internal struct SvoProgressTracker
    {
        double previousDistance, blockedTime;

        internal void Reset()
        {
            previousDistance = double.PositiveInfinity;
            blockedTime = 0;
        }

        internal bool Evaluate(double distance, double dt, double blockedSpeed, double blockedDuration, bool active = true)
        {
            if (!active || double.IsPositiveInfinity(previousDistance) || dt <= 0)
                return false;
            if (blockedSpeed > 0 && (previousDistance - distance) / dt < blockedSpeed)
            {
                blockedTime += dt;
                return blockedTime >= blockedDuration;
            }
            blockedTime = 0;
            return false;
        }

        internal void RecordDistance(double distance) => previousDistance = distance;
    }
}
