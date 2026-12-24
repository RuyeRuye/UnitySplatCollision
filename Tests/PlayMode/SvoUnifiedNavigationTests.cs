using NUnit.Framework;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoUnifiedNavigationTests
    {
        GameObject owner, anchor;
        NavigationProbeController controller;
        SvoClickNavigation navigation;

        [SetUp]
        public void Create()
        {
            owner = new GameObject("third-party navigation controller");
            anchor = new GameObject("explicit target anchor");
            controller = owner.AddComponent<NavigationProbeController>();
            navigation = owner.AddComponent<SvoClickNavigation>();
            navigation.MarkerStyle.visible = false;
            navigation.Configure(controller);
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(owner);
            Object.DestroyImmediate(anchor);
        }

        [Test]
        public void CustomCapabilitySteersAnchoredTargetAndCompletesOnce()
        {
            int completed = 0;
            navigation.Completed += result =>
            {
                completed++;
                Assert.That(result, Is.EqualTo(SvoNavigationResult.Arrived));
            };
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up, 1, anchor.transform));
            anchor.transform.position = Vector3.right * 5;
            navigation.SendMessage("Update");
            Assert.That(controller.Steering.Point, Is.EqualTo(new Vector3(5, 0, 1)));
            Assert.That(controller.Steering.Ticks, Is.EqualTo(1));

            controller.Steering.Complete = true;
            navigation.SendMessage("Update");
            navigation.SendMessage("Update");
            navigation.Cancel();
            Assert.That(completed, Is.EqualTo(1));
            Assert.That(navigation.LastResult, Is.EqualTo(SvoNavigationResult.Arrived));
        }

        [Test]
        public void RebindClearsOldStrategyAndRemovesTeleportSubscription()
        {
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up));
            var old = controller.Steering;
            var other = anchor.AddComponent<NavigationProbeController>();
            int cancelled = 0;
            navigation.Completed += _ => cancelled++;
            navigation.Configure(other);
            Assert.That(old.IsActive, Is.False);
            Assert.That(cancelled, Is.EqualTo(1));
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up));

            controller.TryTeleport(default);
            Assert.That(navigation.IsNavigating, Is.True);
            other.TryTeleport(default);
            Assert.That(navigation.IsNavigating, Is.False);
            Assert.That(cancelled, Is.EqualTo(2));
        }

        [TestCase("manual")]
        [TestCase("pause")]
        [TestCase("disabled")]
        [TestCase("destroyedAnchor")]
        public void InvalidLifecycleCancelsOnceWithoutAnotherSteeringTick(string reason)
        {
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up, 1, anchor.transform));
            int cancelled = 0;
            navigation.Completed += _ => cancelled++;
            if (reason == "manual")
                controller.HasManualInput = true;
            if (reason == "pause")
                controller.SetPaused(true);
            if (reason == "disabled")
                controller.enabled = false;
            if (reason == "destroyedAnchor")
                Object.DestroyImmediate(anchor);
            navigation.SendMessage("Update");
            navigation.SendMessage("Update");
            Assert.That(navigation.IsNavigating, Is.False);
            Assert.That(controller.Steering.Ticks, Is.Zero);
            Assert.That(cancelled, Is.EqualTo(1));
        }

        [Test]
        public void RebindingPreservesExplicitCameraForStrategyStandoff()
        {
            var camera = anchor.AddComponent<Camera>();
            camera.fieldOfView = 37;
            navigation.Configure(controller, camera);
            navigation.SetController(controller);
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up));
            navigation.SendMessage("Update");
            Assert.That(controller.Steering.FieldOfView, Is.EqualTo(37));
        }

        [Test]
        public void RejectedSurfacePickKeepsThePreviousBusinessAnchor()
        {
            var source = anchor.AddComponent<SvoCollider>();
            Assert.That(source.Load(SvoCollisionData.FromBytes(
                new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2),
                new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 })), Is.True, source.LastError);
            var target = new Vector3(9, 1, 9);
            Assert.That(navigation.TryNavigateTo(target, Vector3.up));
            controller.Steering.Reject = true;
            Assert.That(navigation.TryNavigate(new Ray(new Vector3(1.5f, 3, -1.5f), Vector3.down)), Is.False);
            navigation.SendMessage("Update");
            Assert.That(navigation.IsNavigating);
            Assert.That(controller.Steering.Point, Is.EqualTo(target));
        }

        [Test]
        public void ScreenPickChangesSteeringCameraOnlyWhenAccepted()
        {
            var previousCamera = anchor.AddComponent<Camera>();
            previousCamera.enabled = false;
            previousCamera.fieldOfView = 37;
            var pickCamera = owner.AddComponent<Camera>();
            pickCamera.enabled = false;
            pickCamera.fieldOfView = 63;
            navigation.Configure(controller, previousCamera);
            var target = new Vector3(9, 1, 9);
            Assert.That(navigation.TryNavigateTo(target, Vector3.up));

            var context = SplatCollisionManager.Default.Context;
            var probe = new PickProbe { ExpectedOwner = owner };
            context.Register(probe);
            try
            {
                controller.Steering.Reject = true;
                Assert.That(navigation.TryNavigateFromScreen(pickCamera, Vector2.zero), Is.False);
                Assert.That(probe.Rays, Is.EqualTo(2));
                navigation.SendMessage("Update");
                Assert.That(navigation.IsNavigating);
                Assert.That(controller.Steering.Point, Is.EqualTo(target));
                Assert.That(controller.Steering.FieldOfView, Is.EqualTo(37));

                controller.Steering.Reject = false;
                Assert.That(navigation.TryNavigateFromScreen(pickCamera, Vector2.zero), Is.True);
                navigation.SendMessage("Update");
                Assert.That(controller.Steering.FieldOfView, Is.EqualTo(63));
            }
            finally { context.Unregister(probe); }
        }

        [TestCase("tap", true)]
        [TestCase("dragBack", false)]
        [TestCase("cancelled", false)]
        [TestCase("longPress", false)]
        [TestCase("uiStart", false)]
        [TestCase("uiEnd", false)]
        [TestCase("differentFinger", false)]
        public void SceneTouchOnlyPicksForAnUnblockedShortTap(string gesture, bool navigates)
        {
            var camera = owner.AddComponent<Camera>();
            camera.enabled = false;
            var input = owner.AddComponent<SvoPlayerInput>();
            var handler = new LookProbe();
            input.Configure(controller, navigation, camera);
            input.RegisterHandler<NavigationProbeController>(_ => handler);
            input.ApplyMovement(default);
            input.IsPointerBlockedAt = point => point.x < 0;

            var context = SplatCollisionManager.Default.Context;
            var collision = new PickProbe { ExpectedOwner = owner };
            context.Register(collision);
            try
            {
                var start = gesture == "uiStart" ? new Vector2(-1, 0) : Vector2.zero;
                var end = gesture == "uiEnd" ? new Vector2(-1, 0) : Vector2.zero;
                input.ProcessTouch(10, start, true, false, false, 0, 1000);
                if (gesture == "tap")
                    input.ProcessTouch(20, Vector2.one * 100, false, false, false, .05f, 1000);
                if (gesture == "dragBack")
                    input.ProcessTouch(10, Vector2.right * 100, false, false, false, .05f, 1000);
                input.ProcessTouch(gesture == "differentFinger" ? 20 : 10, end, false,
                    gesture != "cancelled", gesture == "cancelled", gesture == "longPress" ? 1 : .1f, 1000);

                Assert.That(navigation.IsNavigating, Is.EqualTo(navigates));
                Assert.That(collision.Rays, Is.EqualTo(navigates ? 2 : 0));
                Assert.That(handler.LookCalls, Is.EqualTo(gesture == "dragBack" ? 2 : 0));
            }
            finally { context.Unregister(collision); }
        }

        sealed class LookProbe : ISvoPlayerInputHandler
        {
            internal int LookCalls;

            public void ApplyMovement(in SvoPlayerInputState input) { }

            public void ApplyLook(Vector2 degrees) => LookCalls++;

            public void Clear() { }
        }

        sealed class PickProbe : CollisionProviderSnapshot, ICollisionProvider
        {
            internal object ExpectedOwner;
            internal int Rays;

            public CollisionProviderSnapshot Capture() => this;

            public override CollisionQueryStatus Status => CollisionQueryStatus.Complete;

            public override CollisionBounds Bounds => default;

            public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
            {
                Assert.That(filter.IgnoreOwner, Is.SameAs(ExpectedOwner));
                Rays++;
                found = true;
                hit = new CollisionHit { Point = ray.Origin + ray.Direction, Distance = ray.ExitSolid ? 1 : 0, Kind = ray.ExitSolid ? CollisionHitKind.Exit : CollisionHitKind.Containing, Normal = new SvoVector3(0, 1, 0), HasNormal = ray.ExitSolid };
                return CollisionQueryStatus.Complete;
            }

            public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal) { normal = new SvoVector3(0, 1, 0); return CollisionQueryStatus.Complete; }

            public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap) { overlap = false; return CollisionQueryStatus.Complete; }

            public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction) { correction = default; return CollisionQueryStatus.Complete; }

            public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual) { residual = new CollisionResidual(CollisionResidualState.Clear, 0, 1e-4); return CollisionQueryStatus.Complete; }
        }

        [Test]
        public void SurfacePickUsesDrivenOwnerForBothRaysAndAfterRebind()
        {
            Object.DestroyImmediate(navigation);
            navigation = anchor.AddComponent<SvoClickNavigation>();
            navigation.MarkerStyle.visible = false;
            navigation.Configure(controller);
            var driven = new GameObject("picked from driven rig");
            driven.transform.SetParent(anchor.transform);
            controller.DrivenOverride = driven.transform;
            var probe = new PickProbe { ExpectedOwner = driven };
            var context = SplatCollisionManager.Default.Context;
            context.Register(probe);
            try
            {
                Assert.That(navigation.TryNavigate(new Ray(Vector3.zero, Vector3.forward)), Is.True);
                Assert.That(probe.Rays, Is.EqualTo(2));
                int cancelled = 0;
                navigation.Completed += _ => cancelled++;
                controller.DrivenOverride = anchor.transform;
                navigation.SendMessage("Update");
                navigation.SendMessage("Update");
                Assert.That(controller.Steering.Ticks, Is.Zero);
                Assert.That(cancelled, Is.EqualTo(1));
                probe.ExpectedOwner = anchor;
                Assert.That(navigation.TryNavigate(new Ray(Vector3.zero, Vector3.forward)), Is.True);
                Assert.That(probe.Rays, Is.EqualTo(4));

                var replacement = anchor.AddComponent<NavigationProbeController>();
                replacement.DrivenOverride = driven.transform;
                navigation.SetController(replacement);
                probe.ExpectedOwner = driven;
                Assert.That(navigation.TryNavigate(new Ray(Vector3.zero, Vector3.forward)), Is.True);
                Assert.That(probe.Rays, Is.EqualTo(6));
            }
            finally { context.Unregister(probe); }
        }

        [Test]
        public void DisablingNavigatorCancelsAndReenableCreatesFreshStrategy()
        {
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up));
            var old = controller.Steering;
            navigation.enabled = false;
            Assert.That(old.IsActive, Is.False);
            navigation.enabled = true;
            Assert.That(controller.Steering, Is.Not.SameAs(old));
            Assert.That(navigation.TryNavigateTo(Vector3.forward, Vector3.up));
            Assert.That(navigation.LastResult, Is.EqualTo(SvoNavigationResult.None));
        }
    }
}
