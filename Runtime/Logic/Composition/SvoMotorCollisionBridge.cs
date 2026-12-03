using System;

namespace SplatCollision
{
    /// <summary>Internal control-flow exit for the upstream bool-only interface.</summary>
    public sealed class MotorQueryAbortedException : Exception
    {
        public CollisionQueryStatus Status
        {
            get;
        }

        public MotorQueryAbortedException(CollisionQueryStatus status) : base("Collision operation could not complete: " + status) { Status = status; }
    }

    /// <summary>One stable adapter per motor. Only its operation scope is replaced; source identity never selects a frame.</summary>
    public sealed class SvoMotorCollisionBridge : ISvoCollision
    {
        CollisionQueryScope scope;
        MotionFrameSnapshot frame;
        CollisionHit lastHit;
        SvoVector3 lastPoint, lastDirection;
        bool active, hasHit;

        public double VoxelResolution => throw new InvalidOperationException("A composed environment has no single voxel resolution. Use the composition spawn policy.");

        public void Begin(in CollisionQueryScope queryScope, in MotionFrameSnapshot motionFrame)
        {
            if (active)
                throw new InvalidOperationException("Motor bridge operations cannot nest.");
            scope = queryScope;
            frame = motionFrame;
            active = true;
            hasHit = false;
        }

        public void End()
        {
            active = hasHit = false;
            scope = default;
            lastHit = default;
        }

        void Require()
        {
            if (!active || !scope.IsValid)
                throw new MotorQueryAbortedException(CollisionQueryStatus.Stale);
        }

        static void Check(CollisionQueryStatus status)
        {
            if (status != CollisionQueryStatus.Complete)
                throw new MotorQueryAbortedException(status);
        }

        public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false)
        {
            Require();
            hit = default;
            hasHit = false;
            double length = direction.Length;
            if (!origin.IsFinite || !direction.IsFinite || length <= 1e-15)
                throw new MotorQueryAbortedException(CollisionQueryStatus.InvalidInput);
            var ray = new CollisionRayRequest(frame.ToWorldPoint(origin), frame.ToWorldVector(direction), maxParameter * length * frame.Scale, exitSolid);
            Check(scope.Raycast(ray, out var worldHit, out bool found));
            if (!found)
                return false;
            lastHit = worldHit;
            lastPoint = frame.ToLocalPoint(worldHit.Point);
            lastDirection = direction;
            hasHit = true;
            hit = new SvoRayHit(lastPoint, worldHit.Distance / (length * frame.Scale), worldHit.Kind == CollisionHitKind.Exit, int.MinValue, int.MinValue, int.MinValue);
            return true;
        }

        public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection)
        {
            Require();
            if (!hasHit || (point - lastPoint).LengthSquared > 1e-20 || (rayDirection - lastDirection).LengthSquared > 1e-20)
                throw new MotorQueryAbortedException(CollisionQueryStatus.Stale);
            Check(scope.GetNormal(lastHit, out var normal));
            return frame.ToLocalVector(normal).Normalized;
        }

        public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push) => QueryCapsule(center, 0, radius, out push);

        public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            Require();
            var shape = new CollisionShape(frame.ToWorldPoint(center), radius * frame.Scale, frame.Y, halfHeight * frame.Scale);
            var result = scope.Resolve(shape);
            Check(result.Status);
            if (!result.Converged)
                throw new MotorQueryAbortedException(CollisionQueryStatus.Unavailable);
            push = frame.ToLocalVector(result.Correction);
            return push.LengthSquared > 0;
        }
    }
}
