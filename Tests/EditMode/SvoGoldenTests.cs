using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEditor.PackageManager;

namespace SplatCollision.Tests
{
    [Serializable]
    public sealed class ReferenceFixture
    {
        public string revision, metadataJson, binaryBase64;
        public RayCase[] rays; public ShapeCase[] shapes; public FrameCase[] frames; public NavigationCase[] navigation;
    }

    [Serializable]
    public sealed class RayCase
    {
        public double[] origin, direction, point; public bool exit, hit, exitHit;
    }

    [Serializable]
    public sealed class ShapeCase
    {
        public double[] center, push; public double half, radius; public bool hit;
    }

    [Serializable]
    public sealed class FrameCase
    {
        public double dt, yaw, pitch; public double[] input, eye, display, velocity; public bool grounded, held;
    }

    [Serializable]
    public sealed class NavigationCase
    {
        public double dt, yaw, move, yawDelta; public double[] eye; public bool active;
    }

    public sealed class SvoGoldenTests
    {
        ReferenceFixture fixture; SvoVoxelCollision queries;

        static SvoVector3 V(double[] a) => new SvoVector3(a[0], a[1], a[2]);

        static void Equal(double[] expected, SvoVector3 actual, string context)
        {
            Assert.That(actual.X, Is.EqualTo(expected[0]).Within(1e-8), context + " X");
            Assert.That(actual.Y, Is.EqualTo(expected[1]).Within(1e-8), context + " Y");
            Assert.That(actual.Z, Is.EqualTo(expected[2]).Within(1e-8), context + " Z");
        }

        [OneTimeSetUp]
        public void Load()
        {
            var package = PackageInfo.FindForAssembly(typeof(SvoCollider).Assembly);
            fixture = JsonUtility.FromJson<ReferenceFixture>(File.ReadAllText(Path.Combine(package.resolvedPath, "Tests/Fixtures/upstream-1.43.3.json")));
            Assert.That(fixture.revision, Is.EqualTo("453059cefd395e51444188a9909df0b617e3b819"));
            Assert.That(fixture.rays.Length, Is.EqualTo(200));
            Assert.That(fixture.shapes.Length, Is.EqualTo(100));
            Assert.That(fixture.frames.Length, Is.EqualTo(360));
            Assert.That(fixture.navigation.Length, Is.EqualTo(40));
            queries = new SvoVoxelCollision(SvoCollisionLoader.Load(fixture.metadataJson, Convert.FromBase64String(fixture.binaryBase64)));
        }

        [Test]
        public void RaysMatch200UpstreamCases()
        {
            foreach (var r in fixture.rays)
            {
                bool hit = queries.QueryRay(V(r.origin), V(r.direction), 10, out var h, r.exit);
                Assert.That(hit, Is.EqualTo(r.hit));
                if (!hit)
                    continue;
                Equal(r.point, h.Point, "ray");
                Assert.That(h.ExitSolid, Is.EqualTo(r.exitHit));
            }
        }

        [Test]
        public void SphereAndCapsuleMatch100UpstreamCases()
        {
            foreach (var s in fixture.shapes)
            {
                Assert.That(queries.QueryCapsule(V(s.center), s.half, s.radius, out var push), Is.EqualTo(s.hit));
                Equal(s.push, push, "push");
            }
        }

        [Test]
        public void WalkMatches360MixedFrameRateUpdatesIncludingState()
        {
            var motor = new SvoWalkMotor();
            motor.Attach(queries);
            motor.Enter(new SvoVector3(2, 2, 2));
            int frame = 0;

            foreach (var f in fixture.frames)
            {
                var a = f.input;
                motor.Update(f.dt, new SvoWalkInput { MoveRight = a[0], MoveForward = a[1], JumpHeld = a[2] != 0, YawDelta = a[3], PitchDelta = a[4] });
                Equal(f.eye, motor.Position, "eye frame " + frame);
                Equal(f.display, motor.DisplayPosition, "display frame " + frame);
                Equal(f.velocity, motor.Velocity, "velocity frame " + frame);
                Assert.That(motor.Yaw, Is.EqualTo(f.yaw).Within(1e-8));
                Assert.That(motor.Pitch, Is.EqualTo(f.pitch).Within(1e-8));
                Assert.That(motor.Grounded, Is.EqualTo(f.grounded));
                Assert.That(motor.Engagement == SvoCollisionEngagement.Held, Is.EqualTo(f.held));
                frame++;
            }
        }

        [Test]
        public void TargetNavigationMatches40UpstreamFrames()
        {
            var target = new SvoWalkSource();
            target.NavigateTo(new SvoVector3(3, 2, 3));

            foreach (var f in fixture.navigation)
            {
                var input = target.Update(f.dt, V(f.eye), f.yaw);
                Assert.That(input.MoveForward, Is.EqualTo(f.move).Within(1e-8));
                Assert.That(input.YawDelta, Is.EqualTo(f.yawDelta).Within(1e-8));
                Assert.That(target.IsActive, Is.EqualTo(f.active));
            }
        }
    }
}
