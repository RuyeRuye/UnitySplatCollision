using System;

namespace SplatCollision
{
    /// <summary>Linear body-versus-environment integration, not a rigidbody solver. No body pairs, mass exchange, angular dynamics or synthetic floor.</summary>
    public sealed class SplatBodyMotor
    {
        public SvoVector3 Position
        {
            get; private set;
        }

        public SvoVector3 PreviousPosition
        {
            get; private set;
        }

        public SvoVector3 Velocity
        {
            get; set;
        }

        public bool IsInitialized
        {
            get; private set;
        }

        public bool Grounded
        {
            get; private set;
        }

        public CollisionQueryStatus LastStatus { get; private set; } = CollisionQueryStatus.Unavailable;

        public void Invalidate()
        {
            IsInitialized = false;
            Grounded = false;
            Velocity = default;
        }

        bool Fail(CollisionQueryStatus status)
        {
            LastStatus = status;
            Invalidate();
            return false;
        }

        public bool TryInitialize(in CollisionQueryScope scope, in CollisionShape shape, bool adjustPosition = false)
        {
            if (!shape.IsValid)
                return Fail(CollisionQueryStatus.InvalidInput);

            var status = scope.Validate(shape, CollisionCapabilities.Correction | CollisionCapabilities.Constraints | CollisionCapabilities.StrictOverlap);
            if (status != CollisionQueryStatus.Complete)
                return Fail(status);

            var position = shape.Center;
            if (adjustPosition)
            {
                var result = scope.Resolve(shape);
                if (result.Status != CollisionQueryStatus.Complete || !result.Converged)
                    return Fail(result.Status == CollisionQueryStatus.Complete ? CollisionQueryStatus.Unavailable : result.Status);
                position += result.Correction;
            }

            status = scope.EvaluateResidual(shape.At(position), out _, out var tolerance);
            if (status != CollisionQueryStatus.Complete || tolerance != CollisionToleranceState.Within)
                return Fail(status == CollisionQueryStatus.Complete ? CollisionQueryStatus.Unavailable : status);

            // Capability flags alone do not prove the backend can produce contacts for this shape.
            Span<CollisionContactConstraint> contacts = stackalloc CollisionContactConstraint[32];
            status = scope.QueryConstraints(shape.At(position), contacts, out _);
            if (status != CollisionQueryStatus.Complete)
                return Fail(status);

            Position = PreviousPosition = position;
            Velocity = default;
            Grounded = false;
            IsInitialized = true;
            LastStatus = CollisionQueryStatus.Complete;
            return true;
        }

        public bool TryStep(in CollisionQueryScope scope, in CollisionShape shape, double dt, SvoVector3 gravity, bool isKinematic = false, SvoVector3? moveTarget = null)
        {
            if (!IsInitialized)
                return Fail(CollisionQueryStatus.Unavailable);
            if (!shape.IsValid || !MotionFrameSnapshot.Finite(dt) || dt <= 0 || !gravity.IsFinite || !Velocity.IsFinite || moveTarget.HasValue && !moveTarget.Value.IsFinite)
                return Fail(CollisionQueryStatus.InvalidInput);

            var velocity = isKinematic ? moveTarget.HasValue ? (moveTarget.Value - Position) / dt : default : Velocity + gravity * dt;
            var displacement = velocity * dt;
            double demanded = Math.Ceiling(displacement.Length / (shape.Radius * .5));
            if (demanded > 64 || dt > .25)
                return Fail(CollisionQueryStatus.BudgetExceeded);

            int steps = Math.Max(1, (int)demanded);
            var position = Position;
            bool grounded = false;
            Span<CollisionContactConstraint> contacts = stackalloc CollisionContactConstraint[32];

            for (int step = 0; step < steps; step++)
            {
                var candidate = position + velocity * (dt / steps);
                var result = scope.Resolve(shape.At(candidate));
                if (result.Status != CollisionQueryStatus.Complete || !result.Converged)
                    return Fail(result.Status == CollisionQueryStatus.Complete ? CollisionQueryStatus.Unavailable : result.Status);
                candidate += result.Correction;

                var status = scope.QueryConstraints(shape.At(candidate), contacts, out int count);
                if (status != CollisionQueryStatus.Complete)
                    return Fail(status);

                for (int i = 0; i < count; i++)
                {
                    var normal = contacts[i].Normal;
                    if (!normal.IsFinite || normal.LengthSquared < .99)
                        return Fail(CollisionQueryStatus.InvalidInput);
                    grounded |= SvoVector3.Dot(normal, -gravity.Normalized) > .5;
                }

                // Project linear velocity onto the intersection of individual contact half-spaces.
                // Accumulated positional correction is deliberately never used as a normal.
                for (int pass = 0; pass < 16; pass++)
                {
                    bool changed = false;
                    for (int i = 0; i < count; i++)
                    {
                        double inward = SvoVector3.Dot(velocity, contacts[i].Normal);
                        if (inward < -1e-10)
                        {
                            velocity -= contacts[i].Normal * inward;
                            changed = true;
                        }
                    }
                    if (!changed)
                        break;
                }

                for (int i = 0; i < count; i++)
                    if (SvoVector3.Dot(velocity, contacts[i].Normal) < -1e-8)
                        return Fail(CollisionQueryStatus.BudgetExceeded);

                position = candidate;
            }

            if (!scope.IsValid)
                return Fail(CollisionQueryStatus.Stale);

            PreviousPosition = Position;
            Position = position;
            Velocity = isKinematic ? (position - PreviousPosition) / dt : velocity;
            Grounded = grounded;
            LastStatus = CollisionQueryStatus.Complete;
            return true;
        }
    }
}
