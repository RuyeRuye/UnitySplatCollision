using System;
using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SvoFlyTests
    {
        sealed class BlockedCollision : ISvoCollision
        {
            internal bool Blocked;

            public double VoxelResolution => 1;

            public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxDistance, out SvoRayHit hit, bool exitSolid = false)
            {
                hit = default;
                return false;
            }

            public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push)
            {
                push = default;
                return Blocked;
            }

            public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push) => QuerySphere(center, radius, out push);

            public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 direction) => default;
        }

        [Test]
        public void CollisionReplacementInvalidatesFallbackButSameReferenceRetainsIt()
        {
            var first = new BlockedCollision();
            var mover = new SvoSphereMover { Collision = first };
            var clear = new SvoVector3(1, 2, 3);
            var blocked = new SvoVector3(20, 30, 40);
            mover.Reset(clear);
            first.Blocked = true;
            mover.Collision = first;
            Assert.That(mover.Resolve(blocked), Is.EqualTo(clear), "Reassigning the same reference retains its known clear fallback.");
            mover.Collision = new BlockedCollision { Blocked = true };
            Assert.That(mover.Resolve(blocked), Is.EqualTo(blocked), "A different data source must not reuse an old clear position.");
            mover.Collision = null;
            Assert.That(mover.Resolve(blocked), Is.EqualTo(blocked));
        }

        [Test]
        public void FullCameraBasisMovesVerticallyWithoutGravityOrFixedStep()
        {
            var motor = new SvoFlyMotor();
            motor.Enter(new SvoVector3(1, 2, 3), 0, 90);
            motor.Update(.001, new SvoFlyInput { MoveForward = 1 });
            Assert.That(motor.Position.Y, Is.EqualTo(3).Within(1e-10));
            Assert.That(motor.Position.Z, Is.EqualTo(3).Within(1e-10));
            var before = motor.Position;
            motor.Update(1, default);
            Assert.That(motor.Position, Is.EqualTo(before));
        }

        [Test]
        public void SphereSweepStopsAtFloorAndSlidesTangentially()
        {
            var mover = new SvoSphereMover() { Collision = new SvoVoxelCollision(SvoContractTests.Floor()) };
            var start = new SvoVector3(1.5, 2, 1.5);
            mover.Reset(start);
            var next = mover.Move(start, new SvoVector3(.5, -3, 0));
            Assert.That(next.Y, Is.GreaterThanOrEqualTo(1.1999));
            Assert.That(next.X, Is.GreaterThan(start.X));
            next = mover.Move(next, default);
            Assert.That(next.Y, Is.GreaterThanOrEqualTo(1.1999));
        }

        [Test]
        public void FailedSphereSpawnHoldsAndLateAttachmentEngagesOnlyAfterClear()
        {
            var full = new SvoVoxelCollision(SvoCollisionData.TakeOwnership(SvoContractTests.Metadata(leaves: 0), SvoContractTests.Pack(SvoCollisionData.SolidLeaf)));
            var motor = new SvoFlyMotor();
            motor.Attach(full);
            motor.Enter(new SvoVector3(2, 2, 2));
            Assert.That(motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Held));
            Assert.That(motor.Position, Is.EqualTo(new SvoVector3(2, 2, 2)));
            motor.Update(.1, new SvoFlyInput { MoveUp = 4 });
            motor.Update(.1, default);
            Assert.That(motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Engaged));
            motor.Enter(new SvoVector3(2, 2, 2), 0, 0, false);
            Assert.That(motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Held));
        }

        [Test]
        public void MoverResetDoesNotTeleportToFallbackFromAnOldCollision()
        {
            var mover = new SvoSphereMover() { Collision = new SvoVoxelCollision(SvoContractTests.Floor()) };
            mover.Reset(new SvoVector3(1.5, 2, 1.5));
            mover.Collision = null;
            mover.Reset(new SvoVector3(50, 50, 50));
            Assert.That(mover.Move(new SvoVector3(50, 50, 50), default), Is.EqualTo(new SvoVector3(50, 50, 50)));
        }

        [Test]
        public void FlyTargetArrivesAtFovStandoffAndCancelsBlockedMotion()
        {
            var target = new SvoFlySource();
            target.NavigateTo(new SvoVector3(0, 0, -10));
            var motor = new SvoFlyMotor();
            motor.Enter(default);
            for (int n = 0; n < 1000 && target.IsActive; n++)
                motor.Update(1.0 / 60, target.Update(1.0 / 60, motor.Position, motor.Yaw, motor.Pitch));
            Assert.That(target.LastResult, Is.EqualTo(SvoNavigationResult.Arrived));
            Assert.That((target.Target - motor.Position).Length, Is.InRange(.74, .79));
            target.NavigateTo(new SvoVector3(0, 0, -100));
            for (int n = 0; n < 120 && target.IsActive; n++)
                target.Update(1.0 / 60, default, 0, 0);
            Assert.That(target.LastResult, Is.EqualTo(SvoNavigationResult.Blocked));
            target.NavigateTo(default);
            Assert.That(target.Update(.1, default, 0, 0).MoveForward, Is.Zero);
            Assert.That(target.LastResult, Is.EqualTo(SvoNavigationResult.Arrived));
        }

        [Test]
        public void InvalidFlightPoseAndTimeDoNotMutateState()
        {
            var motor = new SvoFlyMotor();
            motor.Enter(new SvoVector3(1, 2, 3));
            Assert.Throws<ArgumentException>(() => motor.Enter(new SvoVector3(double.NaN, 0, 0)));
            Assert.That(motor.Position, Is.EqualTo(new SvoVector3(1, 2, 3)));
            Assert.Throws<ArgumentException>(() => motor.Update(-1, default));
        }
    }
}
