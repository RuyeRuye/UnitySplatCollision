using System;
using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SplatCollision.Tests
{
    public sealed class SvoFileLoadingTests
    {
        [UnityTest]
        public IEnumerator EnableLoadsConfiguredFileAndDisableCancelsPendingWork()
        {
            string folder = Path.Combine(Path.GetTempPath(), "SvoEnable_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var go = new GameObject("SVO enable");
            go.SetActive(false);
            var source = go.AddComponent<SvoCollider>();
            try
            {
                string file = Path.Combine(folder, "scene.voxel.json");
                File.WriteAllText(file, "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}");
                File.WriteAllBytes(Path.ChangeExtension(file, ".bin"), new byte[12]);
                source.ConfigureSource(SvoSourceKind.LocalPath, file);
                go.SetActive(true);
                while (source.IsLoading) yield return null;
                Assert.That(source.IsReady, Is.True, source.LastError);
                Assert.That(source.ActiveSource.Configured);
                void Disable() { if (source.IsLoading) go.SetActive(false); }
                source.Changed += Disable;
                var pending = source.LoadAsync();
                source.Changed -= Disable;
                while (!pending.IsCompleted) yield return null;
                Assert.That(pending.IsCanceled);
                Assert.That(source.HasData, Is.False);
                Assert.That(source.LoadState, Is.EqualTo(SvoLoadState.Unloaded));
                go.SetActive(true);
                while (source.IsLoading) yield return null;
                Assert.That(source.IsReady, Is.True, source.LastError);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); Directory.Delete(folder, true); }
        }

        [UnityTest]
        public IEnumerator AsyncExactShortAndTrailingKeepOldReadyDataTransactional()
        {
            var folder = Path.Combine(Path.GetTempPath(), "SvoLoad_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var go = new GameObject("file loading contract");
            var source = go.AddComponent<SvoCollider>();
            string json = Path.Combine(folder, "scene.voxel.json"), bin = Path.Combine(folder, "scene.voxel.bin");
            try
            {
                File.WriteAllText(json, "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}");
                File.WriteAllBytes(bin, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
                var task = source.LoadAsync(json);
                while (!task.IsCompleted)
                    yield return null;
                Assert.That(task.IsCompletedSuccessfully, Is.True, task.Exception?.ToString());
                Assert.That(source.IsReady);
                int version = source.DataVersion;
                foreach (int length in new[] { 8, 13 })
                {
                    File.WriteAllBytes(bin, new byte[length]);
                    task = source.LoadAsync(json);
                    while (!task.IsCompleted)
                        yield return null;
                    Assert.That(task.IsFaulted);
                    var error = task.Exception.GetBaseException();
                    Assert.That(error, length == 8 ? Is.TypeOf<EndOfStreamException>() : Is.TypeOf<InvalidDataException>());
                    Assert.That(source.IsReady);
                    Assert.That(source.DataVersion, Is.EqualTo(version));
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); Directory.Delete(folder, true); }
        }

        [UnityTest]
        public IEnumerator MetadataAndPackedDownloadLimitsRejectBeforePayloadIo()
        {
            var folder = Path.Combine(Path.GetTempPath(), "SvoLimits_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            string json = Path.Combine(folder, "scene.voxel.json");
            try
            {
                File.WriteAllText(json, new string(' ', 1024 * 1024 + 1));
                var operation = SvoCollisionLoader.LoadAsync(json);
                while (!operation.IsCompleted) yield return null;
                Assert.That(operation.IsFaulted);
                Assert.That(operation.Exception.GetBaseException(), Is.TypeOf<InvalidDataException>());
                Assert.That(operation.Exception.GetBaseException().Message, Does.Contain("1 MiB"));
                File.WriteAllText(json, "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":67108864}");
                operation = SvoCollisionLoader.LoadAsync(json);
                while (!operation.IsCompleted) yield return null;
                Assert.That(operation.IsFaulted);
                Assert.That(operation.Exception.GetBaseException(), Is.TypeOf<InvalidDataException>());
                Assert.That(operation.Exception.GetBaseException().Message, Does.Contain("256 MiB"));
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
