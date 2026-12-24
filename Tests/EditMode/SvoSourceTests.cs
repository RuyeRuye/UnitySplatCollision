using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using SplatCollision.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace SplatCollision.Tests
{
    public sealed class SvoSourceTests
    {
        const string Metadata = "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}";
        SvoCollider source;
        SvoCollisionAsset asset;

        [SetUp]
        public void Create()
        {
            source = new GameObject("SVO source tests").AddComponent<SvoCollider>();
            asset = ScriptableObject.CreateInstance<SvoCollisionAsset>();
            asset.Initialize(Metadata, new byte[12]);
        }

        [TearDown]
        public void Dispose()
        {
            Object.DestroyImmediate(source.gameObject);
            Object.DestroyImmediate(asset);
        }

        [TestCase("../outside.voxel.json")]
        [TestCase("a/../../outside.voxel.json")]
        [TestCase("C:\\scene.voxel.json")]
        [TestCase("https://example.org/scene.voxel.json")]
        [TestCase("/scene.voxel.json")]
        [TestCase("scene.json")]
        public void InvalidBindingDoesNotReplaceData(string path)
        {
            source.Configure(asset, null);
            Assert.Throws<ArgumentException>(() => source.ConfigureSource(SvoSourceKind.StreamingAssets, path));
            Assert.That(source.Asset, Is.SameAs(asset));
            Assert.That(source.IsReady);
        }

        [Test]
        public void UriAndFileRootsUseDifferentEscaping()
        {
            const string name = "room #1/scene.VOXEL.JSON";
            const string root = "jar:file:///example.apk!/assets";
            string uri = SvoSourceResolver.StreamingPath(root, name);
            Assert.That(uri, Is.EqualTo(root + "/room%20%231/scene.VOXEL.JSON"));
            string file = SvoSourceResolver.StreamingPath(Path.GetTempPath(), name);
            Assert.That(SvoCollisionLoader.InferBinaryLocation(file), Does.EndWith("scene.VOXEL.bin"));
            const string url = "https://user:password@example.org/scene.voxel.json?key=password#value";
            Assert.That(SvoSourceResolver.Display(url), Is.EqualTo("https://example.org/scene.voxel.json"));
            Assert.That(SvoCollisionLoader.InferBinaryLocation(url), Does.EndWith(".bin?key=password#value"));
        }

        [Test]
        public void InspectorSwitchAndUndoRestoreAssetAtomically()
        {
            source.Configure(asset, null);
            using var binding = new SerializedObject(source);
            Undo.IncrementCurrentGroup();
            SvoColliderEditor.SelectSource(binding, SvoSourceKind.Url);
            Assert.That(source.Asset, Is.Null);
            Assert.That(source.HasData, Is.False);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            source.ApplyInspectorChanges();
            Assert.That(source.SourceKind, Is.EqualTo(SvoSourceKind.Asset));
            Assert.That(source.Asset, Is.SameAs(asset));
            Assert.That(source.IsReady);
            Undo.PerformRedo();
            source.ApplyInspectorChanges();
            Assert.That(source.Asset, Is.Null);
            Assert.That(source.SourceKind, Is.EqualTo(SvoSourceKind.Url));
        }

        [Test]
        public void PrefabInstanceSwitchClearsOnlyItsOverride()
        {
            string folder = "Assets/SvoSource_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            GameObject instance = null;
            try
            {
                var stored = Object.Instantiate(asset);
                AssetDatabase.CreateAsset(stored, folder + "/Source.asset");
                source.ConfigureSource(stored);
                var prefab = PrefabUtility.SaveAsPrefabAsset(source.gameObject, folder + "/Source.prefab");
                instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                var copy = instance.GetComponent<SvoCollider>();
                Assert.That(copy.Asset, Is.SameAs(stored));
                using var binding = new SerializedObject(copy);
                SvoColliderEditor.SelectSource(binding, SvoSourceKind.StreamingAssets);
                // Unity normally records prefab modifications at the end of the Inspector event.
                Undo.FlushUndoRecordObjects();
                binding.Update();
                Assert.That(copy.Asset, Is.Null);
                Assert.That(binding.FindProperty("asset").prefabOverride);
                Assert.That(binding.FindProperty("sourceKind").prefabOverride);
                Assert.That(prefab.GetComponent<SvoCollider>().Asset, Is.SameAs(stored));
                PrefabUtility.RevertPrefabInstance(instance, InteractionMode.AutomatedAction);
                Assert.That(instance.GetComponent<SvoCollider>().Asset, Is.SameAs(stored));
                Assert.That(instance.GetComponent<SvoCollider>().SourceKind, Is.EqualTo(SvoSourceKind.Asset));
            }
            finally
            {
                if (instance != null)
                    Object.DestroyImmediate(instance);
                source.ConfigureSource(null);
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void PathsSurviveSwitchingAndExplicitAssetsDoNotReplaceTheBinding()
        {
            const string file = "scene/room.voxel.json";
            const string url = "https://example.org/room.voxel.json";
            source.ConfigureSource(SvoSourceKind.StreamingAssets, file);
            source.ConfigureSource(SvoSourceKind.Url, url);
            Assert.That(source.Load(asset));
            Assert.That(source.Asset, Is.Null);
            Assert.That(source.Location, Is.EqualTo(url));
            Assert.That(source.ActiveSource.Configured, Is.False);
            using var binding = new SerializedObject(source);
            SvoColliderEditor.SelectSource(binding, SvoSourceKind.StreamingAssets);
            Assert.That(source.Location, Is.EqualTo(file));
            Assert.That(source.HasData, Is.False);
            SvoColliderEditor.SelectSource(binding, SvoSourceKind.Url);
            Assert.That(source.Location, Is.EqualTo(url));
            Assert.That(source.IsLoading, Is.False);
        }

        [Test]
        public void InspectorConstructsWithNoAutomaticRemoteLoad()
        {
            source.ConfigureSource(SvoSourceKind.Url, "https://example.org/scene.voxel.json");
            source.enabled = false;
            source.enabled = true;
            var editor = UnityEditor.Editor.CreateEditor(source);
            try
            {
                var panel = editor.CreateInspectorGUI();
                Assert.That(panel.Q<DropdownField>().value, Is.EqualTo("URL"));
                Assert.That(source.LoadState, Is.EqualTo(SvoLoadState.Unloaded));
            }
            finally { Object.DestroyImmediate(editor); }
        }

        [Test]
        public void ExplicitReplacementsDoNotRebindAndFailuresSurviveMappingRecovery()
        {
            source.ConfigureSource(asset);
            Assert.That(source.LoadAsync().IsCompletedSuccessfully);
            Assert.That(source.CurrentData, Is.SameAs(asset.GetData()));
            var data = SvoContractTests.Floor();
            Assert.That(source.Load(data));
            int version = source.DataVersion;
            int notifications = 0;
            source.Changed += () => notifications++;
            Assert.That(source.Load((SvoCollisionData)null), Is.False);
            Assert.That(notifications, Is.EqualTo(1));
            string error = source.LastLoadError;
            Assert.That(error, Is.Not.Empty);
            source.Mapping.unitsPerSourceUnit = 0;
            Assert.That(source.IsReady, Is.False);
            Assert.That(source.MappingError, Is.Not.Null);
            source.Mapping.unitsPerSourceUnit = 1;
            Assert.That(source.IsReady);
            Assert.That(source.LastError, Is.EqualTo(error));
            Assert.That(source.DataVersion, Is.EqualTo(version));
            Assert.That(source.CurrentData, Is.SameAs(data));
            Assert.That(source.LoadAsync().IsCompletedSuccessfully);
            Assert.That(source.CurrentData, Is.SameAs(asset.GetData()));
            Assert.That(source.LastLoadDuration.HasValue);
        }

        [UnityTest]
        public IEnumerator ManualLocalPreviewCanBeUnloaded()
        {
            string folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string file = Path.Combine(folder, "room #1.voxel.json");
                File.WriteAllText(file, Metadata);
                File.WriteAllBytes(Path.ChangeExtension(file, ".bin"), new byte[12]);
                source.ConfigureSource(SvoSourceKind.LocalPath, file);
                var task = source.LoadAsync();
                while (!task.IsCompleted) yield return null;
                Assert.That(task.IsCompletedSuccessfully, Is.True, task.Exception?.ToString());
                Assert.That(source.IsReady);
                source.Unload();
                Assert.That(source.CurrentData, Is.Null);
                Assert.That(source.LastLoadDuration, Is.Null);
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
