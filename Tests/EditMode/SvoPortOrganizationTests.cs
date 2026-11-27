using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SvoPortOrganizationTests
    {
        [Test]
        public void BlockedWalkReturnsNoFrameWhileBlockedFlyReturnsComputedFrame()
        {
            var walk = new SvoWalkSource();
            walk.NavigateTo(new SvoVector3(0, 0, -10));
            SvoWalkInput walkFrame = default;
            for (int i = 0; i < 20 && walk.IsActive; i++)
                walkFrame = walk.Update(.1, default, 0);
            Assert.That(walk.LastResult, Is.EqualTo(SvoNavigationResult.Blocked));
            Assert.That(walkFrame.MoveForward, Is.Zero);

            var fly = new SvoFlySource();
            fly.NavigateTo(new SvoVector3(0, 0, -10));
            SvoFlyInput flyFrame = default;
            for (int i = 0; i < 20 && fly.IsActive; i++)
                flyFrame = fly.Update(.1, default, 0, 0);
            Assert.That(fly.LastResult, Is.EqualTo(SvoNavigationResult.Blocked));
            Assert.That(flyFrame.MoveForward, Is.GreaterThan(0));
            Assert.That(fly.Update(.1, default, 0, 0).MoveForward, Is.Zero);
        }

        [Test]
        public void ZeroTimeWalkRecordsDistanceAndInactiveFlightGateRetainsBlockedTime()
        {
            var walk = new SvoWalkSource();
            walk.NavigateTo(new SvoVector3(0, 0, -10));
            walk.Update(.1, default, 0);
            var position = new SvoVector3(0, 0, -1);
            walk.Update(0, position, 0);
            walk.Update(.1, position, 0);
            walk.Update(.1, position, 0);
            Assert.That(walk.LastResult, Is.EqualTo(SvoNavigationResult.Blocked));

            var fly = new SvoFlySource();
            fly.NavigateTo(new SvoVector3(0, 0, -10));
            for (int frame = 0; frame < 7; frame++)
                fly.Update(.1, default, frame == 3 ? 180 : 0, 0);
            Assert.That(fly.LastResult, Is.EqualTo(SvoNavigationResult.Blocked));
        }

        [Test]
        public void SphereResolvePreservesClearanceCallsAndSweepKeepsFirstEqualHit()
        {
            var collision = new CountingCollision();
            var mover = new SvoSphereMover { Collision = collision };
            mover.Reset(default);
            collision.ResetCounts();
            mover.Resolve(default);
            Assert.That(collision.SphereCalls, Is.EqualTo(4));
            collision.ResetCounts();
            mover.Move(default, new SvoVector3(1, 0, 0));
            Assert.That(collision.RayCalls, Is.EqualTo(27));
            Assert.That(collision.NormalCalls, Is.EqualTo(3));
            Assert.That(collision.SphereCalls, Is.EqualTo(12));
        }

        sealed class CountingCollision : ISvoCollision
        {
            internal int SphereCalls, RayCalls, NormalCalls;

            public double VoxelResolution => .15;

            internal void ResetCounts() => SphereCalls = RayCalls = NormalCalls = 0;

            public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false)
            {
                RayCalls++;
                hit = new SvoRayHit(origin, 0, false, 0, 0, 0);
                return true;
            }

            public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push)
            {
                SphereCalls++;
                push = default;
                return false;
            }

            public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
            {
                push = default;
                return false;
            }

            public SvoVector3 QuerySurfaceNormal(SvoVector3 point, SvoVector3 rayDirection)
            {
                NormalCalls++;
                return new SvoVector3(0, 1, 0);
            }
        }
    }
}
