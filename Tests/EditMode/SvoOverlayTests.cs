using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using SplatCollision.Editor;

namespace SplatCollision.Tests
{
    public sealed class SvoOverlayTests
    {
        static IDictionary Cache(string name) => (IDictionary)typeof(SvoDebugOverlay).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

        static void Prune() => typeof(SvoDebugOverlay).GetMethod("Prune", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);

        static void Show(SvoCollider source, bool value)
        {
            var state = new SerializedObject(source);
            state.FindProperty("showCollision").boolValue = value;
            state.FindProperty("showWhenUnselected").boolValue = true;
            state.ApplyModifiedPropertiesWithoutUndo();
        }

        static int ImagesFor(int viewId)
        {
            int count = 0;
            foreach (ValueTuple<int, int> key in Cache("images").Keys)
                if (key.Item2 == viewId) count++;
            return count;
        }

        [UnityTest]
        public IEnumerator SharedDataResourcesArePrunedOnHideAndViewClose()
        {
            if (!SystemInfo.supportsComputeShaders || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("A graphics device with compute shaders is required.");
            Assert.That(Resources.Load<ComputeShader>("SplatCollision/SvoOverlay"), Is.Not.Null);
            SceneView view = null;
            SvoCollider first = null, second = null;
            try
            {
                var data = SvoContractTests.Floor();
                first = new GameObject("overlay sharing first").AddComponent<SvoCollider>(); Assert.That(first.Load(data), Is.True, first.LastError); Show(first, true);
                second = new GameObject("overlay sharing second").AddComponent<SvoCollider>(); Assert.That(second.Load(data), Is.True, second.LastError); Show(second, true);
                view = ScriptableObject.CreateInstance<SceneView>();
                view.titleContent = new GUIContent("Temporary SVO overlay test");
                view.position = new Rect(100, 100, 320, 240);
                view.ShowUtility();
                view.LookAt(new Vector3(2, 1, -2), Quaternion.Euler(30, 0, 0), 5);
                int id = view.GetInstanceID();
                for (int i = 0; i < 20 && ImagesFor(id) < 2; i++) { view.Repaint(); yield return null; }
                Assert.That(ImagesFor(id), Is.EqualTo(2), "Two source-specific images share one data-keyed word buffer.");
                Assert.That(Cache("buffers").Contains(data), Is.True);
                int buffers = SvoDebugOverlay.BufferCount;
                Show(first, false); Prune();
                Assert.That(ImagesFor(id), Is.EqualTo(1));
                Assert.That(Cache("buffers").Contains(data), Is.True, "The other source still owns a preview image.");
                Assert.That(SvoDebugOverlay.BufferCount, Is.EqualTo(buffers));
                view.Close(); view = null; Prune();
                Assert.That(ImagesFor(id), Is.Zero, "Closing a view must release its render targets.");
                Show(second, false); Prune();
                Assert.That(Cache("buffers").Contains(data), Is.False, "No remaining source/view may retain the shared buffer.");
            }
            finally
            {
                if (view != null) view.Close();
                if (first != null) UnityEngine.Object.DestroyImmediate(first.gameObject);
                if (second != null) UnityEngine.Object.DestroyImmediate(second.gameObject);
                Prune();
            }
        }
    }
}
