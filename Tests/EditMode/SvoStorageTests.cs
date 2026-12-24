using System;
using System.Buffers;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoStorageTests
    {
        const string Json = "{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}";

        [Test]
        public void BorrowAndOwnershipRetainBackingButCopyDoesNot()
        {
            var bytes = SvoContractTests.Pack(0, 15, 15);
            var borrowed = SvoCollisionData.Borrow(SvoContractTests.Metadata(), bytes.AsMemory());
            var owned = SvoCollisionData.TakeOwnership(SvoContractTests.Metadata(), bytes);
            var copied = SvoCollisionData.CopyFrom(SvoContractTests.Metadata(), bytes.AsMemory());
            Assert.That(MemoryMarshal.TryGetArray(borrowed.PackedBytes, out var a));
            Assert.That(MemoryMarshal.TryGetArray(owned.PackedBytes, out var b));
            Assert.That(MemoryMarshal.TryGetArray(copied.PackedBytes, out var c));
            Assert.That(a.Array, Is.SameAs(bytes));
            Assert.That(b.Array, Is.SameAs(bytes));
            Assert.That(c.Array, Is.Not.SameAs(bytes));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public void UnalignedBorrowAndCopyRespectSlice(int offset)
        {
            var bytes = new byte[19];
            SvoContractTests.Pack(0, 15, 15).CopyTo(bytes, offset);
            var view = new ReadOnlyMemory<byte>(bytes, offset, 12);
            var borrowed = SvoCollisionData.Borrow(SvoContractTests.Metadata(), view);
            var copied = SvoCollisionData.CopyFrom(SvoContractTests.Metadata(), view.Span);
            Assert.That(borrowed.IsRawVoxelSolid(0, 0, 0));
            Assert.That(copied.IsRawVoxelSolid(0, 0, 0));
            MemoryMarshal.TryGetArray(borrowed.PackedBytes, out var segment);
            Assert.That(segment.Offset, Is.EqualTo(offset));
            Assert.Throws<InvalidDataException>(() => SvoCollisionData.Borrow(SvoContractTests.Metadata(), bytes));
        }

        sealed class DisposableBacking : MemoryManager<byte>
        {
            readonly byte[] bytes = SvoContractTests.Pack(0, 15, 15);

            public override Span<byte> GetSpan() => bytes;

            public override MemoryHandle Pin(int elementIndex = 0) => throw new NotSupportedException();

            public override void Unpin()
            {
            }

            protected override void Dispose(bool disposing)
            {
            }
        }

        [Test]
        public void DisposableBackingCanBeCopiedButNotBorrowed()
        {
            using (var backing = new DisposableBacking())
            {
                Assert.Throws<ArgumentException>(() => SvoCollisionData.Borrow(SvoContractTests.Metadata(), backing.Memory));
                Assert.That(SvoCollisionData.CopyFrom(SvoContractTests.Metadata(), backing.Memory).IsRawVoxelSolid(0, 0, 0));
            }
        }

        [Test]
        public void NativeReadOnlyCopiesOnceAndNeverDisposesCaller()
        {
            var native = new NativeArray<byte>(SvoContractTests.Pack(0, 15, 15), Allocator.Temp);
            SvoCollisionData a, b;
            try
            {
                a = SvoCollisionLoader.Load(Json, native);
                b = SvoCollisionLoader.Load(Json, native.AsReadOnly());
                Assert.Throws<InvalidDataException>(() => SvoCollisionLoader.Load(Json, native.GetSubArray(0, 8)));
                Assert.That(native.IsCreated);
            }
            finally { native.Dispose(); }
            Assert.That(a.IsRawVoxelSolid(0, 0, 0));
            Assert.That(b.IsRawVoxelSolid(0, 0, 0));
        }

        [Test]
        public void IncrementalValidatorRejectsMalformedLayouts()
        {
            var m = SvoContractTests.Metadata(nodes: 3, leaves: 2, depth: 2);

            foreach (var bytes in new[] { SvoContractTests.Pack(0x01000001, 0, 0, 15, 15), SvoContractTests.Pack(0x01000001, 0x01000001, 0, 15, 15), SvoContractTests.Pack(0x03000001, 0x01000002, 0, 15, 15) })
            {
                Assert.Throws<InvalidDataException>(() => SvoCollisionData.TakeOwnership(m, bytes));
                Assert.Throws<InvalidDataException>(() => { using (var validator = new SvoValidation(m, bytes)) while (!validator.Advance(1)) { } });
            }
            using (var validator = new SvoValidation(SvoContractTests.Metadata(), SvoContractTests.Pack(0, 15, 15)))
            {
                Assert.That(validator.Advance(0), Is.False);
                Assert.That(validator.Advance(1));
                Assert.That(validator.Advance(1));
            }
            Assert.That(SvoCollisionData.TakeOwnership(SvoContractTests.Metadata(nodes: 0, leaves: 0), Array.Empty<byte>()).ByteCount, Is.Zero);
        }

        [Test]
        public void ChunkReceiverCopiesAndRejectsTrailingEvenAfterExactFill()
        {
            var type = typeof(SvoCollisionLoader).GetNestedType("BinaryReceiver", BindingFlags.NonPublic);
            var receive = type.GetMethod("ReceiveData", BindingFlags.Instance | BindingFlags.NonPublic);
            var target = new byte[7];
            using (var handler = (IDisposable)Activator.CreateInstance(type, BindingFlags.Instance | BindingFlags.NonPublic, null, new object[] { target, new byte[4] }, null))
            {
                Assert.That(receive.Invoke(handler, new object[] { new byte[] { 1, 2, 3, 4 }, 4 }), Is.True);
                Assert.That(receive.Invoke(handler, new object[] { new byte[] { 5, 6, 7 }, 3 }), Is.True);
                Assert.That(target, Is.EqualTo(new byte[] { 1, 2, 3, 4, 5, 6, 7 }));
                Assert.That(receive.Invoke(handler, new object[] { new byte[] { 8 }, 1 }), Is.False);
                Assert.That(type.GetProperty("Overflow", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(handler), Is.True);
            }
        }

        [Test]
        public void StrictOverlapDiffersFromSolverThresholdAndTangencyIsClear()
        {
            var q = new SvoVoxelCollision(SvoContractTests.Floor());
            var c = new SvoVector3(1.5, 1.19995, 1.5);
            Assert.That(q.OverlapsSphere(c, .2));
            Assert.That(q.QuerySphere(c, .2, out _), Is.False);
            Assert.That(q.OverlapsSphere(new SvoVector3(1.5, 1.25, 1.5), .25), Is.False);
        }

        [Test]
        public void MappingCacheInvalidatesSameFrameFieldsMatrixAndRecovery()
        {
            var go = new GameObject("mapping cache source");
            var root = new GameObject("mapping cache root");
            try
            {
                var source = go.AddComponent<SvoCollider>();
                source.ConfigureRoot(root.transform);
                Assert.That(source.Load(SvoContractTests.Floor()), Is.True, source.LastError);
                source.TryGetInstance(out var instance);
                var first = instance.WorldBounds;
                root.transform.position = Vector3.right * 3;
                source.TryGetInstance(out instance);
                Assert.That(instance.WorldBounds.center.x, Is.EqualTo(first.center.x + 3).Within(1e-5));
                source.Mapping.offset = Vector3.up * 2;
                source.TryGetInstance(out instance);
                Assert.That(instance.WorldBounds.center.y, Is.EqualTo(first.center.y + 2).Within(1e-5));
                source.Mapping.unitsPerSourceUnit = 0;
                Assert.That(source.TryGetInstance(out _), Is.False);
                source.Mapping.unitsPerSourceUnit = 2;
                Assert.That(source.TryGetInstance(out instance));
                Assert.That(instance.Mapping.Scale, Is.EqualTo(2));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void BlankRootSurvivesInspectorSerializationAndValidation()
        {
            var go = new GameObject("blank-root validation contract");
            try
            {
                var source = go.AddComponent<SvoCollider>();
                var serialized = new UnityEditor.SerializedObject(source);
                serialized.FindProperty("showWhenUnselected").boolValue = true;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                source.SendMessage("OnValidate", SendMessageOptions.RequireReceiver);
                Assert.That(source.Load(SvoContractTests.Floor()), Is.True, source.LastError);
                Assert.That(source.IsReady, Is.True, source.LastError);
                Assert.That(source.Root, Is.Null);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
