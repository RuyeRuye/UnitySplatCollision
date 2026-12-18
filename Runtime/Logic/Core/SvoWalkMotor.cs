using System;

namespace SplatCollision
{
    /// <summary>Eye-position motor. Not CCD: fixed integration followed by iterative overlap resolution.</summary>
    public sealed partial class SvoWalkMotor
    {
        const double FixedDt = 1.0 / 60;
        ISvoCollision activeCollision, pendingCollision;
        SvoVector3 position, previousPosition, velocity;
        double accumulator, moveX, moveZ, targetYaw, targetPitch;
        double? heldFloorY;
        bool pendingJump, jumpHeld, jumping, hasPosition;
        double unitsPerMeter = 1, capsuleHeight = 1.5, capsuleRadius = .2, eyeHeight = 1.3;

        /// <summary>Authoritative canonical eye position, not interpolated display position.</summary>
        public SvoVector3 Position => position;

        /// <summary>Interpolated canonical eye pose for the fixed-step remainder.</summary>
        public SvoVector3 DisplayPosition => SvoVector3.Lerp(previousPosition, position, accumulator / FixedDt);

        /// <summary>Canonical eye velocity in data units per second.</summary>
        public SvoVector3 Velocity => velocity;

        /// <summary>Canonical yaw degrees; zero faces -Z.</summary>
        public double Yaw { get; private set; }

        /// <summary>Canonical pitch degrees; positive looks up.</summary>
        public double Pitch { get; private set; }

        /// <summary>Whether real or held-floor integration considers the motor grounded.</summary>
        public bool Grounded { get; private set; }

        /// <summary>Real attachment state; Held is not SVO engagement.</summary>
        public SvoCollisionEngagement Engagement => activeCollision != null ? SvoCollisionEngagement.Engaged : pendingCollision != null ? SvoCollisionEngagement.Held : SvoCollisionEngagement.Unavailable;

        /// <summary>Canonical units per business meter.</summary>
        public double UnitsPerMeter => unitsPerMeter;

        /// <summary>Total capsule height in the enclosing API space.</summary>
        public double CapsuleHeight => capsuleHeight;

        /// <summary>Capsule radius in canonical units.</summary>
        public double CapsuleRadius => capsuleRadius;

        /// <summary>Canonical foot-to-eye offset.</summary>
        public double EyeHeight => eyeHeight;

        // Direct Viewer consumers replay the upstream 20 cm suspension. Unity supplies its own contact gap.
        internal double HoverMeters { get; set; } = .2;

        /// <summary>Canonical foot-to-support hover.</summary>
        public double HoverHeight => HoverMeters * unitsPerMeter;

        /// <summary>Capsule center in the enclosing API coordinate space.</summary>
        public SvoVector3 CapsuleCenter => new SvoVector3(position.X, position.Y - eyeHeight + capsuleHeight * .5, position.Z);

        /// <summary>Active or held canonical collision provider.</summary>
        public ISvoCollision Collision => activeCollision ?? pendingCollision;

        /// <summary>Validates meter-based body dimensions and converts using unitsPerMeter.</summary>
        public void ConfigureDimensions(double heightMeters = 1.5, double radiusMeters = .2, double eyeHeightMeters = 1.3, double unitsPerMeter = 1)
        {
            if (!SvoMath.Finite(heightMeters) || !SvoMath.Finite(radiusMeters) || !SvoMath.Finite(eyeHeightMeters) || !SvoMath.Finite(unitsPerMeter) || radiusMeters <= 0 || heightMeters < radiusMeters * 2 || eyeHeightMeters < 0 || eyeHeightMeters > heightMeters || unitsPerMeter <= 0)
                throw new ArgumentException("Invalid capsule dimensions or unit scale.");
            this.unitsPerMeter = unitsPerMeter;
            capsuleHeight = heightMeters * unitsPerMeter;
            capsuleRadius = radiusMeters * unitsPerMeter;
            eyeHeight = eyeHeightMeters * unitsPerMeter;
        }

        /// <summary>Engages only with clearance and support; otherwise holds the pose.</summary>
        public void Attach(ISvoCollision collision)
        {
            if (collision != null && hasPosition && !CanEngage(collision, position))
            {
                Hold(collision);
                return;
            }
            pendingCollision = null;
            heldFloorY = null;
            activeCollision = collision;
        }

        /// <summary>Enters an eye pose with the upstream floor/fit adjustment enabled.</summary>
        public void Enter(SvoVector3 eyePosition, double yaw = 0, double pitch = 0) => Enter(eyePosition, yaw, pitch, true);

        /// <summary>Optionally adjusts the spawn pose. Disabling adjustment retains the pose but still reports Held/Engaged honestly.</summary>
        public void Enter(SvoVector3 eyePosition, double yaw, double pitch, bool adjustSpawn)
        {
            if (!eyePosition.IsFinite || !SvoMath.Finite(yaw) || !SvoMath.Finite(pitch))
                throw new ArgumentException("Non-finite character pose.");
            hasPosition = true;
            position = previousPosition = eyePosition;
            Yaw = targetYaw = yaw;
            Pitch = targetPitch = SvoMath.Clamp(pitch, -90, 90);

            ResetMotion();
            var collision = Collision;
            activeCollision = pendingCollision = null;
            heldFloorY = position.Y - eyeHeight - HoverHeight;
            Grounded = true;
            if (collision != null)
            {
                if (adjustSpawn && !StandOnFloor(collision))
                    Fit(collision, ref position);
                Attach(collision);
            }
            previousPosition = position;
        }

        /// <summary>Clears velocity, input, jump latches and interpolation without moving the eye.</summary>
        public void ResetMotion()
        {
            velocity = default;
            Grounded = false;
            jumping = jumpHeld = pendingJump = false;
            moveX = moveZ = accumulator = 0;
            previousPosition = position;
        }

        /// <summary>Consumes one display frame; walking integrates at fixed 1/60 s with at most ten substeps.</summary>
        public void Update(double dt, SvoWalkInput input)
        {
            if (!SvoMath.Finite(dt) || dt < 0 || !SvoMath.Finite(input.MoveRight) || !SvoMath.Finite(input.MoveForward) || !SvoMath.Finite(input.YawDelta) || !SvoMath.Finite(input.PitchDelta))
                throw new ArgumentException("Invalid motor input/time.");
            targetYaw = SvoMath.Wrap(targetYaw + input.YawDelta);
            targetPitch = SvoMath.Clamp(targetPitch + input.PitchDelta, -90, 90);
            if (dt > 0)
            {
                double alpha = 1 - Math.Pow(.95, dt * 1000);
                Yaw = SvoMath.Wrap(Yaw) + SvoMath.ShortestAngle(targetYaw - SvoMath.Wrap(Yaw)) * alpha;
                // Pitch is bounded. Wrapping a -90 to +90 sweep would rotate through -270 instead.
                Pitch += (targetPitch - Pitch) * alpha;
            }
            moveX += input.MoveRight;
            moveZ += input.MoveForward;
            pendingJump |= input.JumpHeld;
            accumulator = Math.Min(accumulator + dt, 10 * FixedDt);
            int steps = (int)Math.Floor(accumulator / FixedDt);
            if (steps == 0)
                return;
            double inverseSteps = 1.0 / steps, x = moveX * inverseSteps, z = moveZ * inverseSteps;
            for (int i = 0; i < steps; i++)
            {
                previousPosition = position;
                Step(FixedDt, x, z, pendingJump);
                accumulator -= FixedDt;
            }
            moveX = moveZ = 0;
            pendingJump = false;
        }

        void Step(double dt, double moveRight, double moveForward, bool jump)
        {
            bool wasGrounded = Grounded;
            if (pendingCollision != null && CanEngage(pendingCollision, position))
            {
                activeCollision = pendingCollision;
                pendingCollision = null;
                heldFloorY = null;
            }
            double? groundY = ProbeGround(position);
            if (!groundY.HasValue && activeCollision != null && !FloorBelow(activeCollision, position))
            {
                Hold(activeCollision);
                groundY = heldFloorY;
            }
            if (velocity.Y < 0)
                jumping = false;
            if (jump && !jumping && Grounded && !jumpHeld)
            {
                jumping = true;
                velocity = new SvoVector3(velocity.X, 4 * unitsPerMeter, velocity.Z);
                Grounded = false;
            }
            jumpHeld = jump;
            double velocityY = velocity.Y;
            if (groundY.HasValue && !jumping)
            {
                double targetY = groundY.Value + HoverHeight + eyeHeight, verticalDisplacement = position.Y - targetY;
                if (verticalDisplacement > .1 * unitsPerMeter)
                {
                    velocityY -= 9.8 * unitsPerMeter * dt;
                    if (position.Y + velocityY * dt <= targetY)
                    {
                        position = new SvoVector3(position.X, targetY, position.Z);
                        velocityY = 0;
                    }
                    Grounded = false;
                }
                else
                {
                    velocityY += (-800 * verticalDisplacement - 57 * velocityY) * dt;
                    Grounded = true;
                }
            }
            else
            {
                velocityY -= 9.8 * unitsPerMeter * dt;
                Grounded = false;
            }
            double halfYaw = Yaw * Math.PI / 360;
            double cosHalfYaw = Math.Cos(halfYaw);
            double sinHalfYaw = Math.Sin(halfYaw);
            double moveSpeed = (Grounded ? 7 : 1) * unitsPerMeter;
            var offset = new SvoVector3((cosHalfYaw * cosHalfYaw - sinHalfYaw * sinHalfYaw) * moveRight + (-2 * sinHalfYaw * cosHalfYaw) * moveForward, 0, (-2 * sinHalfYaw * cosHalfYaw) * moveRight + (sinHalfYaw * sinHalfYaw - cosHalfYaw * cosHalfYaw) * moveForward) * moveSpeed;
            double dampingAlpha = 1 - Math.Pow(Grounded ? .99 : .998, dt * 1000);
            double velocityX = velocity.X + offset.X, velocityZ = velocity.Z + offset.Z;
            velocity = new SvoVector3(velocityX + (0 - velocityX) * dampingAlpha, velocityY, velocityZ + (0 - velocityZ) * dampingAlpha);
            position += velocity * dt;
            CheckCollision(wasGrounded);
        }

        void CheckCollision(bool wasGrounded)
        {
            if (activeCollision == null)
                return;
            double half = capsuleHeight * .5 - capsuleRadius;
            SvoVector3 push;
            if (activeCollision is ISvoWalkStepResolver resolver)
            {
                if (!resolver.TryResolveStep(CapsuleCenter, half, capsuleRadius, out push))
                {
                    // A wedged candidate must not poison the next frame or replay momentum into the corner.
                    // The controller still verifies the retained pose in the current scope before publishing it.
                    position = previousPosition;
                    Grounded = wasGrounded;
                    velocity = default;
                    jumping = false;
                    return;
                }
            }
            else if (!activeCollision.QueryCapsule(CapsuleCenter, half, capsuleRadius, out push))
                return;
            if (push.LengthSquared > 0)
            {
                position += push;
                if (push.Y < 0 && velocity.Y > 0)
                    velocity = new SvoVector3(velocity.X, 0, velocity.Z);
                if (!Grounded && push.Y > 0 && velocity.Y < 0)
                {
                    velocity = new SvoVector3(velocity.X, 0, velocity.Z);
                    Grounded = true;
                }
            }
        }
    }
}
