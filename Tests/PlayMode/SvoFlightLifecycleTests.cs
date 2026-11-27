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
        SvoClickToFly click;
        SvoRoamingController modes;

        [SetUp]
        public void Create()
        {
            owner = new GameObject("flight lifecycle");
            source = owner.AddComponent<SvoCollider>();
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            source.SetData(SvoCollisionData.FromBytes(metadata, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 }));
            owner.transform.position = new Vector3(1.5f, 2.8f, -1.5f);
            walk = owner.AddComponent<SvoCharacterController>();
            walk.Configure(source);
            walk.UpdateAutomatically = false;
            walk.AdjustSpawn = false;
            fly = owner.AddComponent<SvoFlyController>();
            fly.Configure(source);
            fly.UpdateAutomatically = false;
            fly.AdjustSpawn = false;
            click = owner.AddComponent<SvoClickToFly>();
            click.Configure(fly);
            modes = owner.AddComponent<SvoRoamingController>();
            modes.Configure(walk, fly, null, click);
        }

        [TearDown]
        public void Cleanup()
        {
            UnityEngine.Object.DestroyImmediate(owner);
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
            Assert.That(fly.IsInitialized, Is.False);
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
            source.SetData(SvoCollisionData.TakeOwnership(metadata, new byte[] { 0, 0, 0, 255 }));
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
            Assert.That(walk.TryTeleport(new Pose(new Vector3(1.5f, .5f, -1.5f), Quaternion.Euler(0, 25, 0)), false));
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
            source.SetData(source.TryGetInstance(out var old) ? old.Data : null);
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
        public IEnumerator LateCollisionKeepsModeEntryPoseUntilFirstReadyTick()
        {
            walk.Tick(0); var data = source.TryGetInstance(out var i) ? i.Data : null;
            source.Unload();
            var before = owner.transform.position;
            Assert.That(modes.TrySetMode(SvoRoamingMode.Fly));
            Assert.That(fly.Tick(0), Is.False);
            source.SetData(data); fly.AdjustSpawn = true;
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
        public IEnumerator DifferentSourceCannotReuseCanonicalSpawnAndEmptyReferencesBindLocally()
        {
            walk.Tick(0); Assert.That(modes.CaptureSpawn());
            var other = new GameObject("other source regression");
            try
            {
                var provider = other.AddComponent<SvoCollider>();
                provider.SetData(source.TryGetInstance(out var old) ? old.Data : null);
                walk.Configure(provider); walk.Tick(0);
                Assert.That(walk.HasSpawn, Is.False);
                Assert.That(modes.HasSpawn, Is.False);
                var before = owner.transform.position;
                Assert.That(modes.TryResetToSpawn(), Is.False);
                Assert.That(owner.transform.position, Is.EqualTo(before));
                var local = other.AddComponent<SvoFlyController>(); local.UpdateAutomatically = false;
                Assert.That(local.CollisionSource, Is.SameAs(provider));
            }
            finally { UnityEngine.Object.DestroyImmediate(other); }
            yield return null;
        }
    }
}
