using System.Collections;
using System.Threading;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplatCollision.Tests
{
    public sealed class SvoLifecycleTests
    {
        GameObject scene, root, eye;
        SvoCollider source; SvoCharacterController character; SvoClickNavigation click;

        static SvoCollisionData Floor()
        {
            var m = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            return SvoCollisionData.FromBytes(m, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
        }

        static SvoMotionFrame Frame(SvoCollider source)
        {
            var frame = source.GetComponent<SvoMotionFrame>();
            if (frame == null) frame = source.gameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(source.Root, source.Mapping);
            return frame;
        }

        [SetUp]
        public void Create()
        {
            scene = new GameObject("SVO test source");
            root = new GameObject("SVO test root");
            eye = new GameObject("SVO test eye");
            source = scene.AddComponent<SvoCollider>();
            source.ConfigureRoot(root.transform);
            Assert.That(source.Load(Floor()), Is.True, source.LastError);
            eye.transform.position = new Vector3(1.5f, 3, -1.5f);
            character = eye.AddComponent<SvoCharacterController>();
            character.UpdateAutomatically = false;
            character.Configure(Frame(source));
            click = eye.AddComponent<SvoClickNavigation>();
            click.Configure(character);
            character.Tick(0);
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(eye);
            Object.DestroyImmediate(scene);
            if (root != null)
                Object.DestroyImmediate(root);
        }

        [UnityTest]
        public IEnumerator RootMovesActorAndTargetWithoutReloadingData()
        {
            int version = source.DataVersion;
            var before = eye.transform.position;
            Assert.That(click.TryNavigateTo(new Vector3(3, 1, -3), Vector3.up));
            root.transform.position = new Vector3(10, 4, -7);
            root.transform.rotation = Quaternion.Euler(0, 35, 0);
            character.Tick(0);
            Assert.That(Vector3.Distance(eye.transform.position, root.transform.TransformPoint(before)), Is.LessThan(1e-4));
            Assert.That(source.DataVersion, Is.EqualTo(version));
            yield return null;
            Assert.That(click.IsNavigating);
        }

        [UnityTest]
        public IEnumerator ChildActorIsNotMovedTwiceByRootMotion()
        {
            eye.transform.SetParent(root.transform, true);
            var before = eye.transform.localPosition;
            root.transform.SetPositionAndRotation(new Vector3(7, 2, 3), Quaternion.Euler(0, 65, 0));
            character.Tick(0);
            Assert.That(Vector3.Distance(eye.transform.position, root.transform.TransformPoint(before)), Is.LessThan(1e-4));
            yield return null;
        }

        [Test]
        public void PausedControllerCanInitializeBeforeFirstTick()
        {
            // The shared controller already ticked in SetUp. A fresh rig exercises first entry while paused.
            var rig = new GameObject("Paused before first tick");
            try
            {
                rig.transform.position = new Vector3(2, 3, -2);
                var walk = rig.AddComponent<SvoCharacterController>();
                walk.UpdateAutomatically = false;
                walk.Configure(Frame(source));
                walk.SetPaused(true);
                Assert.That(walk.IsInitialized, Is.False);
                Assert.That(walk.TryInitialize(), Is.True, walk.LastError);
                Assert.That(walk.IsInitialized);
                Assert.That(walk.IsPaused);
                Assert.That(walk.Tick(.1f), Is.False);
            }
            finally { Object.DestroyImmediate(rig); }
        }

        [Test]
        public void TeleportAfterMotorInvalidationPreservesPause()
        {
            Assert.That(character.IsInitialized);
            character.SetPaused(true);
            Assert.That(character.IsInitialized, Is.False);
            var pose = new Pose(new Vector3(2, 3, -2), Quaternion.Euler(0, 35, 0));
            Assert.That(character.TryTeleport(pose, false), Is.True, character.LastError);
            Assert.That(character.IsInitialized);
            Assert.That(character.IsPaused);
            Assert.That(Vector3.Distance(character.EyePosition, pose.position), Is.LessThan(1e-4f));
            Assert.That(Quaternion.Angle(eye.transform.rotation, pose.rotation), Is.LessThan(.05f));
        }

        [Test]
        public void TeleportUsesUpdatedHoverHeight()
        {
            character.SetPaused(true);
            character.HoverHeight = .05f;
            var pose = new Pose(new Vector3(2, 3, -2), Quaternion.identity);
            Assert.That(character.TryTeleport(pose, true), Is.True, character.LastError);
            Assert.That(character.FootPosition.y, Is.EqualTo(1.05f).Within(1e-4f));
            Assert.That(character.Motor.HoverHeight, Is.EqualTo(.05).Within(1e-5));
            Assert.That(character.IsPaused);
        }

        [Test]
        public void FailedTeleportPreservesPausedPose()
        {
            character.SetPaused(true);
            var before = new Pose(eye.transform.position, eye.transform.rotation);
            int notifications = 0;
            character.Teleported += () => notifications++;
            source.Unload();
            var pose = new Pose(new Vector3(2, 3, -2), Quaternion.Euler(0, 45, 0));
            Assert.That(character.TryTeleport(pose), Is.False);
            Assert.That(character.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.Unavailable));
            Assert.That(character.IsPaused);
            Assert.That(eye.transform.position, Is.EqualTo(before.position));
            Assert.That(eye.transform.rotation, Is.EqualTo(before.rotation));
            Assert.That(notifications, Is.Zero);
        }

        [UnityTest]
        public IEnumerator PauseAndTeleportCancelTargetAndClearMotion()
        {
            Assert.That(click.TryNavigateTo(new Vector3(3, 1, -3), Vector3.up));
            character.SetPaused(true);
            yield return null;
            Assert.That(click.IsNavigating, Is.False);
            var p = eye.transform.position;
            character.SetMoveInput(Vector2.up);
            Assert.That(character.Tick(.1f), Is.False);
            Assert.That(eye.transform.position, Is.EqualTo(p));
            character.SetPaused(false);
            Assert.That(character.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity)));
            Assert.That(character.Motor.Velocity.Length, Is.Zero);
        }

        [UnityTest]
        public IEnumerator PickedSourceReplacementCancelsOnlyItsTargetAndUnloadStopsMotion()
        {
            Assert.That(click.TryNavigate(new Ray(new Vector3(3, 3, -3), Vector3.down)));
            Assert.That(source.Load(Floor()), Is.True, source.LastError);
            yield return null;
            Assert.That(click.IsNavigating, Is.False);
            source.Unload();
            Assert.That(character.Tick(.1f), Is.False);
            Assert.That(source.IsReady, Is.False);
            Assert.That(source.Load(Floor()), Is.True, source.LastError);
            Assert.That(character.Tick(0));
            source.enabled = false;
            Assert.That(character.Tick(.1f), Is.False);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ScalingReconfiguresWorldDimensionsAndDestroyedRootStopsActor()
        {
            root.transform.localScale = Vector3.one * 2;
            Assert.That(character.Tick(0));
            Assert.That(character.Motor.UnitsPerMeter, Is.EqualTo(.5));
            Assert.That(character.Motor.CapsuleRadius, Is.EqualTo(.1).Within(1e-6));
            Object.Destroy(root);
            yield return null;
            Assert.That(character.Tick(.1f), Is.False);
            Assert.That(character.LastError, Does.Contain("Root"));
        }

        [UnityTest]
        public IEnumerator CancelledLoadNeverReplacesPreviouslyReadyData()
        {
            int version = source.DataVersion;
            var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            var task = source.LoadAsync("nonexistent.voxel.json", cancellationToken: cancellation.Token);
            while (!task.IsCompleted)
                yield return null;
            Assert.That(task.IsCanceled);
            Assert.That(source.DataVersion, Is.EqualTo(version));
            Assert.That(source.IsReady);
            cancellation.Dispose();
        }

        [UnityTest]
        public IEnumerator HeldJumpDoesNotAutoRepeat()
        {
            character.SetJumpHeld(true);
            double maximum = character.Motor.Position.Y;
            for (int i = 0; i < 180; i++)
            {
                character.Tick(1f / 60);
                maximum = System.Math.Max(maximum, character.Motor.Position.Y);
            }
            double landed = character.Motor.Position.Y;
            Assert.That(maximum, Is.GreaterThan(landed + .2));
            Assert.That(character.Motor.Grounded);
            character.SetJumpHeld(false);
            character.Tick(1f / 60);
            character.SetJumpHeld(true);
            character.Tick(1f / 60);
            Assert.That(character.Motor.Velocity.Y, Is.GreaterThan(0));
            yield return null;
        }
    }
}
