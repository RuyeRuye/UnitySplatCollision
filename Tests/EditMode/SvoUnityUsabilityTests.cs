using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoUnityUsabilityTests
    {
        sealed class Source : CollisionProviderSnapshot, ICollisionProvider
        {
            internal CollisionQueryStatus State = CollisionQueryStatus.Complete;
            internal int Captures, NormalCalls;

            public CollisionProviderSnapshot Capture() { Captures++; return this; }

            public override CollisionQueryStatus Status => State;

            public override CollisionBounds Bounds => default;

            public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
            {
                found = true;
                hit = new CollisionHit { Point = ray.Origin + ray.Direction, Distance = 1, Feature = this };
                return State;
            }

            public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
            {
                NormalCalls++;
                normal = new SvoVector3(0, 1, 0);
                return State;
            }

            public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap) { overlap = false; return State; }

            public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction) { correction = default; return State; }

            public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual) { residual = new CollisionResidual(CollisionResidualState.Clear, 0, .0001); return State; }
        }

        [Test]
        public void ConversionCopiesComponentsWithoutAxisFlipsAndRayUsesWorldDistance()
        {
            var value = new Vector3(1.25f, -2, 3);
            Assert.That(value.ToSvoVector3().ToVector3(), Is.EqualTo(value));
            var request = new Ray(value, Vector3.forward * 7).ToCollisionRayRequest(12, true, true);
            Assert.That(request.Origin.Z, Is.EqualTo(3));
            Assert.That(request.Direction.Z, Is.EqualTo(1));
            Assert.That(request.MaxDistance, Is.EqualTo(12));
            Assert.That(request.ExitSolid && request.NeedNormal);
            Assert.That(request.ToRay().direction, Is.EqualTo(Vector3.forward));
            Assert.That(new Bounds(value, Vector3.one * 2).ToCollisionBounds().Min.Z, Is.EqualTo(2));
        }

        [Test]
        public void OneShotOwnsScopeNormalAndDefaultFilterWithoutHidingExplicitZeroFilter()
        {
            using var context = new CollisionContext();
            var source = new Source();
            context.Register(source);
            var ray = new Ray(Vector3.zero, Vector3.forward);
            Assert.That(context.Raycast(ray, out var hit, out bool found), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found && hit.HasNormal);
            Assert.That(hit.Normal.ToVector3(), Is.EqualTo(Vector3.up));
            Assert.That(source.NormalCalls, Is.EqualTo(1));
            using var scope = context.BeginQuery();
            Assert.That(scope.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Stale));
            Assert.That(context.Raycast(ray, out _, out found, filter: default(CollisionFilter)), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found, Is.False);
            Assert.That(source.Captures, Is.EqualTo(3));
        }

        [TestCase(CollisionQueryStatus.Unavailable)]
        [TestCase(CollisionQueryStatus.Unsupported)]
        [TestCase(CollisionQueryStatus.BudgetExceeded)]
        public void ConvenienceRayPreservesFailureStatuses(CollisionQueryStatus status)
        {
            using var context = new CollisionContext();
            context.Register(new Source { State = status });
            Assert.That(context.Raycast(new Ray(Vector3.zero, Vector3.forward), out _, out _), Is.EqualTo(status));
        }

        [Test]
        public void ScopeCopiesShareDisposalAndOldHitsCannotUseRecycledLease()
        {
            using var context = new CollisionContext();
            context.Register(new Source());
            var scope = context.BeginQuery();
            var copy = scope;
            Assert.That(scope.Raycast(new Ray(Vector3.zero, Vector3.forward), out var hit, out _), Is.EqualTo(CollisionQueryStatus.Complete));
            scope.Dispose();
            Assert.That(copy.IsValid, Is.False);
            copy.Dispose();
            using var next = context.BeginQuery();
            Assert.That(copy.IsValid, Is.False);
            Assert.That(next.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Stale));
            Assert.That(next.QuerySphere(Vector3.zero, .2, out _), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(next.ResolveCapsule(Vector3.zero, Vector3.up, .2, .3).Converged);
        }

        [Test]
        public void BodyDoesNotCreateSphereAndOnlyAutobindsUnambiguousShapes()
        {
            var actor = new GameObject("explicit Body shape");
            try
            {
                var body = actor.AddComponent<SplatBody>();
                Assert.That(body.Shape, Is.Null);
                Assert.That(actor.GetComponent<SvoSphereShape>(), Is.Null);
                Assert.That(body.Tick(.02f), Is.False);
                Assert.That(body.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.InvalidInput));
                var capsule = actor.AddComponent<SvoCapsuleShape>();
                typeof(SplatBody).GetMethod("Reset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(body, null);
                Assert.That(body.Shape, Is.SameAs(capsule));
                actor.AddComponent<SvoSphereShape>();
                body.Configure(null);
                typeof(SplatBody).GetMethod("Reset", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(body, null);
                Assert.That(body.Shape, Is.Null, "Multiple shapes require an explicit binding.");
                body.Configure(capsule);
                Assert.That(body.Shape, Is.SameAs(capsule));
            }
            finally { Object.DestroyImmediate(actor); }
        }

        [Test]
        public void SerializedLegacyHistoryCannotPoisonAnEmptyFrameOrRoot()
        {
            var actor = new GameObject("reloaded empty frame binding");
            var frameObject = new GameObject("reloaded empty root binding");
            try
            {
                var frame = frameObject.AddComponent<SvoMotionFrame>();
                // Simulate old serialized assets with historical flags left true and no reference.
                EditorJsonUtility.FromJsonOverwrite("{\"hadRoot\":true,\"root\":{\"instanceID\":0}}", frame);
                Assert.That(frame.TryCapture(out var mapping, out var error), Is.True, error);
                Assert.That(mapping.ToWorldPoint(default), Is.EqualTo(Vector3.zero));
                var controller = actor.AddComponent<SvoFlyController>();
                EditorJsonUtility.FromJsonOverwrite("{\"hadFrame\":true,\"motionFrame\":{\"instanceID\":0}}", controller);
                Assert.That(controller.TryCaptureMotionFrame(out mapping, out error), Is.True, error);
                Assert.That(controller.MotionFrame == null, Is.True);
                Assert.That(mapping.ToWorldPoint(default), Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(frameObject);
            }
        }

        [Test]
        public void DestroyedReferencesInEditModeAreTreatedAsEmptyNotRuntimeFailures()
        {
            var actor = new GameObject("editor reference owner");
            var frameObject = new GameObject("editor reference frame");
            var anchor = new GameObject("editor reference anchor");
            try
            {
                var frame = frameObject.AddComponent<SvoMotionFrame>();
                frame.Configure(anchor.transform);
                var controller = actor.AddComponent<SvoFlyController>();
                controller.Configure(frame);
                Object.DestroyImmediate(anchor);
                Assert.That(frame.TryCapture(out _, out var error), Is.True, error);
                Object.DestroyImmediate(frame);
                Assert.That(controller.TryCaptureMotionFrame(out var mapping, out error), Is.True, error);
                Assert.That(mapping.ToWorldPoint(default), Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(frameObject);
                if (anchor != null)
                    Object.DestroyImmediate(anchor);
            }
        }

        [System.Serializable]
        sealed class LegacyMotionBinding
        {
            public Transform eyeTransform;
        }

        [Test]
        public void DrivenBindingDoesNotDiscoverCameraAndMigratesLegacyReference()
        {
            var host = new GameObject("controller host");
            var camera = new GameObject("child camera");
            var rig = new GameObject("external rig");
            try
            {
                camera.transform.SetParent(host.transform);
                camera.AddComponent<Camera>();
                rig.transform.position = new Vector3(2, 3, 4);
                var controller = host.AddComponent<SvoFlyController>();
                Assert.That(controller.DrivenTransform, Is.SameAs(host.transform));
                controller.Configure();
                Assert.That(controller.DrivenTransform, Is.SameAs(host.transform));

                EditorUtility.CopySerializedManagedFieldsOnly(new LegacyMotionBinding { eyeTransform = rig.transform }, controller);
                Assert.That(controller.DrivenTransform, Is.SameAs(rig.transform));
                Assert.That(controller.TryCaptureMotionShape(out var shape, out bool engaged));
                Assert.That(shape.Center.ToVector3(), Is.EqualTo(rig.transform.position));
                Assert.That(engaged, Is.False);

                var serialized = new SerializedObject(controller);
                serialized.FindProperty("drivenTransform").objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(controller.DrivenTransform, Is.SameAs(host.transform));
            }
            finally
            {
                Object.DestroyImmediate(host);
                Object.DestroyImmediate(rig);
            }
        }

        [Test]
        public void InspectorClearingFrameAndRootRestoresWorldWithoutParentRefill()
        {
            var parent = new GameObject("parent frame");
            var actor = new GameObject("eye");
            var anchor = new GameObject("frame anchor");
            try
            {
                actor.transform.SetParent(parent.transform);
                var frame = parent.AddComponent<SvoMotionFrame>();
                anchor.transform.position = Vector3.one * 4;
                frame.Configure(anchor.transform);
                var walk = actor.AddComponent<SvoCharacterController>();
                walk.Configure(frame);
                Assert.That(walk.TryCaptureMotionFrame(out _, out _));
                var serialized = new SerializedObject(walk);
                serialized.FindProperty("motionFrame").objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(walk.TryCaptureMotionFrame(out var mapping, out _));
                Assert.That(walk.MotionFrame, Is.Null);
                Assert.That(mapping.ToWorldPoint(default), Is.EqualTo(Vector3.zero));
                serialized = new SerializedObject(frame);
                serialized.FindProperty("root").objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(frame.TryCapture(out mapping, out _));
                Assert.That(mapping.ToWorldPoint(default), Is.EqualTo(Vector3.zero));
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(parent);
                Object.DestroyImmediate(anchor);
            }
        }
    }
}
