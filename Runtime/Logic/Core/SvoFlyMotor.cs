using System;

namespace SplatCollision
{
    /// <summary>Frame-driven collision flight without gravity or floor probing. Independent from keyboard smoothing.</summary>
    public sealed class SvoFlyMotor
    {
        SvoSphereMover mover = new SvoSphereMover();
        ISvoCollision pendingCollision;
        bool hasPosition;
        double targetYaw, targetPitch;

        /// <summary>Camera sphere center in canonical coordinates.</summary>
        public SvoVector3 Position { get; private set; }

        /// <summary>Smoothed angles in degrees.</summary>
        public double Yaw { get; private set; }

        /// <summary>Smoothed pitch in degrees, clamped to [-90,90].</summary>
        public double Pitch { get; private set; }

        /// <summary>Canonical units per meter for business speeds and sphere radius.</summary>
        public double UnitsPerMeter { get; private set; } = 1;

        /// <summary>Actual sphere radius in canonical units.</summary>
        public double Radius => mover.Radius;

        /// <summary>Active or held collision reference.</summary>
        public ISvoCollision Collision => mover.Collision ?? pendingCollision;

        /// <summary>Held collision is intentionally detached until the current position becomes clear.</summary>
        public SvoCollisionEngagement Engagement => mover.Collision != null ? SvoCollisionEngagement.Engaged : pendingCollision != null ? SvoCollisionEngagement.Held : SvoCollisionEngagement.Unavailable;

        /// <summary>Reconfigures business dimensions; caller should re-enter after changing units.</summary>
        public void Configure(double radiusMeters = .2, double unitsPerMeter = 1)
        {
            var next = new SvoSphereMover(radiusMeters * unitsPerMeter, unitsPerMeter);
            var collision = Collision;
            mover = next;
            UnitsPerMeter = unitsPerMeter;

            Attach(collision);
        }

        /// <summary>Attaches immediately only at a clear pose. Late collision never silently relocates the camera.</summary>
        public void Attach(ISvoCollision collision)
        {
            if (collision != null && hasPosition && collision.QuerySphere(Position, Radius, out _))
            {
                pendingCollision = collision;
                mover.Collision = null;
            }
            else
            {
                pendingCollision = null;
                mover.Collision = collision;
            }
            mover.Reset(Position);
        }

        /// <summary>Seeds a pose, optionally running the upstream local free-sphere spawn search.</summary>
        public void Enter(SvoVector3 position, double yaw = 0, double pitch = 0, bool adjustSpawn = true)
        {
            if (!position.IsFinite || !SvoMath.Finite(yaw) || !SvoMath.Finite(pitch))
                throw new ArgumentException("Invalid flight pose.");
            var collision = Collision;
            Position = position;
            Yaw = targetYaw = yaw;
            Pitch = targetPitch = SvoMath.Clamp(pitch, -90, 90);
            hasPosition = true;
            if (adjustSpawn && collision != null && SvoFindSpawn.TryFindSphereSpawn(collision, position, Radius, out var spawn))
                Position = spawn;

            Attach(collision);
        }

        /// <summary>Clears pendingCollision angular deltas and the old last-clear fallback, without moving the pose.</summary>
        public void ResetMotion()
        {
            targetYaw = Yaw;
            targetPitch = Pitch;
            mover.Reset(Position);
        }

        /// <summary>Applies one display-frame delta, not the walking fixed-step loop.</summary>
        public void Update(double dt, SvoFlyInput input)
        {
            if (!SvoMath.Finite(dt) || dt < 0 || !SvoMath.Finite(input.MoveRight) || !SvoMath.Finite(input.MoveUp) || !SvoMath.Finite(input.MoveForward) || !SvoMath.Finite(input.YawDelta) || !SvoMath.Finite(input.PitchDelta))
                throw new ArgumentException("Invalid flight input.");
            if (pendingCollision != null && !pendingCollision.QuerySphere(Position, Radius, out _))
                Attach(pendingCollision);
            targetYaw += input.YawDelta;
            targetPitch = SvoMath.Clamp(targetPitch + input.PitchDelta, -90, 90);
            if (dt > 0)
            {
                double dampingAlpha = 1 - Math.Pow(.95, dt * 1000);
                targetYaw = SvoMath.Wrap(targetYaw);
                Yaw = SvoMath.Wrap(Yaw) + SvoMath.ShortestAngle(targetYaw - SvoMath.Wrap(Yaw)) * dampingAlpha;
                // Pitch has hard stops, so a 180° sweep must stay inside the interval.
                Pitch += (targetPitch - Pitch) * dampingAlpha;
            }

            Basis(Yaw, Pitch, out var forward, out var right, out var up);
            var offset = new SvoVector3(right.X * input.MoveRight + up.X * input.MoveUp + forward.X * input.MoveForward,
                right.Y * input.MoveRight + up.Y * input.MoveUp + forward.Y * input.MoveForward, right.Z * input.MoveRight + up.Z * input.MoveUp + forward.Z * input.MoveForward);
            Position = mover.Move(Position, offset);
        }

        internal static void Basis(double yaw, double pitch, out SvoVector3 forward, out SvoVector3 right, out SvoVector3 up)
        {
            double yawRadians = yaw * Math.PI / 180;
            double pitchRadians = pitch * Math.PI / 180;
            double sinYaw = Math.Sin(yawRadians);
            double cosYaw = Math.Cos(yawRadians);
            double sinPitch = Math.Sin(pitchRadians);
            double cosPitch = Math.Cos(pitchRadians);
            forward = new SvoVector3(-sinYaw * cosPitch, sinPitch, -cosYaw * cosPitch);
            right = new SvoVector3(cosYaw, 0, -sinYaw);
            up = new SvoVector3(sinYaw * sinPitch, cosPitch, cosYaw * sinPitch);
        }
    }
}
