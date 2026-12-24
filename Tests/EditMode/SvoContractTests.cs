using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoContractTests
    {
        public static SvoMetadata Metadata(string version = "1.1", int nodes = 1, int leaves = 2, int depth = 0) => new SvoMetadata(version, default, new SvoVector3(4, 4, 4), 1, 4, depth, nodes, leaves);

        public static byte[] Pack(params uint[] words)
        {
            var bytes = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++)
                for (int b = 0; b < 4; b++)
                    bytes[i * 4 + b] = (byte)(words[i] >> (8 * b));
            return bytes;
        }

        public static SvoCollisionData Floor(string version = "1.1") => SvoCollisionData.FromBytes(Metadata(version), Pack(0, 0x000f000f, 0x000f000f));

        [Test]
        public void MixedLeafBits31_32_63AreUnsignedAndDistinct()
        {
            var data = SvoCollisionData.FromBytes(Metadata(), Pack(0, 0x80000000, 0x80000001));
            Assert.That(data.IsRawVoxelSolid(3, 3, 1));
            Assert.That(data.IsRawVoxelSolid(0, 0, 2));
            Assert.That(data.IsRawVoxelSolid(3, 3, 3));
            Assert.That(data.IsRawVoxelSolid(2, 3, 1), Is.False);
            Assert.That(data.IsRawVoxelSolid(-1, 0, 0), Is.False);
        }

        [Test]
        public void SolidSentinelDoesNotBecomeAChildReference()
        {
            var data = SvoCollisionData.FromBytes(Metadata(nodes: 1, leaves: 0), Pack(SvoCollisionData.SolidLeaf));
            Assert.That(data.IsRawVoxelSolid(3, 3, 3));
        }

        [Test]
        public void InteriorOriginAndExitSolidHaveDifferentSemantics()
        {
            var q = new SvoVoxelCollision(Floor());
            var origin = new SvoVector3(2, .5, 2);
            var up = new SvoVector3(0, 1, 0);
            Assert.That(q.QueryRay(origin, up, 10, out var inside));
            Assert.That(inside.Parameter, Is.Zero);
            Assert.That(q.QueryRay(origin, up, 10, out var exit, true));
            Assert.That(exit.Point.Y, Is.EqualTo(1).Within(1e-8));
            Assert.That(exit.ExitSolid);
        }

        [TestCase("1.0")]
        [TestCase(null)]
        public void LegacyVersionFlipsXYExactlyOnce(string version)
        {
            var q = new SvoVoxelCollision(Floor(version));
            Assert.That(q.QueryRay(new SvoVector3(-2, 2, 2), new SvoVector3(0, -1, 0), 10, out var hit));
            Assert.That(hit.Point.Y, Is.EqualTo(0).Within(1e-8));
            Assert.That(hit.Point.X, Is.EqualTo(-2).Within(1e-8));
        }

        [Test]
        public void CallerBytesCannotMutateLoadedTree()
        {
            var bytes = Pack(0, 0x000f000f, 0x000f000f);
            var data = SvoCollisionData.FromBytes(Metadata(), bytes);
            Array.Clear(bytes, 0, bytes.Length);
            Assert.That(data.IsRawVoxelSolid(0, 0, 0));
        }

        [Test]
        public void RejectsWrongLengthsUnknownVersionsAndInvalidReferences()
        {
            Assert.Throws<InvalidDataException>(() => SvoCollisionData.FromBytes(Metadata(), new byte[8]));
            Assert.Throws<EndOfStreamException>(() => SvoCollisionData.Read(Metadata(), new MemoryStream(new byte[8])));
            Assert.Throws<InvalidDataException>(() => SvoCollisionData.Read(Metadata(), new MemoryStream(new byte[13])));
            Assert.Throws<NotSupportedException>(() => Metadata("2.0"));
            Assert.Throws<InvalidDataException>(() => SvoCollisionData.FromBytes(Metadata(), Pack(1, 0, 0)));
            Assert.Throws<InvalidDataException>(() => SvoCollisionData.FromBytes(Metadata(nodes: 2, depth: 1), Pack(0x01000000, 0, 0, 0)));
        }

        [Test]
        public void WorldRayUsesWorldDistanceDespiteDirectionMagnitudeAndScale()
        {
            var matrix = Matrix4x4.TRS(new Vector3(7, -3, 2), Quaternion.Euler(25, 42, 17), Vector3.one * 2) * Matrix4x4.Scale(new Vector3(1, 1, -1));
            var i = new SvoCollisionInstance(Floor(), matrix);
            var ray = new Ray(matrix.MultiplyPoint3x4(new Vector3(2, 3, 2)), matrix.MultiplyVector(Vector3.down) * 7);
            Assert.That(i.Raycast(ray, out var hit, 4.01f));
            Assert.That(hit.Distance, Is.EqualTo(4).Within(1e-4));
            Assert.That(i.Raycast(ray, out _, 3.9f), Is.False);
            Assert.That(Vector3.Distance(hit.Point, matrix.MultiplyPoint3x4(new Vector3(2, 1, 2))), Is.LessThan(1e-4));
        }

        [Test]
        public void UnityCapsuleHeightIsTotalHeightNotSegmentHalfHeight()
        {
            var i = new SvoCollisionInstance(Floor(), Matrix4x4.identity);
            Assert.That(i.CheckSphere(new Vector3(1.5f, 1.9f, 1.5f), .2f), Is.False);
            Assert.That(i.ResolveCapsule(new Vector3(1.5f, 1.9f, 1.5f), 2, .2f, out var push));
            Assert.That(push.y, Is.GreaterThan(.09f));
        }

        [Test]
        public void RootRejectsNonuniformShearAndReflectionButExplicitAxisReflectionWorks()
        {
            Assert.That(SvoMappingSnapshot.TryCreate(Matrix4x4.Scale(new Vector3(1, 2, 1)), false, out _, out _), Is.False);
            var shear = Matrix4x4.identity;
            shear.m01 = .1f;
            Assert.That(SvoMappingSnapshot.TryCreate(shear, false, out _, out _), Is.False);
            Assert.That(SvoMappingSnapshot.TryCreate(Matrix4x4.Scale(new Vector3(-1, 1, 1)), false, out _, out _), Is.False);
            var mapping = new SvoCoordinateMapping();
            Assert.That(mapping.TryCapture(null, out var m, out _));
            Assert.That(m.Handedness, Is.EqualTo(-1));
            m.ToCanonicalAngles(m.ToWorldRotation(42, 17), out double yaw, out double pitch);
            Assert.That(yaw, Is.EqualTo(42).Within(1e-4));
            Assert.That(pitch, Is.EqualTo(17).Within(1e-4));
        }

        [Test]
        public void FullPitchSweepStaysBetweenVerticalLimits()
        {
            var walk = new SvoWalkMotor();
            var fly = new SvoFlyMotor();
            walk.Enter(default, 0, -90);
            fly.Enter(default, 0, -90);
            walk.Update(.05, new SvoWalkInput { PitchDelta = 180 });
            fly.Update(.05, new SvoFlyInput { PitchDelta = 180 });
            Assert.That(walk.Pitch, Is.InRange(0d, 90d));
            Assert.That(fly.Pitch, Is.InRange(0d, 90d));
        }

        [TestCase(90)]
        [TestCase(-90)]
        public void VerticalViewRetainsHeadingAcrossMotorReentry(double vertical)
        {
            var mapping = new SvoCoordinateMapping { rotation = new Vector3(16, 37, -12) };
            Assert.That(mapping.TryCapture(null, out var frame, out _));
            frame.ToCanonicalAngles(frame.ToWorldRotation(123, vertical), out var yaw, out var pitch);
            Assert.That(yaw, Is.EqualTo(123).Within(.001));
            Assert.That(pitch, Is.EqualTo(vertical).Within(.001));
        }

        [Test]
        public void DestroyedRootFailsUntilExplicitlyReconfigured()
        {
            var go = new GameObject("contract collider");
            var root = new GameObject("contract root");
            try
            {
                var c = go.AddComponent<SvoCollider>();
                c.ConfigureRoot(root.transform);
                Assert.That(c.Load(Floor()), Is.True, c.LastError);
                UnityEngine.Object.DestroyImmediate(root);
                Assert.That(c.TryGetInstance(out _), Is.False);
                c.ConfigureRoot(null);
                Assert.That(c.TryGetInstance(out _));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); if (root != null) UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void SparseChildrenAndNonCubicGridKeepMissingSpaceEmpty()
        {
            var m = new SvoMetadata("1.1", default, new SvoVector3(8, 4, 4), 1, 4, 1, 2, 0);
            var data = SvoCollisionData.FromBytes(m, Pack(0x01000001, SvoCollisionData.SolidLeaf));
            Assert.That(data.IsRawVoxelSolid(1, 1, 1));
            Assert.That(data.IsRawVoxelSolid(5, 1, 1), Is.False);
            var q = new SvoVoxelCollision(data);
            Assert.That(q.QueryRay(new SvoVector3(7, 1, 1), new SvoVector3(-1, 0, 0), 10, out var hit));
            Assert.That(hit.Point.X, Is.EqualTo(4));
        }

        [Test]
        public void EmptyTreesAndOutsideShapesDoNotReportHits()
        {
            var empty = new SvoVoxelCollision(SvoCollisionData.FromBytes(Metadata(nodes: 0, leaves: 0), Array.Empty<byte>()));
            Assert.That(empty.QueryRay(new SvoVector3(2, 3, 2), new SvoVector3(0, -1, 0), 10, out _), Is.False);
            Assert.That(new SvoVoxelCollision(Floor()).QueryCapsule(new SvoVector3(100000, 1, 1), .5, .2, out _), Is.False);
        }

        [Test]
        public void FailedAssetReplacementPreservesPreviouslyReadyQueries()
        {
            var go = new GameObject("replacement contract");
            var asset = ScriptableObject.CreateInstance<SvoCollisionAsset>();
            try
            {
                var c = go.AddComponent<SvoCollider>();
                Assert.That(c.Load(Floor()), Is.True, c.LastError);
                int version = c.DataVersion;
                Assert.That(c.Load(asset), Is.False);
                Assert.That(c.LoadState, Is.EqualTo(SvoLoadState.Failed));
                Assert.That(c.IsReady);
                Assert.That(c.DataVersion, Is.EqualTo(version));
                Assert.That(c.Raycast(new Ray(new Vector3(2, 3, -2), Vector3.down), out _, 10));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(asset); }
        }

        [Test]
        public void PairedUriRetainsQueryAndFragment()
        {
            Assert.That(SvoCollisionLoader.InferBinaryLocation("https://example.invalid/scene.voxel.json?v=3#x"), Is.EqualTo("https://example.invalid/scene.voxel.bin?v=3#x"));
        }
    }
}
