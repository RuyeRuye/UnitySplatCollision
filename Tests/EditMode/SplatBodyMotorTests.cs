using System;
using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SplatBodyMotorTests
    {
        sealed class Plane : CollisionProviderSnapshot, ICollisionProvider
        {
            readonly SvoVector3 normal;
            internal bool Constraints = true;

            internal Plane(SvoVector3 normal) { this.normal = normal; }

            public CollisionProviderSnapshot Capture() => this;

            public override CollisionQueryStatus Status => CollisionQueryStatus.Complete;

            public override CollisionBounds Bounds => default;

            public override CollisionCapabilities Capabilities => base.Capabilities | (Constraints ? CollisionCapabilities.Constraints : CollisionCapabilities.None);

            double Depth(in CollisionShape shape) => shape.Radius + shape.HalfSegment * Math.Abs(SvoVector3.Dot(shape.Axis, normal)) - SvoVector3.Dot(shape.Center, normal);

            public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found) { hit = default; found = false; return Status; }

            public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 value) { value = normal; return Status; }

            public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap) { overlap = Depth(shape) > 0; return Status; }

            public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction) { correction = normal * Math.Max(0, Depth(shape)); return Status; }

            public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
            {
                double depth = Math.Max(0, Depth(shape)); residual = new CollisionResidual(depth > 0 ? CollisionResidualState.Overlapping : CollisionResidualState.Clear, depth, 1e-4); return Status;
            }

            public override CollisionQueryStatus QueryConstraints(in CollisionShape shape, in CollisionFilter filter, Span<CollisionContactConstraint> contacts, out int count)
            {
                count = 0;
                if (!Constraints) return CollisionQueryStatus.Unsupported;
                if (Depth(shape) < -2e-4) return Status;
                if (contacts.Length == 0) return CollisionQueryStatus.BufferTooSmall;
                contacts[0] = new CollisionContactConstraint(normal); count = 1; return Status;
            }
        }

        [TestCase(2)]
        [TestCase(3)]
        public void IndependentWallConstraintsRemoveEveryInwardVelocity(int dimensions)
        {
            using var context = new CollisionContext();
            context.Register(new Plane(new SvoVector3(1, 0, 0)));
            context.Register(new Plane(new SvoVector3(0, 1, 0)));
            if (dimensions == 3) context.Register(new Plane(new SvoVector3(0, 0, 1)));
            using var scope = context.BeginQuery();
            var body = new SplatBodyMotor(); var shape = new CollisionShape(new SvoVector3(.2, .2, .2), .2);
            Assert.That(body.TryInitialize(scope, shape)); body.Velocity = new SvoVector3(-4, -3, -2);
            Assert.That(body.TryStep(scope, shape, .02, default));
            Assert.That(body.Velocity.X, Is.EqualTo(0).Within(1e-10));
            Assert.That(body.Velocity.Y, Is.EqualTo(0).Within(1e-10));
            Assert.That(body.Velocity.Z, Is.EqualTo(dimensions == 3 ? 0 : -2).Within(1e-10));
            Assert.That(body.Position.X, Is.GreaterThanOrEqualTo(.2 - 1e-8));
            Assert.That(body.Position.Y, Is.GreaterThanOrEqualTo(.2 - 1e-8));
        }

        sealed class Source : ICollisionProvider
        {
            readonly CollisionProviderSnapshot snapshot;

            internal Source(CollisionProviderSnapshot snapshot) { this.snapshot = snapshot; }

            public CollisionProviderSnapshot Capture() => snapshot;
        }

        [Test]
        public void RealSvoFloorSupportsGravityWithoutAHeldFloor()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new SvoProviderSnapshot(SvoContractTests.Floor(), MotionFrameSnapshot.World)));
            var body = new SplatBodyMotor(); var shape = new CollisionShape(new SvoVector3(1.5, 3, -1.5), .2);
            using (var scope = context.BeginQuery()) Assert.That(body.TryInitialize(scope, shape));
            for (int i = 0; i < 120; i++)
            {
                using var scope = context.BeginQuery();
                Assert.That(body.TryStep(scope, shape, .02, new SvoVector3(0, -9.8, 0)), Is.True, "step " + i + " status " + body.LastStatus);
            }
            Assert.That(body.Position.Y, Is.EqualTo(1.2).Within(2e-4));
            Assert.That(body.Velocity.Y, Is.EqualTo(0).Within(1e-8)); Assert.That(body.Grounded);
        }

        [Test]
        public void CorrectionOnlyProviderCannotEnableBodyDynamics()
        {
            using var context = new CollisionContext(); context.Register(new Plane(new SvoVector3(0, 1, 0)) { Constraints = false });
            using var scope = context.BeginQuery(); var body = new SplatBodyMotor();
            Assert.That(body.TryInitialize(scope, new CollisionShape(new SvoVector3(0, 1, 0), .2)), Is.False);
            Assert.That(body.LastStatus, Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void KinematicMoveSlidesAndDoesNotApplyGravity()
        {
            using var context = new CollisionContext(); context.Register(new Plane(new SvoVector3(1, 0, 0)));
            using var scope = context.BeginQuery(); var body = new SplatBodyMotor();
            var shape = new CollisionShape(new SvoVector3(.2, 2, 0), .2);
            Assert.That(body.TryInitialize(scope, shape));
            Assert.That(body.TryStep(scope, shape, .02, new SvoVector3(0, -100, 0), true, new SvoVector3(-.2, 2.3, 0)));
            Assert.That(body.Position.X, Is.EqualTo(.2).Within(1e-8));
            Assert.That(body.Position.Y, Is.EqualTo(2.3).Within(1e-8));
        }

        [Test]
        public void FailedStepKeepsCommittedPositionAndInvalidatesWithoutQueries()
        {
            using var context = new CollisionContext(); using var scope = context.BeginQuery();
            var body = new SplatBodyMotor(); var shape = new CollisionShape(new SvoVector3(1, 2, 3), .2);
            Assert.That(body.TryInitialize(scope, shape)); body.Velocity = new SvoVector3(1000, 0, 0);
            Assert.That(body.TryStep(scope, shape, .02, default), Is.False);
            Assert.That(body.LastStatus, Is.EqualTo(CollisionQueryStatus.BudgetExceeded));
            Assert.That(body.Position.X, Is.EqualTo(1)); Assert.That(body.IsInitialized, Is.False); Assert.That(body.Velocity.LengthSquared, Is.Zero);
            scope.Dispose(); body.Invalidate();
        }
    }
}
