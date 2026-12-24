using NUnit.Framework;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoWorldPlacementTests
    {
        static readonly Vector3 Target = new Vector3(1.5f, 1, 1.5f);
        static readonly SvoWorldPlacementSpace WideBox = SvoWorldPlacementSpace.Box(new Vector3(3.5f, 2, 3.5f));
        SvoCollider source;

        [SetUp]
        public void Create()
        {
            source = new GameObject("World placement").AddComponent<SvoCollider>();
            source.ConfigureRoot(source.transform);
        }

        [TearDown]
        public void Cleanup() => Object.DestroyImmediate(source.gameObject);

        void LoadPlatforms(bool includeFarPlatform)
        {
            // The near 3x3 island supports the body but not the box. The far 5x5 island supports both.
            var grid = SvoPlacementTests.Grid((x, y, z) =>
                y == 0 && ((x < 3 && z < 3) || (includeFarPlatform && x >= 3 && z >= 3)));
            Assert.That(source.Load(grid.Data), Is.True, source.LastError);
        }

        SvoWorldPlacementResult Search(Vector3 target, float radius, SvoWorldPlacementSpace required = default,
            SvoWorldPlacementSpace preferred = default)
        {
            // Derive expected positions independently of the mapping under test. The default preset flips Z.
            var world = source.transform.TransformPoint(target.x, target.y, -target.z);
            var request = new SvoWorldPlacementRequest(world, radius, .01f, .01f, SvoPlacementKind.Standable,
                requiredSpace: required, preferredSpace: preferred);
            return source.FindPlacement(new SvoPlacementContext(), request);
        }

        [Test]
        public void RequiredSpaceRejectsUndersizedPlatform()
        {
            LoadPlatforms(true);
            var result = Search(Target, 7, required: WideBox);
            Assert.That(result.Search.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.SurfacePoint.x, Is.GreaterThanOrEqualTo(4.75f));
            Assert.That(result.SurfacePoint.z, Is.LessThanOrEqualTo(-4.75f));
        }

        [Test]
        public void BodyFitsButRequiredSpaceDoesNot()
        {
            LoadPlatforms(false);
            Assert.That(Search(Target, 7).Search.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(Search(Target, 7, required: WideBox).Search.Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
        }

        [Test]
        public void PreferredSpaceFallsBackToValidBodyPlacement()
        {
            LoadPlatforms(false);
            var result = Search(Target, 7, preferred: WideBox);
            Assert.That(result.Search.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Search.MeetsPreferredSpace, Is.False);
            Assert.That(result.Distance, Is.LessThan(1e-4f));
        }

        [Test]
        public void RequiredSpaceScalesWithWorldMapping()
        {
            LoadPlatforms(false);
            Assert.That(Search(Target, .1f, required: WideBox).Search.Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
            // Keep the requested world size fixed while doubling the physical width of the island.
            source.transform.localScale = Vector3.one * 2;
            var result = Search(Target, .1f, required: WideBox);
            Assert.That(result.Search.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(Vector3.Distance(result.SurfacePoint, new Vector3(3, 2, -3)), Is.LessThan(1e-4f));
            Assert.That(result.EyePosition.y - result.FootPosition.y, Is.EqualTo(1.3f).Within(1e-4f));
        }

        [Test]
        public void RequiredSpaceFollowsRotatedRoot()
        {
            // An asymmetric strip distinguishes the mapped axes even when world Up is horizontal.
            var grid = SvoPlacementTests.Grid((x, y, z) => y == 0 && x < 3 && z < 5);
            Assert.That(source.Load(grid.Data), Is.True, source.LastError);
            source.transform.SetPositionAndRotation(new Vector3(6, 8, 1), Quaternion.Euler(0, 90, 90));
            var target = new Vector3(1.5f, 1, 2.5f);
            var along = SvoWorldPlacementSpace.Box(new Vector3(2, 2, 4));
            var across = SvoWorldPlacementSpace.Box(new Vector3(4, 2, 2));
            var result = Search(target, .1f, required: along);
            Assert.That(result.Search.Status, Is.EqualTo(SvoPlacementStatus.Found));
            var up = source.transform.up;
            Assert.That(Vector3.Dot(result.Normal, up), Is.GreaterThan(.999f));
            Assert.That(Vector3.Distance(result.EyePosition, result.SurfacePoint + up * 1.5f), Is.LessThan(1e-4f));
            Assert.That(Search(target, .1f, required: across).Search.Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
        }
    }
}
