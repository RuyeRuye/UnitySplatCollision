using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SvoLiveNavigationTests
    {
        [Test]
        public void WalkLiveModifierChangesSpeedNotTurnOrTargetAndIsNotSquared()
        {
            var a = new SvoWalkSource(); var b = new SvoWalkSource();
            a.NavigateTo(new SvoVector3(0, 0, -100), 3); b.NavigateTo(new SvoVector3(0, 0, -100), 3);
            var normal = a.Update(.01, default, 0, 1, 1);
            var boost = b.Update(.01, default, 0, 1, 2);
            Assert.That(boost.MoveForward, Is.EqualTo(normal.MoveForward * 2).Within(1e-12));
            Assert.That(boost.YawDelta, Is.EqualTo(normal.YawDelta));
            var slow = b.Update(.01, new SvoVector3(0, 0, -.24), 0, 1, .001);
            Assert.That(slow.MoveForward, Is.EqualTo(.00012).Within(1e-12));
            var position = new SvoVector3(0, 0, -.24);
            for (int i = 0; i < 200; i++) { var frame = b.Update(.01, position, 0, 1, .001); position += new SvoVector3(0, 0, -frame.MoveForward); }
            Assert.That(b.IsActive, "Legitimate slow progress must not trip a fixed-speed blocked threshold.");
        }

        [Test]
        public void FlightLiveScaleAffectsCruiseBeforeAccelerationAndKeepsBrakingBound()
        {
            var target = new SvoFlySource(); target.NavigateTo(new SvoVector3(0, 0, -100));
            var position = new SvoVector3(); double before = 0, after = 0;
            for (int i = 0; i < 100; i++) { var frame = target.Update(.02, position, 0, 0); position += new SvoVector3(0, 0, -frame.MoveForward); before = frame.MoveForward; }
            for (int i = 0; i < 100; i++) { var frame = target.Update(.02, position, 0, 0, 90, 1, .25); position += new SvoVector3(0, 0, -frame.MoveForward); after = frame.MoveForward; }
            Assert.That(target.IsActive); Assert.That(after, Is.EqualTo(before * .25).Within(1e-10));
            target.NavigateTo(position + new SvoVector3(0, 0, -1));
            var close = target.Update(.02, position, 0, 0, 90, 1, 100);
            Assert.That(close.MoveForward, Is.LessThan(.25 * (1 - System.Math.Exp(-1.75 * .02)) + 1e-12));
        }
    }
}
