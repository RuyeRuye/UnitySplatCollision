using System;
using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplatCollision.Tests
{
    public sealed class SvoFlightLifecycleTests
    {
        GameObject owner;
        SvoCollider source;
        SvoCharacterController walk;
        SvoFlyController fly;
        SvoClickNavigation click;
        SvoRoamingController modes;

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
            owner = new GameObject("flight lifecycle");
            source = owner.AddComponent<SvoCollider>();
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            Assert.That(source.Load(SvoCollisionData.FromBytes(metadata, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 })), Is.True, source.LastError);
            owner.transform.position = new Vector3(1.5f, 2.8f, -1.5f);
            walk = owner.AddComponent<SvoCharacterController>();
            walk.Configure(Frame(source));
            walk.UpdateAutomatically = false;
            walk.AdjustSpawn = false;
            fly = owner.AddComponent<SvoFlyController>();
            fly.Configure(Frame(source));
            fly.UpdateAutomatically = false;
            fly.AdjustSpawn = false;
            click = owner.AddComponent<SvoClickNavigation>();
            click.Configure(fly);
            modes = owner.AddComponent<SvoRoamingController>();
            modes.Configure(walk, fly, click);
        }

        [TearDown]
        public void Cleanup()
        {
            UnityEngine.Object.DestroyImmediate(owner);
        }

        [Test]
        public void BothModesReuseOneNavigatorAndOnlySuccessfulSwitchRebindsIt()
        {
            Assert.That(owner.GetComponents<SvoClickNavigation>().Length, Is.EqualTo(1));
            Assert.That(click.Controller, Is.SameAs(walk));
            walk.Tick(0);
            Assert.That(click.TryNavigateTo(new Vector3(3, 1, -3), Vector3.up));
            int completed = 0;
            click.Completed += _ => completed++;
            Assert.That(modes.TrySetMode(SvoRoamingMode.Walk));
            Assert.That(click.IsNavigating);
            Assert.That(completed, Is.Zero);
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly));
            Assert.That(click.Controller, Is.SameAs(fly));
            Assert.That(modes.ActiveNavigation, Is.SameAs(click));
            Assert.That(click.IsNavigating, Is.False);
            Assert.That(completed, Is.EqualTo(1));
        }

        [Test]
        public void ModeSwitchRejectsDifferentRigsWithoutCancellingAppliedNavigation()
        {
            var other = new GameObject("separate rig and replacement host");
            try
            {
                other.transform.position = new Vector3(2, 3, -2);
                fly.Configure(fly.MotionFrame, other.transform);
                var replacedWalk = other.AddComponent<SvoCharacterController>();
                replacedWalk.UpdateAutomatically = false;
                var requestedNavigation = other.AddComponent<SvoClickNavigation>();
                Assert.That(walk.Tick(0), Is.True, walk.LastError);
                Assert.That(click.TryNavigateTo(new Vector3(3, 1, -3), Vector3.up));
                int completed = 0;
                click.Completed += _ => completed++;
                var before = owner.transform.position;
                var otherBefore = other.transform.position;

                Assert.That(modes.TrySetMode(SvoRoamingMode.Fly), Is.False);
                modes.Configure(replacedWalk, fly, requestedNavigation);
                Assert.That(modes.Mode, Is.EqualTo(SvoRoamingMode.Walk));
                Assert.That(modes.ActiveController, Is.SameAs(walk));
                Assert.That(modes.ActiveNavigation, Is.SameAs(click));
                Assert.That(walk.enabled && !fly.enabled);
                Assert.That(click.IsNavigating);
                Assert.That(completed, Is.Zero);
                Assert.That(owner.transform.position, Is.EqualTo(before));
                Assert.That(other.transform.position, Is.EqualTo(otherBefore));
            }
            finally { UnityEngine.Object.DestroyImmediate(other); }
        }

        [Test]
        public void DifferentControllerHostsCanHandOffOneRigAndSpawn()
        {
            var rig = new GameObject("driven rig");
            var flyHost = new GameObject("detached fly host");
            try
            {
                var origin = owner.transform.position;
                rig.transform.position = origin + Vector3.up * .5f;
                walk.Configure(walk.MotionFrame, rig.transform);
                var detachedFly = flyHost.AddComponent<SvoFlyController>();
                detachedFly.UpdateAutomatically = false;
                detachedFly.AdjustSpawn = false;
                detachedFly.Configure(walk.MotionFrame, rig.transform);
                detachedFly.enabled = false;
                modes.Configure(walk, detachedFly, click);

                Assert.That(walk.TryInitialize(), Is.True, walk.LastError);
                Assert.That(modes.CaptureSpawn());
                var spawn = rig.transform.position;
                Assert.That(modes.TrySetMode(SvoRoamingMode.Fly), Is.True, detachedFly.LastError);
                Assert.That(modes.DrivenTransform, Is.SameAs(rig.transform));
                Assert.That(rig.transform.position, Is.EqualTo(spawn));
                Assert.That(modes.TryTeleport(new Pose(spawn + Vector3.right, Quaternion.identity), false));
                Assert.That(modes.TryResetToSpawn());
                Assert.That(rig.transform.position, Is.EqualTo(spawn));

                detachedFly.Configure(detachedFly.MotionFrame, flyHost.transform);
                flyHost.transform.position = spawn + Vector3.up;
                Assert.That(modes.HasSpawn, Is.False);
                Assert.That(modes.TryResetToSpawn(), Is.False);
                var reboundSpawn = flyHost.transform.position;
                Assert.That(modes.TryTeleport(new Pose(reboundSpawn + Vector3.right, Quaternion.identity), false));
                Assert.That(modes.TryResetToSpawn());
                Assert.That(flyHost.transform.position, Is.EqualTo(reboundSpawn));
                Assert.That(rig.transform.position, Is.EqualTo(spawn));
                Assert.That(owner.transform.position, Is.EqualTo(origin));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(flyHost);
                UnityEngine.Object.DestroyImmediate(rig);
            }
        }

        [UnityTest]
        public IEnumerator ModeSwitchOwnsEyeAndUiPauseAffectsFlight()
        {
            Assert.That(walk.enabled);
            Assert.That(fly.enabled, Is.False);
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly));
            Assert.That(walk.enabled, Is.False);
            Assert.That(fly.enabled);
            Assert.That(fly.Tick(0));
            var before = owner.transform.position;
            fly.SetMoveInput(Vector3.up);
            Assert.That(fly.Tick(.1f));
            Assert.That(owner.transform.position.y, Is.GreaterThan(before.y));
            modes.SetPaused(true);
            before = owner.transform.position;
            Assert.That(fly.Tick(.1f), Is.False);
            Assert.That(owner.transform.position, Is.EqualTo(before));
            Assert.That(modes.TrySetMode(SvoRoamingMode.Walk));
            Assert.That(walk.IsPaused);
            modes.SetPaused(false);
            Assert.That(walk.Tick(0));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FlightTeleportCancelsTargetAndInvalidQuaternionDoesNotInitialize()
        {
            modes.TrySetMode(SvoRoamingMode.Fly);
            Assert.That(fly.TryTeleport(new Pose(Vector3.one, new Quaternion(0, 0, 0, 0))), Is.False);
            Assert.That(fly.IsInitialized, Is.True, "Successful mode staging already initialized flight; an invalid pose must not discard it.");
            Assert.That(fly.Tick(0));
            Assert.That(click.TryNavigateTo(new Vector3(3, 3, -3), Vector3.up));
            Assert.That(modes.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity), false));
            Assert.That(click.IsNavigating, Is.False);
            Assert.That(owner.transform.position, Is.EqualTo(new Vector3(2, 3, -2)));
            yield return null;
        }

        [UnityTest]
        public IEnumerator PlacementAsyncObservesCancellationAndSourceReplacement()
        {
            var context = new SvoPlacementContext();
            var cancel = new System.Threading.CancellationTokenSource();
            cancel.Cancel();
            var request = new SvoWorldPlacementRequest(new Vector3(2, 1, -2), 2, 2, 2);
            var operation = source.FindPlacementAsync(context, request, cancel.Token);
            while (!operation.IsCompleted)
                yield return null;
            Assert.That(operation.Result.Search.Status, Is.EqualTo(SvoPlacementStatus.Cancelled));
            cancel.Dispose();
        }

        [UnityTest]
        public IEnumerator PlacementSnapshotInvalidatesAfterSameFrameRootMutation()
        {
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(128, 128, 128), 1, 4, 5, 1, 0);
            Assert.That(source.Load(SvoCollisionData.TakeOwnership(metadata, new byte[] { 0, 0, 0, 255 })), Is.True, source.LastError);
            var context = new SvoPlacementContext();
            var operation = source.FindPlacementAsync(context,
                new SvoWorldPlacementRequest(new Vector3(64, 64, -64), 100, 128, 128));
            Assert.That(operation.IsCompleted, Is.False, "Fixture must yield before mutation to exercise a live snapshot.");
            source.Mapping.offset = Vector3.right;
            while (!operation.IsCompleted) yield return null;
            Assert.That(operation.Result.Search.Status, Is.EqualTo(SvoPlacementStatus.Stale));
            Assert.That(operation.Result.Search.HasCandidate, Is.False);
            Assert.That(operation.Result.EyePosition, Is.EqualTo(Vector3.zero));
            Assert.That(operation.Result.Normal, Is.EqualTo(Vector3.zero));
        }

        [UnityTest]
        public IEnumerator SerializedModeRequestAndApiShareOnePosePreservingTransition()
        {
            walk.Tick(0);
            walk.SpeedMultiplier = 3; walk.SetInputSpeedMultiplier(.5f);
            Assert.That(modes.TrySetMode(SvoRoamingMode.Walk));
            Assert.That(walk.NavigationSpeedScale, Is.EqualTo(1.5f), "Same-mode request must not clear transient input.");
            Assert.That(walk.TryTeleport(new Pose(new Vector3(1.5f, 2.8f, -1.5f), Quaternion.Euler(0, 25, 0)), false));
            var before = owner.transform.position; var rotation = owner.transform.rotation;
            fly.AdjustSpawn = true;
            int events = 0; modes.ModeChanged += _ => events++;

            typeof(SvoRoamingController).GetField("mode", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(modes, SvoRoamingMode.Fly);
            Assert.That(modes.Mode, Is.EqualTo(SvoRoamingMode.Walk), "Requested mode must not masquerade as applied state.");
            modes.SendMessage("Update");
            Assert.That(modes.Mode, Is.EqualTo(SvoRoamingMode.Fly));
            Assert.That(fly.enabled && !walk.enabled);
            Assert.That(fly.Tick(0));
            Assert.That(Vector3.Distance(owner.transform.position, before), Is.LessThan(1e-5));
            Assert.That(Quaternion.Angle(owner.transform.rotation, rotation), Is.LessThan(.001));
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly));
            Assert.That(events, Is.EqualTo(1));
            Assert.That(modes.TrySetMode((SvoRoamingMode)123), Is.False);
            Assert.That(modes.Mode, Is.EqualTo(SvoRoamingMode.Fly));
            yield return null;
        }

        [UnityTest]
        public IEnumerator CommonSpawnSurvivesTeleportModeDataAndRootChangesAndKeepsPause()
        {
            Assert.That(modes.TryResetToSpawn(), Is.False);
            walk.Tick(0);
            Assert.That(modes.CaptureSpawn());
            var before = owner.transform.position;
            Assert.That(modes.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity), false));
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly)); fly.Tick(0);
            Assert.That(source.Load(source.TryGetInstance(out var old) ? old.Data : null), Is.True, source.LastError);
            source.Mapping.offset = new Vector3(10, 4, 5);
            source.Mapping.rotation = new Vector3(0, 30, 0);
            source.Mapping.unitsPerSourceUnit = 2;
            var expected = Matrix4x4.TRS(source.Mapping.offset, Quaternion.Euler(source.Mapping.rotation), Vector3.one * 2).MultiplyPoint3x4(before);
            modes.SetPaused(true);
            Assert.That(modes.TryResetToSpawn());
            Assert.That(fly.IsPaused);
            Assert.That(Vector3.Distance(owner.transform.position, expected), Is.LessThan(1e-4));
            var current = owner.transform.position;
            source.Unload();
            Assert.That(modes.TryResetToSpawn(), Is.False);
            Assert.That(owner.transform.position, Is.EqualTo(current));
            yield return null;
        }

        [UnityTest]
        public IEnumerator UnavailableDestinationDoesNotDisablePreviousWriter()
        {
            walk.Tick(0); var data = source.TryGetInstance(out var i) ? i.Data : null;
            source.Unload();
            var before = owner.transform.position;
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly), Is.False);
            Assert.That(modes.ActiveController, Is.SameAs(walk));
            Assert.That(walk.enabled); Assert.That(fly.enabled, Is.False);
            Assert.That(owner.transform.position, Is.EqualTo(before));
            Assert.That(source.Load(data), Is.True, source.LastError); fly.AdjustSpawn = true;
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly));
            Assert.That(fly.Tick(0));
            Assert.That(Vector3.Distance(owner.transform.position, before), Is.LessThan(1e-5));
            Assert.That(modes.ActiveController, Is.SameAs(fly));
            Assert.That(modes.ActiveNavigation, Is.SameAs(click));
            yield return null;
        }

        [UnityTest]
        public IEnumerator FirstPoiBeforeTickDoesNotBecomeSpawnAndRootTransformCarriesReset()
        {
            var root = new GameObject("spawn root regression");
            try
            {
                source.ConfigureRoot(root.transform);
                Frame(source).Configure(root.transform, source.Mapping);
                var initial = owner.transform.position;
                Assert.That(modes.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity), false));
                root.transform.SetPositionAndRotation(new Vector3(8, 3, 9), Quaternion.Euler(15, 35, 5));
                root.transform.localScale = Vector3.one * 2;
                Assert.That(modes.TryResetToSpawn());
                Assert.That(Vector3.Distance(owner.transform.position, root.transform.TransformPoint(initial)), Is.LessThan(1e-4));
                Assert.That(walk.Motor.Velocity.Length, Is.Zero);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
            yield return null;
        }

        [UnityTest]
        public IEnumerator DifferentMotionFrameCapturesFreshSpawnAndRuntimeEmptyFrameStaysWorld()
        {
            walk.Tick(0); Assert.That(modes.CaptureSpawn());
            var other = new GameObject("other source regression");
            try
            {
                var provider = other.AddComponent<SvoCollider>();
                Assert.That(provider.Load(source.TryGetInstance(out var old) ? old.Data : null), Is.True, provider.LastError);
                walk.Configure(Frame(provider));
                Assert.That(walk.HasSpawn, Is.False, "Rebinding clears the previous frame's spawn before initialization.");
                Assert.That(walk.Tick(0), Is.True, walk.LastError);
                Assert.That(walk.HasSpawn, Is.True, "Initialization captures a fresh spawn in the new frame.");
                Assert.That(modes.HasSpawn, Is.False, "The coordinator must not reuse its previous frame's spawn.");
                var before = owner.transform.position;
                Assert.That(modes.TryResetToSpawn(), Is.False);
                Assert.That(owner.transform.position, Is.EqualTo(before));
                var local = other.AddComponent<SvoFlyController>(); local.UpdateAutomatically = false;
                Assert.That(local.MotionFrame, Is.Null, "Runtime creation does not override explicit world-space defaults.");
                local.Configure(Frame(provider));
                Assert.That(local.MotionFrame, Is.SameAs(Frame(provider)));
            }
            finally { UnityEngine.Object.DestroyImmediate(other); }
            yield return null;
        }
    }
}
