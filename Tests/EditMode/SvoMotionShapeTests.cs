using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.TestTools;
using UnityEngine;
using UnityEngine.UIElements;

namespace SplatCollision.Tests
{
    public sealed class SvoMotionShapeTests
    {
        [Test]
        public void WalkPreviewUsesEyeOffsetMappedUpAndWorldDimensionsWithoutInitialization()
        {
            var frameObject = new GameObject("rotated preview frame");
            var actor = new GameObject("preview eye");
            try
            {
                frameObject.transform.SetPositionAndRotation(new Vector3(4, 5, 6), Quaternion.Euler(0, 0, 90));
                frameObject.transform.localScale = Vector3.one * 3;
                var frame = frameObject.AddComponent<SvoMotionFrame>();
                frame.Configure(frameObject.transform);
                actor.transform.position = new Vector3(8, 9, 10);
                actor.transform.localScale = new Vector3(2, 3, 4);
                var walk = actor.AddComponent<SvoCharacterController>();
                walk.Configure(frame);
                walk.Shape.Configure(2, .3f);

                Assert.That(walk.TryCaptureMotionShape(out var geometry, out bool engaged));
                Assert.That(engaged, Is.False);
                Assert.That(walk.IsInitialized, Is.False, "Preview must not query/initialize the motor.");
                Assert.That(walk.TryCaptureMotionFrame(out var mapping, out _));
                var expected = actor.transform.position + mapping.WorldUp * (1 - 1.3f);
                Assert.That(Vector3.Distance(SvoMappingSnapshot.F(geometry.Center), expected), Is.LessThan(1e-5));
                Assert.That(Vector3.Dot(SvoMappingSnapshot.F(geometry.Axis), mapping.WorldUp), Is.GreaterThan(.99999));
                Assert.That(geometry.Radius, Is.EqualTo(.3f).Within(1e-6));
                Assert.That(geometry.HalfSegment, Is.EqualTo(.7f).Within(1e-6));
            }
            finally
            {
                Object.DestroyImmediate(actor);
                Object.DestroyImmediate(frameObject);
            }
        }

        [TestCase(-.1f, 1)]
        [TestCase(0, 1)]
        [TestCase(.5f, .9f)]
        [TestCase(float.NaN, 1)]
        [TestCase(.2f, float.PositiveInfinity)]
        public void InvalidSerializedCapsuleIsRejectedWithoutChangingInput(float radius, float height)
        {
            var actor = new GameObject("invalid capsule");
            try
            {
                var capsule = actor.AddComponent<SvoCapsuleShape>();
                var data = new SerializedObject(capsule);
                data.FindProperty("radius").floatValue = radius;
                data.FindProperty("height").floatValue = height;
                data.ApplyModifiedPropertiesWithoutUndo();
                var shape = capsule.Capture(default, new SvoVector3(0, 1, 0));
                using var context = new CollisionContext();
                using var scope = context.BeginQuery();
                Assert.That(scope.QueryOverlap(shape, out _), Is.EqualTo(CollisionQueryStatus.InvalidInput));
                var editor = UnityEditor.Editor.CreateEditor(capsule);
                try
                {
                    var error = editor.CreateInspectorGUI().Q<HelpBox>("capsuleDimensionsError");
                    Assert.That(error.ClassListContains("svo-hidden"), Is.False, "Invalid dimensions must be reported on initial Inspector creation.");
                }
                finally { Object.DestroyImmediate(editor); }
                Assert.That(capsule.Radius, Is.EqualTo(radius));
                Assert.That(capsule.Height, Is.EqualTo(height));
            }
            finally { Object.DestroyImmediate(actor); }
        }

        [UnityTest]
        public IEnumerator CapsuleInspectorShowsErrorsTracksUndoAndNeverClamps()
        {
            var actor = new GameObject("capsule inspector test");
            UnityEditor.Editor editor = null;
            SvoInspectorTestWindow window = null;
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            try
            {
                var capsule = actor.AddComponent<SvoCapsuleShape>();
                capsule.Configure(1, .5f);
                editor = UnityEditor.Editor.CreateEditor(capsule);
                var panel = editor.CreateInspectorGUI();
                Assert.That(panel, Is.Not.Null);
                var error = panel.Q<HelpBox>("capsuleDimensionsError");
                Assert.That(error.ClassListContains("svo-hidden"), Is.True, "Height equal to the diameter is valid.");
                window = ScriptableObject.CreateInstance<SvoInspectorTestWindow>();
                window.titleContent = new GUIContent("Temporary capsule Inspector test");
                window.rootVisualElement.Add(panel);
                window.ShowUtility();
                panel.Bind(editor.serializedObject);
                yield return null;
                Undo.IncrementCurrentGroup();
                var data = editor.serializedObject;
                data.FindProperty("radius").floatValue = -.25f;
                data.ApplyModifiedProperties();
                Undo.FlushUndoRecordObjects();
                // UI Toolkit throttles binding updates by elapsed time. Batch mode can finish 20 ticks before one refresh.
                double deadline = EditorApplication.timeSinceStartup + 2;
                while (EditorApplication.timeSinceStartup < deadline && error.ClassListContains("svo-hidden"))
                    yield return null;
                Assert.That(error.ClassListContains("svo-hidden"), Is.False);
                yield return null;
                Assert.That(error.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                Assert.That(capsule.Radius, Is.EqualTo(-.25f), "The Inspector must not clamp invalid input.");
                Assert.That(capsule.Height, Is.EqualTo(1));
                Undo.PerformUndo();
                deadline = EditorApplication.timeSinceStartup + 2;
                while (EditorApplication.timeSinceStartup < deadline && !error.ClassListContains("svo-hidden"))
                    yield return null;
                Assert.That(capsule.Radius, Is.EqualTo(.5f));
                Assert.That(error.ClassListContains("svo-hidden"), Is.True);
                yield return null;
                Assert.That(error.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Undo.PerformRedo();
                deadline = EditorApplication.timeSinceStartup + 2;
                while (EditorApplication.timeSinceStartup < deadline && error.ClassListContains("svo-hidden"))
                    yield return null;
                Assert.That(capsule.Radius, Is.EqualTo(-.25f));
                Assert.That(error.ClassListContains("svo-hidden"), Is.False);
                data.Update();
                data.FindProperty("radius").floatValue = .5f;
                data.ApplyModifiedProperties();
                deadline = EditorApplication.timeSinceStartup + 2;
                while (EditorApplication.timeSinceStartup < deadline && !error.ClassListContains("svo-hidden"))
                    yield return null;
                Assert.That(error.ClassListContains("svo-hidden"), Is.True);
            }
            finally
            {
                Undo.CollapseUndoOperations(group);
                Undo.ClearUndo(actor);
                if (window != null) window.Close();
                if (editor != null) Object.DestroyImmediate(editor);
                Object.DestroyImmediate(actor);
            }
        }

        [Test]
        public void BodyPreviewUsesBodyCenterAndConfiguredCapsuleWithoutASphere()
        {
            var actor = new GameObject("body preview");
            try
            {
                actor.transform.SetPositionAndRotation(new Vector3(3, 4, 5), Quaternion.Euler(30, 0, 45));
                var body = actor.AddComponent<SplatBody>();
                var capsule = actor.AddComponent<SvoCapsuleShape>();
                capsule.Configure(2, .25f);
                body.Configure(capsule);
                Assert.That(body.TryCaptureMotionShape(out var shape, out bool engaged));
                Assert.That(engaged, Is.False);
                Assert.That(SvoMappingSnapshot.F(shape.Center), Is.EqualTo(actor.transform.position));
                Assert.That(Vector3.Dot(SvoMappingSnapshot.F(shape.Axis), actor.transform.up), Is.GreaterThan(.99999));
                Assert.That(shape.HalfSegment, Is.EqualTo(.75));
                Assert.That(body.MotionShape, Is.SameAs(capsule));
                Assert.That(actor.GetComponent<SvoSphereShape>(), Is.Null);
            }
            finally { Object.DestroyImmediate(actor); }
        }
    }
}
