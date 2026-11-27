using System;
using System.IO;
using System.Collections;
using UnityEditor.AssetImporters;
using UnityEditor.UIElements;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SplatCollision.Tests
{
    internal sealed class SvoInspectorTestWindow : EditorWindow { }

    public sealed class SvoImporterTests
    {
        const string Json = "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}";

        static string WriteSources(string folder)
        {
            string json = folder + "/scene.voxel.json", bin = folder + "/scene.voxel.bin", source = folder + "/scene.svocollision";
            File.WriteAllText(json, Json);
            File.WriteAllBytes(bin, SvoContractTests.Pack(0, 0x000f000f, 0x000f000f));
            AssetDatabase.ImportAsset(json, ImportAssetOptions.ForceSynchronousImport);
            AssetDatabase.ImportAsset(bin, ImportAssetOptions.ForceSynchronousImport);
            File.WriteAllText(source, "{\"metadataGuid\":\"" + AssetDatabase.AssetPathToGUID(json) + "\",\"binaryGuid\":\"" + AssetDatabase.AssetPathToGUID(bin) + "\",\"metadataHint\":\"unused/not-a-reference\"}");
            AssetDatabase.ImportAsset(source, ImportAssetOptions.ForceSynchronousImport);
            return source;
        }

        [Test]
        public void SourceImportsPackedAssetAndTracksBinaryChanges()
        {
            string folder = "Assets/SvoImportTest_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try
            {
                string source = WriteSources(folder), bin = folder + "/scene.voxel.bin";
                var asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                Assert.That(asset, Is.Not.Null);
                Assert.That(asset.GetData().ByteCount, Is.EqualTo(12));
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0));
                var before = AssetDatabase.GetAssetDependencyHash(source);
                File.WriteAllBytes(bin, new byte[12]);
                AssetDatabase.ImportAsset(bin, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.That(AssetDatabase.GetAssetDependencyHash(source), Is.Not.EqualTo(before));
                asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0), Is.False);
            }
            finally { if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void SourceGuidSurvivesIndependentMovesAndIgnoresOldPathOccupants()
        {
            string folder = "Assets/SvoGuidTest_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try
            {
                string source = WriteSources(folder);
                var asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long fileId);
                AssetDatabase.CreateFolder(folder, "Moved");
                Assert.That(AssetDatabase.MoveAsset(folder + "/scene.voxel.json", folder + "/Moved/renamed.json"), Is.Empty);
                Assert.That(AssetDatabase.MoveAsset(folder + "/scene.voxel.bin", folder + "/Moved/data.bytes"), Is.Empty);
                File.WriteAllText(folder + "/scene.voxel.json", "not the referenced JSON");
                File.WriteAllBytes(folder + "/scene.voxel.bin", new byte[8]);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.ImportAsset(source, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0));
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string afterGuid, out long afterId);
                Assert.That(afterGuid, Is.EqualTo(guid));
                Assert.That(afterId, Is.EqualTo(fileId));
                Assert.That(AssetImporter.GetAtPath(folder + "/Moved/renamed.json"), Is.Not.TypeOf<SplatCollision.Editor.SvoCollisionImporter>());
            }
            finally { if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void MissingGuidDoesNotUseHintsAndRestoredBindingKeepsAssetIdentity()
        {
            string folder = "Assets/SvoMissingGuid_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            bool previousIgnore = UnityEngine.TestTools.LogAssert.ignoreFailingMessages;
            try
            {
                string source = WriteSources(folder);
                var asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long fileId);
                string manifest = File.ReadAllText(source);
                string binGuid = AssetDatabase.AssetPathToGUID(folder + "/scene.voxel.bin");
                string missing = Guid.NewGuid().ToString("N");
                File.WriteAllText(source, manifest.Replace(binGuid, missing));
                // Expected import failure is local to this deliberately broken test manifest.
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
                AssetDatabase.ImportAsset(source, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = previousIgnore;
                Assert.That(AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source), Is.Null,
                    "A valid old-path BIN must not replace a missing GUID binding.");
                File.WriteAllText(source, manifest);
                AssetDatabase.ImportAsset(source, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
                asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0));
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string restoredGuid, out long restoredId);
                Assert.That(restoredGuid, Is.EqualTo(guid));
                Assert.That(restoredId, Is.EqualTo(fileId));
            }
            finally
            {
                UnityEngine.TestTools.LogAssert.ignoreFailingMessages = previousIgnore;
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }

        [UnityTest]
        public IEnumerator FailedApplyKeepsDraftRevertAndOriginalPayload()
        {
            string folder = "Assets/SvoFailedApply_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            SplatCollision.Editor.SvoCollisionImporterEditor editor = null;
            SvoInspectorTestWindow window = null;
            string source = null;
            try
            {
                source = WriteSources(folder);
                string original = File.ReadAllText(source);
                editor = (SplatCollision.Editor.SvoCollisionImporterEditor)UnityEditor.Editor.CreateEditor(AssetImporter.GetAtPath(source));
                var panel = editor.CreateInspectorGUI();
                window = ScriptableObject.CreateInstance<SvoInspectorTestWindow>();
                window.rootVisualElement.Add(panel); window.ShowUtility();
                yield return null;
                var fields = panel.Query<ObjectField>().ToList();
                fields[1].value = null;
                Assert.DoesNotThrow(editor.SaveChanges);
                Assert.That(editor.LastError, Is.Not.Null.And.Not.Empty);
                Assert.That(editor.HasModified(), Is.True);
                Assert.That(File.ReadAllText(source), Is.EqualTo(original));
                Assert.That(AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source).GetData().IsRawVoxelSolid(0, 0, 0), Is.True);
                editor.DiscardChanges();
                Assert.That(editor.HasModified(), Is.False);
                Assert.That(editor.LastError, Is.Null);
                // Invalid asset kinds must not replace the staged BIN binding.
                fields[1].value = AssetDatabase.LoadMainAssetAtPath(folder + "/scene.voxel.json");
                Assert.That(editor.HasModified(), Is.False);
                Assert.That(editor.LastError, Is.Not.Null.And.Not.Empty);
                string alternate = folder + "/empty.bytes";
                File.WriteAllBytes(alternate, new byte[12]);
                AssetDatabase.ImportAsset(alternate, ImportAssetOptions.ForceSynchronousImport);
                fields[1].value = AssetDatabase.LoadMainAssetAtPath(alternate);
                File.SetAttributes(source, File.GetAttributes(source) | FileAttributes.ReadOnly);
                editor.SaveChanges();
                Assert.That(editor.LastError, Does.Contain("read-only"));
                Assert.That(editor.HasModified(), Is.True);
                Assert.That(File.ReadAllText(source), Is.EqualTo(original));
                File.SetAttributes(source, File.GetAttributes(source) & ~FileAttributes.ReadOnly);
                using (var held = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    Assert.DoesNotThrow(editor.SaveChanges, "A real write-sharing failure must stay inside the staged inspector.");
                    Assert.That(editor.LastError, Is.Not.Null.And.Not.Empty);
                    Assert.That(editor.HasModified(), Is.True);
                    Assert.That(File.ReadAllText(source), Is.EqualTo(original));
                }
                editor.DiscardChanges();
                Assert.That(editor.HasModified(), Is.False);
            }
            finally
            {
                if (window != null) window.Close();
                if (source != null && File.Exists(source))
                    File.SetAttributes(source, File.GetAttributes(source) & ~FileAttributes.ReadOnly);
                if (editor != null) UnityEngine.Object.DestroyImmediate(editor);
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }

        [Test]
        public void PackagePathsResolveWithoutWritingUpmCacheAndMissingGuidsRemainSaveable()
        {
            bool checkedPackage = false;
            foreach (var package in UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages())
            {
                string path = package.assetPath + "/package.json";
                if (!File.Exists(Path.Combine(package.resolvedPath, "package.json"))) continue;
                Assert.That(File.ReadAllText(SplatCollision.Editor.SvoCollisionImporter.PhysicalPath(path)), Is.Not.Empty);
                if (package.source != UnityEditor.PackageManager.PackageSource.Local && package.source != UnityEditor.PackageManager.PackageSource.Embedded)
                {
                    Assert.Throws<InvalidDataException>(() => SplatCollision.Editor.SvoCollisionImporter.RequireWritableSource(path));
                    checkedPackage = true;
                }
            }
            Assert.That(checkedPackage, Is.True, "At least one installed read-only package is required for this integration test.");
            string missing = Guid.NewGuid().ToString("N");
            string manifest = SplatCollision.Editor.SvoCollisionImporter.PrepareSource("Assets/missing.svocollision", missing, missing);
            Assert.That(manifest, Does.Contain(missing));
            Assert.Throws<InvalidDataException>(() => SplatCollision.Editor.SvoCollisionImporter.PrepareSource("Assets/missing.svocollision", "", missing));
        }

        [UnityTest]
        public IEnumerator ImporterStagesGuidEditsRevertsAndAppliesWithoutDuplicateAssetControls()
        {
            string folder = "Assets/SvoInspectorTest_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            UnityEditor.Editor editor = null, assetEditor = null;
            EditorWindow window = null;
            try
            {
                string source = WriteSources(folder);
                string original = File.ReadAllText(source), alternate = folder + "/alternate.bytes";
                File.WriteAllBytes(alternate, new byte[12]);
                AssetDatabase.ImportAsset(alternate, ImportAssetOptions.ForceSynchronousImport);
                var asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long id);
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0), Is.True);
                assetEditor = UnityEditor.Editor.CreateEditor(asset);
                Assert.That(assetEditor.CreateInspectorGUI().Query<ObjectField>().ToList(), Is.Empty, "Only the importer owns source controls.");
                editor = UnityEditor.Editor.CreateEditor(AssetImporter.GetAtPath(source));
                var importerEditor = (AssetImporterEditor)editor;
                var panel = editor.CreateInspectorGUI();
                Assert.That(panel.Query<ObjectField>().ToList().Count, Is.EqualTo(2));
                window = ScriptableObject.CreateInstance<SvoInspectorTestWindow>();
                window.titleContent = new GUIContent("Temporary SVO Inspector test");
                window.rootVisualElement.Add(panel); window.ShowUtility(); window.Repaint();
                yield return null; yield return null;
                var field = panel.Query<ObjectField>().ToList()[1];
                field.value = AssetDatabase.LoadMainAssetAtPath(alternate);
                Assert.That(File.ReadAllText(source), Is.EqualTo(original), "Editing is not an implicit save.");
                importerEditor.DiscardChanges();
                yield return null;
                Assert.That(File.ReadAllText(source), Is.EqualTo(original));
                field.value = AssetDatabase.LoadMainAssetAtPath(alternate);
                importerEditor.SaveChanges();
                yield return null;
                Assert.That(File.ReadAllText(source), Does.Contain(AssetDatabase.AssetPathToGUID(alternate)));
                asset = AssetDatabase.LoadAssetAtPath<SvoCollisionAsset>(source);
                Assert.That(asset.GetData().IsRawVoxelSolid(0, 0, 0), Is.False, "Apply must reimport the newly selected payload, not just change the manifest.");
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string afterGuid, out long afterId);
                Assert.That(afterGuid, Is.EqualTo(guid)); Assert.That(afterId, Is.EqualTo(id));
            }
            finally
            {
                if (window != null) window.Close();
                if (editor != null) UnityEngine.Object.DestroyImmediate(editor);
                if (assetEditor != null) UnityEngine.Object.DestroyImmediate(assetEditor);
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            }
        }
    }
}
