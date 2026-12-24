using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplatCollision.Tests
{
    public sealed class CompositionLifecycleTests
    {
        GameObject environment, actor, other;
        SvoCollider source;

        static SvoCollisionData Floor()
        {
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            return SvoCollisionData.FromBytes(metadata, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
        }

        [SetUp]
        public void Create()
        {
            environment = new GameObject("composition environment"); source = environment.AddComponent<SvoCollider>(); Assert.That(source.Load(Floor()), Is.True, source.LastError);
            actor = new GameObject("independent motion actor"); actor.transform.position = new Vector3(1.5f, 3, -1.5f);
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(actor); Object.DestroyImmediate(environment);
            if (other != null) Object.DestroyImmediate(other);
        }

        [Test]
        public void UnavailableLayerAndOwnerAreFilteredBeforeCheckingReadiness()
        {
            environment.layer = 8;
            other = new GameObject("unloaded remote source") { layer = 9 };
            var remote = other.AddComponent<SvoCollider>();
            var context = SplatCollisionManager.Default.Context;
            var ray = new Ray(actor.transform.position, Vector3.down);
            Assert.That(context.Raycast(ray, out _, out _, filter: new CollisionFilter(1 << 9)), Is.EqualTo(CollisionQueryStatus.Unavailable));
            Assert.That(context.Raycast(ray, out _, out _, filter: new CollisionFilter(1 << 8)), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(context.Raycast(ray, out _, out _, filter: new CollisionFilter(ignoreOwner: remote)), Is.EqualTo(CollisionQueryStatus.Complete));
            other.layer = 8;
            Assert.That(context.Raycast(ray, out _, out _, filter: new CollisionFilter(1 << 8)), Is.EqualTo(CollisionQueryStatus.Unavailable));
            remote.enabled = false;
            Assert.That(context.Raycast(ray, out _, out _), Is.EqualTo(CollisionQueryStatus.Complete));
        }

        [Test]
        public void UnloadDropsProviderCacheWithoutRequiringAnotherQuery()
        {
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var provider = (SvoUnitySourceProvider)typeof(SvoCollider).GetField("provider", flags).GetValue(source);
            var snapshot = provider.Capture();
            Assert.That(provider.Capture(), Is.SameAs(snapshot));
            other = new GameObject("shared source");
            var shared = other.AddComponent<SvoCollider>();
            Assert.That(shared.Load(source.CurrentData));
            source.Unload();
            Assert.That(typeof(SvoUnitySourceProvider).GetField("previousData", flags).GetValue(provider), Is.Null);
            Assert.That(typeof(SvoUnitySourceProvider).GetField("snapshot", flags).GetValue(provider), Is.Null);
            Assert.That(shared.IsReady);
        }

        [Test]
        public void ReentrantCancelAndReplacementCannotPublishStaleResults()
        {
            var original = source.CurrentData;
            var next = Floor();
            int version = source.DataVersion;
            void Cancel() { if (source.IsLoading) source.CancelLoad(); }
            source.Changed += Cancel;
            var cancelled = source.LoadAsync("unread.voxel.json");
            source.Changed -= Cancel;
            Assert.That(cancelled.IsCanceled);
            Assert.That(source.CurrentData, Is.SameAs(original));
            Assert.That(source.DataVersion, Is.EqualTo(version));
            void Replace() { if (source.IsLoading) source.Load(next); }
            source.Changed += Replace;
            var superseded = source.LoadAsync("unread.voxel.json");
            source.Changed -= Replace;
            Assert.That(superseded.IsCanceled);
            Assert.That(source.CurrentData, Is.SameAs(next));
            Assert.That(source.DataVersion, Is.EqualTo(version + 1));
            Assert.That(source.IsReady);
        }

        [Test]
        public void DistantReplacementDoesNotReplaceMotorOrClearInputAndProvidersRegisterAutomatically()
        {
            var fly = actor.AddComponent<SvoFlyController>(); fly.UpdateAutomatically = false; fly.AdjustSpawn = false;
            Assert.That(fly.Tick(0), Is.True, fly.LastError);
            var motor = fly.Motor; var count = SplatCollisionManager.Default.Context.ProviderCount;
            other = new GameObject("distant source"); other.transform.position = new Vector3(100, 0, 0);
            var distant = other.AddComponent<SvoCollider>(); distant.ConfigureRoot(other.transform); Assert.That(distant.Load(Floor()), Is.True, distant.LastError);
            Assert.That(SplatCollisionManager.Default.Context.ProviderCount, Is.EqualTo(count + 1));
            fly.SetInputSpeedMultiplier(2); Assert.That(distant.Load(Floor()), Is.True, distant.LastError);
            Assert.That(fly.Tick(0), Is.True, fly.LastError); Assert.That(fly.Motor, Is.SameAs(motor));
            Assert.That(fly.NavigationSpeedScale, Is.EqualTo(2)); Assert.That(fly.MotionFrame, Is.Null);
            distant.enabled = false;
            Assert.That(SplatCollisionManager.Default.Context.ProviderCount, Is.EqualTo(count));
        }

        [Test]
        public void SourceMappingCannotSelectTheMotionFrameAndDestroyedExplicitFrameCannotBecomeWorld()
        {
            var fly = actor.AddComponent<SvoFlyController>(); fly.UpdateAutomatically = false; fly.AdjustSpawn = false;
            Assert.That(fly.Tick(0)); var before = actor.transform.position;
            source.Mapping.offset = new Vector3(100, 0, 0);
            Assert.That(fly.Tick(0)); Assert.That(actor.transform.position, Is.EqualTo(before));
            var frame = environment.AddComponent<SvoMotionFrame>(); frame.Configure(null);
            fly.Configure(frame); Assert.That(fly.Tick(0)); Object.DestroyImmediate(frame);
            Assert.That(fly.Tick(.01f), Is.False); Assert.That(actor.transform.position, Is.EqualTo(before));
            Assert.That(fly.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.InvalidInput));
        }

        [Test]
        public void RayHitExposesItsSvoSourceWithoutSelectingTheMotionFrame()
        {
            environment.layer = 31;
            var context = SplatCollisionManager.Default.Context;
            using var scope = context.BeginQuery(new CollisionFilter(1 << 31));
            var ray = new CollisionRayRequest(new SvoVector3(1.5, 3, -1.5), new SvoVector3(0, -1, 0), 10);

            Assert.That(scope.Raycast(ray, out var hit, out bool found), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found, Is.True);
            Assert.That(hit.Feature, Is.SameAs(source));
            Assert.That(source.TryGetInstance(out var instance), Is.True);
            Assert.That(instance.Mapping.WorldUp, Is.EqualTo(Vector3.up));

            actor.transform.rotation = Quaternion.Euler(0, 0, 90);
            var frame = actor.AddComponent<SvoMotionFrame>();
            frame.Configure(actor.transform);
            var fly = actor.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            fly.Configure(frame);

            Assert.That(fly.TryCaptureMotionFrame(out var mapping, out _), Is.True);
            Assert.That(Vector3.Dot(mapping.WorldUp, instance.Mapping.WorldUp), Is.EqualTo(0).Within(1e-5));
            Assert.That(scope.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Complete));
        }

        [Test]
        public void BusinessTargetSurvivesUnrelatedGeometryReplacement()
        {
            var walk = actor.AddComponent<SvoCharacterController>(); walk.UpdateAutomatically = false; Assert.That(walk.Tick(0));
            var click = actor.AddComponent<SvoClickNavigation>(); click.Configure(walk);
            Assert.That(click.TryNavigateTo(new Vector3(3, 1, -3), Vector3.up)); Assert.That(source.Load(Floor()), Is.True, source.LastError);
            click.SendMessage("Update"); Assert.That(click.IsNavigating);
        }

        [Test]
        public void SplatBodyUsesRealFloorAndKinematicMoveHasNoSyntheticFloor()
        {
            actor.AddComponent<SvoSphereShape>();
            var body = actor.AddComponent<SplatBody>();
            for (int i = 0; i < 120; i++) Assert.That(body.Tick(.02f), Is.True, body.LastQueryStatus.ToString());
            Assert.That(actor.transform.position.y, Is.EqualTo(1.2f).Within(2e-4)); Assert.That(body.Motor.Grounded);
            Assert.That(body.TryTeleport(new Vector3(1.5f, 3, -1.5f)));
            body.IsKinematic = true; body.MovePosition(new Vector3(1.5f, 3.5f, -1.5f));
            Assert.That(body.Tick(.02f)); Assert.That(actor.transform.position.y, Is.EqualTo(3.5f).Within(1e-5));
            body.enabled = false;
        }

        sealed class Fault : CollisionProviderSnapshot, ICollisionProvider
        {
            internal bool Fail;
            internal bool BlockAbove, Oscillate;
            internal int Blocked;
            internal int Queries;
            internal object ExpectedOwner;
            internal int OwnerChecks, Captures;

            public override CollisionCapabilities Capabilities => base.Capabilities | CollisionCapabilities.Constraints;

            public override CollisionQueryStatus ValidateShape(in CollisionShape shape, in CollisionFilter filter, CollisionCapabilities required)
            {
                if (ExpectedOwner != null)
                {
                    Assert.That(filter.IgnoreOwner, Is.SameAs(ExpectedOwner));
                    OwnerChecks++;
                }
                return base.ValidateShape(shape, filter, required);
            }

            public override CollisionQueryStatus QueryConstraints(in CollisionShape shape, in CollisionFilter filter, System.Span<CollisionContactConstraint> contacts, out int count)
            {
                count = 0;
                return Query();
            }

            public CollisionProviderSnapshot Capture() { Captures++; return this; }

            public override CollisionQueryStatus Status => CollisionQueryStatus.Complete;

            public override CollisionBounds Bounds => default;

            CollisionQueryStatus Query() { Queries++; return Fail ? CollisionQueryStatus.BudgetExceeded : CollisionQueryStatus.Complete; }

            public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found) { hit = default; found = false; return Query(); }

            public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal) { normal = default; return Query(); }

            public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap) { overlap = false; return Query(); }

            public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
            {
                // Simulate alternating constraints in a gap narrower than the capsule.
                correction = BlockAbove && Oscillate && shape.Center.Y > 1.78
                    ? new SvoVector3(shape.Center.X > 1.5 ? -.01 : .01, 0, 0) : default;
                return Query();
            }

            public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
            {
                bool blocked = BlockAbove && shape.Center.Y > 1.78;
                if (blocked) Blocked++;
                residual = blocked ? new CollisionResidual(CollisionResidualState.Overlapping, .01, 1e-4)
                    : new CollisionResidual(CollisionResidualState.Clear, 0, 1e-4);
                return Query();
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void BlockedJumpRetainsGroundPoseLookMovementAndTeleport(bool oscillate)
        {
            var walk = actor.AddComponent<SvoCharacterController>();
            walk.UpdateAutomatically = false;
            Assert.That(walk.HoverHeight, Is.EqualTo(.2f));
            walk.HoverHeight = .001f;
            var fault = new Fault { BlockAbove = true, Oscillate = oscillate };
            var context = SplatCollisionManager.Default.Context;
            context.Register(fault);
            try
            {
                Assert.That(walk.TryInitialize(), Is.True, walk.LastError);
                var before = walk.FootPosition;
                Assert.That(before.y, Is.EqualTo(1.001f).Within(.0001));
                var rotation = actor.transform.rotation;
                walk.AddLookDelta(new Vector2(35, 80));
                walk.SetJumpHeld(true);
                Assert.That(walk.Tick(1f / 60), Is.True, walk.LastError);
                Assert.That(fault.Blocked, Is.EqualTo(oscillate ? 16 : 1));
                Assert.That(walk.IsInitialized);
                Assert.That(walk.FootPosition, Is.EqualTo(before));
                Assert.That(walk.Motor.Grounded);
                Assert.That(Quaternion.Angle(rotation, actor.transform.rotation), Is.GreaterThan(1));
                walk.SetJumpHeld(false);
                walk.SetMoveInput(Vector2.right);
                Assert.That(walk.Tick(.1f), Is.True, walk.LastError);
                Assert.That(Vector3.Distance(before, walk.FootPosition), Is.GreaterThan(.01f));
                Assert.That(walk.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity)), Is.True, walk.LastError);
                fault.BlockAbove = false;
                walk.SetJumpHeld(true);
                Assert.That(walk.Tick(.05f), Is.True);
                Assert.That(walk.FootPosition.y, Is.GreaterThan(1.1f));
                walk.SetJumpHeld(false);
                for (int i = 0; i < 120; i++) Assert.That(walk.Tick(1f / 60), Is.True);
                Assert.That(walk.FootPosition.y, Is.EqualTo(1.001f).Within(.0001));
                Assert.That(walk.EyePosition.y, Is.EqualTo(2.301f).Within(.0001));
                var motor = walk.Motor;
                walk.HoverHeight = .2f;
                for (int i = 0; i < 60; i++) Assert.That(walk.Tick(1f / 60), Is.True);
                Assert.That(walk.Motor, Is.SameAs(motor));
                Assert.That(walk.FootPosition.y, Is.EqualTo(1.2f).Within(.0001));
            }
            finally { context.Unregister(fault); }
        }

        [Test]
        public void FailedTeleportKeepsPoseAndCleanupNeverQueriesAgain()
        {
            var fault = new Fault(); var context = SplatCollisionManager.Default.Context; context.Register(fault);
            try
            {
                var fly = actor.AddComponent<SvoFlyController>(); fly.UpdateAutomatically = false; fly.AdjustSpawn = false;
                Assert.That(fly.TryInitialize(), Is.True, fly.LastError);
                var before = actor.transform.position; int notifications = 0; fly.Teleported += () => notifications++;
                fault.Fail = true;
                Assert.That(fly.TryTeleport(new Pose(new Vector3(2, 3, -2), Quaternion.identity), false), Is.False);
                Assert.That(fly.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.BudgetExceeded));
                Assert.That(actor.transform.position, Is.EqualTo(before)); Assert.That(notifications, Is.Zero);
                Assert.That(fly.IsInitialized, Is.False);
                int queries = fault.Queries;
                fly.SetPaused(true); fly.enabled = false; fly.Configure(); fly.ClearInput();
                Assert.That(fault.Queries, Is.EqualTo(queries));
                fault.Fail = false; fly.enabled = true; fly.SetPaused(false);
                Assert.That(fly.TryInitialize(), Is.True, fly.LastError);
                Assert.That(actor.transform.position, Is.EqualTo(before));
            }
            finally { context.Unregister(fault); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WalkAndFlyReadWriteAndExcludeTheDrivenObject(bool flying)
        {
            var hostPosition = new Vector3(-8, 3, 0);
            other = new GameObject("driven rig");
            other.transform.position = actor.transform.position;
            actor.transform.position = hostPosition;
            var frame = environment.AddComponent<SvoMotionFrame>();
            frame.Configure(null);
            var view = new GameObject("host child camera");
            view.transform.SetParent(actor.transform, false);
            view.AddComponent<Camera>().enabled = false;
            SvoMotionController controller = flying
                ? (SvoMotionController)actor.AddComponent<SvoFlyController>()
                : actor.AddComponent<SvoCharacterController>();
            Assert.That(controller.DrivenTransform, Is.SameAs(actor.transform));
            controller.UpdateAutomatically = false;
            controller.AdjustSpawn = false;
            controller.Configure(frame, other.transform);
            var probe = new Fault { ExpectedOwner = other };
            var context = SplatCollisionManager.Default.Context;
            context.Register(probe);
            try
            {
                var initial = other.transform.position;
                Assert.That(controller.TryInitialize(), Is.True, controller.LastError);
                Assert.That(other.transform.position, Is.EqualTo(initial));
                other.transform.position = initial + Vector3.up * 2;
                Assert.That(controller.Tick(0), Is.True, controller.LastError);
                Assert.That(other.transform.position, Is.EqualTo(initial));
                var moved = initial + Vector3.up * .5f;
                var rotation = Quaternion.Euler(0, 43, 0);
                Assert.That(controller.TryTeleport(new Pose(moved, rotation), false), Is.True, controller.LastError);
                Assert.That(other.transform.position, Is.EqualTo(moved));
                Assert.That(Quaternion.Angle(other.transform.rotation, rotation), Is.LessThan(.1f));
                Assert.That(actor.transform.position, Is.EqualTo(hostPosition));
                Assert.That(probe.OwnerChecks, Is.GreaterThanOrEqualTo(3));

                var replacement = new GameObject("second driven rig");
                try
                {
                    var nextPose = initial + Vector3.right;
                    replacement.transform.position = nextPose;
                    probe.ExpectedOwner = replacement;
                    // Apply a serialized target change without calling Configure.
                    typeof(SvoMotionController).GetField("drivenTransform", System.Reflection.BindingFlags.Instance |
                        System.Reflection.BindingFlags.NonPublic).SetValue(controller, replacement.transform);
                    Assert.That(controller.HasSpawn, Is.False);
                    Assert.That(controller.IsInitialized, Is.False);
                    Assert.That(controller.TryResetToSpawn(), Is.False);
                    Assert.That(controller.Tick(0), Is.True, controller.LastError);
                    Assert.That(replacement.transform.position, Is.EqualTo(nextPose));
                    Assert.That(other.transform.position, Is.EqualTo(moved));
                }
                finally { Object.DestroyImmediate(replacement); }

                int captures = probe.Captures;
                Assert.That(controller.DrivenTransform, Is.Null);
                Assert.That(controller.HasSpawn, Is.False);
                Assert.That(controller.TryCaptureMotionShape(out _, out _), Is.False);
                Assert.That(controller.Tick(0), Is.False);
                Assert.That(controller.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.InvalidInput));
                var click = actor.AddComponent<SvoClickNavigation>();
                click.Configure((ISvoNavigationController)controller);
                Assert.That(click.TryNavigate(new Ray(Vector3.up * 3, Vector3.down)), Is.False);
                Assert.That(click.TryNavigateTo(Vector3.forward, Vector3.up), Is.False);
                Assert.That(probe.Captures, Is.EqualTo(captures));
                Assert.That(actor.transform.position, Is.EqualTo(hostPosition));

                probe.ExpectedOwner = actor;
                controller.Configure(frame);
                Assert.That(controller.TryInitialize(), Is.True, controller.LastError);
                Assert.That(actor.transform.position, Is.EqualTo(hostPosition));
                Assert.That(controller.HasSpawn);
                controller.Configure(frame, actor.transform);
                Assert.That(controller.IsInitialized && controller.HasSpawn, Is.True);
                controller.Configure(frame);
                Assert.That(controller.IsInitialized && controller.HasSpawn, Is.True);
            }
            finally { context.Unregister(probe); }
        }

        [TestCase("invalid", CollisionQueryStatus.InvalidInput)]
        [TestCase("environment", CollisionQueryStatus.Unavailable)]
        [TestCase("backend", CollisionQueryStatus.BudgetExceeded)]
        public void FailedBodyTeleportClearsQueuedMoveWithoutChangingCommittedPose(string failure, CollisionQueryStatus status)
        {
            var fault = new Fault();
            var context = SplatCollisionManager.Default.Context;
            context.Register(fault);
            try
            {
                actor.AddComponent<SvoSphereShape>();
                var body = actor.AddComponent<SplatBody>();
                body.IsKinematic = true;
                Assert.That(body.Tick(.02f), Is.True);
                var before = actor.transform.position;
                var committed = body.Motor.Position;
                body.MovePosition(before + Vector3.up * .5f);
                body.Velocity = Vector3.right;
                if (failure == "backend")
                    fault.Fail = true;
                if (failure == "environment")
                {
                    source.enabled = false;
                    context.Unregister(fault);
                }
                int queries = fault.Queries;
                var destination = failure == "invalid" ? new Vector3(float.NaN, 0, 0) : before + Vector3.up;
                Assert.That(body.TryTeleport(destination), Is.False);
                Assert.That(body.LastQueryStatus, Is.EqualTo(status));
                Assert.That(actor.transform.position, Is.EqualTo(before));
                Assert.That(body.Motor.Position, Is.EqualTo(committed));
                Assert.That(body.Motor.IsInitialized, Is.False);
                Assert.That(body.Velocity, Is.EqualTo(Vector3.zero));
                if (failure != "backend")
                    Assert.That(fault.Queries, Is.EqualTo(queries));
                else
                    Assert.That(fault.Queries - queries, Is.EqualTo(1), "Failure cleanup must not make another query.");

                fault.Fail = false;
                if (failure == "environment")
                {
                    source.enabled = true;
                    Assert.That(source.Load(Floor()), Is.True, source.LastError);
                    context.Register(fault);
                }
                Assert.That(body.Tick(.02f), Is.True);
                Assert.That(actor.transform.position, Is.EqualTo(before), "The queued move before the failed teleport must be discarded.");
                var next = before + Vector3.up * .25f;
                body.MovePosition(next);
                Assert.That(body.Tick(.02f), Is.True);
                Assert.That(Vector3.Distance(actor.transform.position, next), Is.LessThan(1e-5));
            }
            finally { context.Unregister(fault); }
        }

        [UnityTest]
        public IEnumerator ViewerHeldWalkDoesNotBecomeASecondWallSolver()
        {
            actor.transform.position = new Vector3(8, 3, -1.5f);
            var walk = actor.AddComponent<SvoCharacterController>(); walk.UpdateAutomatically = false; walk.AdjustSpawn = false;
            Assert.That(walk.Tick(0)); Assert.That(walk.Motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Held));
            var y = actor.transform.position.y;
            for (int i = 0; i < 30; i++) { walk.SetMoveInput(Vector2.right); Assert.That(walk.Tick(1f / 60)); }
            Assert.That(actor.transform.position.y, Is.EqualTo(y).Within(1e-4));
            Assert.That(walk.Motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Held));
            yield return null;
        }
    }
}
