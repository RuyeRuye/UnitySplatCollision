using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class SvoPlacementTests
    {
        internal static SvoVoxelCollision Grid(Func<int, int, int, bool> solid, bool legacy = false)
        {
            var words = new uint[1 + 8 + 16];
            words[0] = 0xff000001;
            for (int c = 0; c < 8; c++)
            {
                words[1 + c] = (uint)c;
                for (int z = 0; z < 4; z++)
                    for (int y = 0; y < 4; y++)
                        for (int x = 0; x < 4; x++)
                        {
                            int gx = x + ((c & 1) != 0 ? 4 : 0), gy = y + ((c & 2) != 0 ? 4 : 0), gz = z + ((c & 4) != 0 ? 4 : 0), bit = z * 16 + y * 4 + x;
                            if (solid(gx, gy, gz))
                                words[9 + 2 * c + bit / 32] |= 1u << (bit % 32);
                        }
            }
            return new SvoVoxelCollision(SvoCollisionData.TakeOwnership(new SvoMetadata(legacy ? "1.0" : "1.1", default, new SvoVector3(8, 8, 8), 1, 4, 1, 9, 16), SvoContractTests.Pack(words)));
        }

        [Test]
        public void InvalidatedWorkspaceCannotExposePreviousCandidateOrPreference()
        {
            var context = new SvoPlacementContext();
            var request = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), .1, 0, 0,
                SvoPlacementKind.Standable, preferredSpace: SvoPlacementSpace.Cylinder(.3, 1.5));
            var collision = Grid((x, y, z) => y == 0);
            Assert.That(context.Search(collision, request).HasCandidate, Is.True);
            Assert.That(context.Result.MeetsPreferredSpace, Is.True);
            var stale = context.Invalidate();
            Assert.That(stale.Status, Is.EqualTo(SvoPlacementStatus.Stale));
            Assert.That(stale.HasCandidate, Is.False);
            Assert.That(stale.MeetsPreferredSpace, Is.False);
            Assert.That(context.Step().HasCandidate, Is.False);
            Assert.That(context.Search(collision, request).Status, Is.EqualTo(SvoPlacementStatus.Found));
            SvoCollider unavailable = null;
            var world = unavailable.FindPlacement(context, default);
            Assert.That(world.Search.Status, Is.EqualTo(SvoPlacementStatus.Stale));
            Assert.That(world.Search.HasCandidate, Is.False);
            Assert.That(world.EyePosition, Is.EqualTo(UnityEngine.Vector3.zero));
            Assert.That(world.Normal, Is.EqualTo(UnityEngine.Vector3.zero));
        }

        [Test]
        public void TestedEdgesCountsActualTransitionsNotMissingOrAlreadyReachedNeighbors()
        {
            var context = new SvoPlacementContext();
            var floor = Grid((x, y, z) => y == 0);
            var single = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), .1, 0, 0,
                SvoPlacementKind.LocallyReachable, new SvoVector3(3.5, 1.2, 3.5));
            var result = context.Search(floor, single);
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.CandidateCount, Is.EqualTo(1));
            Assert.That(result.TestedEdges, Is.EqualTo(1), "Only the anchor transition is tested; four missing graph neighbors are work attempts, not tests.");
            var pair = new SvoPlacementRequest(new SvoVector3(3, 1, 3.5), .6, 0, 0,
                SvoPlacementKind.LocallyReachable, new SvoVector3(2.5, 1.2, 3.5));
            result = context.Search(floor, pair);
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.CandidateCount, Is.EqualTo(2));
            Assert.That(result.TestedEdges, Is.EqualTo(2), "Anchor and the one unreached neighbor each count once.");
        }

        [Test]
        public void MissingNeighborAttemptsStillBoundConnectivityWork()
        {
            var words = new List<uint> { 0 };
            void Build(int index, int depth)
            {
                if (depth == 0) { words[index] = 0; return; }
                int first = words.Count;
                words[index] = 0x33000000u | (uint)first; // Four XZ children; no occupied upper Y half.
                for (int c = 0; c < 4; c++) words.Add(0);
                for (int c = 0; c < 4; c++) Build(first + c, depth - 1);
            }
            Build(0, 5);
            int nodes = words.Count;
            words.Add(0x000f000f); words.Add(0x000f000f);
            var data = SvoCollisionData.TakeOwnership(new SvoMetadata("1.1", default, new SvoVector3(128, 128, 128), 1, 4, 5, nodes, 2), SvoContractTests.Pack(words.ToArray()));
            var context = new SvoPlacementContext();
            var result = context.Search(new SvoVoxelCollision(data), new SvoPlacementRequest(new SvoVector3(64, 1, 64), 100, 0, 0,
                SvoPlacementKind.LocallyReachable, new SvoVector3(64.5, 1.2, 64.5), stepHeight: 2));
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.SearchLimit));
            Assert.That(result.VisitedVoxels, Is.LessThan(262144));
            Assert.That(result.CandidateCount, Is.EqualTo(16384));
            Assert.That(result.TestedEdges, Is.LessThan(262144 / 2), "Missing floor-level neighbors consume bounded work but are not transition tests.");
            Assert.That(context.Step().Status, Is.EqualTo(SvoPlacementStatus.SearchLimit));
        }

        [Test]
        public void GroundRetainsMultipleFloorsAndUsesNearestNotHighestRoof()
        {
            var q = Grid((x, y, z) => y == 0 || y == 4);
            var context = new SvoPlacementContext();
            var result = context.Search(q, new SvoPlacementRequest(new SvoVector3(3.5, 1.2, 3.5), 2, 2, 5));
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Candidate.SurfacePoint.Y, Is.EqualTo(1));
            bool upper = false, lower = false;
            for (int i = 0; i < context.CandidateCount; i++)
            {
                double y = context.GetCandidate(i).SurfacePoint.Y;
                upper |= y == 5;
                lower |= y == 1;
            }
            Assert.That(upper && lower);
        }

        [Test]
        public void StandabilityRejectsLowCeilingAndUnsupportedFootprint()
        {
            var low = Grid((x, y, z) => y == 0 || y == 2);
            var context = new SvoPlacementContext();
            var request = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), .1, 0, 0, SvoPlacementKind.Standable);
            Assert.That(context.Search(low, request).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
            var ledge = Grid((x, y, z) => y == 0 && x == 3 && z == 3);
            request = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), .1, 0, 0, SvoPlacementKind.Standable, bodyRadius: .6);
            Assert.That(context.Search(ledge, request).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
        }

        [Test]
        public void ReachabilityDoesNotCrossWallOrChangeFloorsByProximity()
        {
            var q = Grid((x, y, z) => y == 0 || y == 4 || x == 4);
            var context = new SvoPlacementContext();
            var request = new SvoPlacementRequest(new SvoVector3(6.5, 1, 3.5), 6, 1, 5, SvoPlacementKind.LocallyReachable, new SvoVector3(2.5, 1.2, 3.5));
            var result = context.Search(q, request);
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Candidate.SurfacePoint.X, Is.LessThan(4));
            Assert.That(result.Candidate.SurfacePoint.Y, Is.EqualTo(1));
        }

        [Test]
        public void InvalidAnchorCancellationAndWorkspaceReuseAreExplicit()
        {
            var q = Grid((x, y, z) => y == 0);
            var context = new SvoPlacementContext();
            var invalid = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), 2, 1, 1, SvoPlacementKind.LocallyReachable, new SvoVector3(100, 1, 100));
            Assert.That(context.Search(q, invalid).Status, Is.EqualTo(SvoPlacementStatus.InvalidAnchor));
            var valid = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), 3, 1, 5);
            context.Begin(q, valid);
            Assert.That(context.Cancel().Status, Is.EqualTo(SvoPlacementStatus.Cancelled));
            Assert.That(context.Search(q, valid).Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(context.Search(q, new SvoPlacementRequest(default, double.NaN, 0, 0)).Status, Is.EqualTo(SvoPlacementStatus.InvalidInput));
        }

        [Test]
        public void DisabledSpawnAdjustmentPreservesPoseAndReportsRealEngagement()
        {
            var q = Grid((x, y, z) => y == 0);
            var motor = new SvoWalkMotor();
            motor.Attach(q);
            var pose = new SvoVector3(3.5, 2.5, 3.5);
            motor.Enter(pose, 12, 3, false);
            Assert.That(motor.Position, Is.EqualTo(pose));
            motor.Enter(new SvoVector3(3.5, .5, 3.5), 0, 0, false);
            Assert.That(motor.Position.Y, Is.EqualTo(.5));
            Assert.That(motor.Engagement, Is.EqualTo(SvoCollisionEngagement.Held));
        }

        [Test]
        public void LegacyGroundUsesCorrectedUpAndKeepsRawSupportingIdentity()
        {
            var context = new SvoPlacementContext();
            var result = context.Search(Grid((x, y, z) => y == 7, true),
                new SvoPlacementRequest(new SvoVector3(-3.5, -7, 3.5), .1, 0, 0));
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Candidate.SurfacePoint.Y, Is.EqualTo(-7));
            Assert.That(result.Candidate.VoxelY, Is.EqualTo(7));
            Assert.That(result.Candidate.Normal.Y, Is.GreaterThan(0));
        }

        [Test]
        public void FootprintAndConnectivityDoNotBridgeMissingSupportColumns()
        {
            var context = new SvoPlacementContext();
            var hole = Grid((x, y, z) => y == 0 && !(x == 4 && z == 3));
            var request = new SvoPlacementRequest(new SvoVector3(3.5, 1, 3.5), .1, 0, 0,
                SvoPlacementKind.Standable, bodyRadius: 1.1, height: 3, eyeHeight: 2);
            Assert.That(context.Search(hole, request).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
            var gap = Grid((x, y, z) => y == 0 && x != 4);
            request = new SvoPlacementRequest(new SvoVector3(6.5, 1, 3.5), 6, 1, 1,
                SvoPlacementKind.LocallyReachable, new SvoVector3(2.5, 1.2, 3.5));
            var result = context.Search(gap, request);
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Candidate.SurfacePoint.X, Is.LessThan(4));
        }

        [Test]
        public void ExactVisitBudgetNeverPromotesPartialCandidatesToFound()
        {
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(128, 128, 128), 1, 4, 5, 1, 0);
            var query = new SvoVoxelCollision(SvoCollisionData.TakeOwnership(metadata, SvoContractTests.Pack(SvoCollisionData.SolidLeaf)));
            var context = new SvoPlacementContext();
            var request = new SvoPlacementRequest(new SvoVector3(64, 64, 64), 100, 128, 128);
            var result = context.Search(query, request);
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.SearchLimit));
            Assert.That(result.VisitedVoxels, Is.EqualTo(262144));
            Assert.That(result.HasCandidate, Is.True);
            Assert.That(context.Step().Status, Is.EqualTo(SvoPlacementStatus.SearchLimit));
        }

        [Test]
        public void SpacePreferenceChoosesFarOpenFloorAndHardSpaceNeverDeletesDoorwayNodes()
        {
            var q = Grid((x, y, z) => y == 0 || x <= 4 && z != 3);
            var context = new SvoPlacementContext();
            var target = new SvoVector3(2.5, 1, 3.5);
            var spacious = SvoPlacementSpace.Cylinder(1.1, 1.5);
            var preferred = context.Search(q, new SvoPlacementRequest(target, 5, 0, 0, SvoPlacementKind.Standable, preferredSpace: spacious));
            Assert.That(preferred.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(preferred.MeetsPreferredSpace);
            Assert.That(preferred.Candidate.SurfacePoint.X, Is.GreaterThan(5));
            var reachable = context.Search(q, new SvoPlacementRequest(target, 5, 0, 0, SvoPlacementKind.LocallyReachable,
                new SvoVector3(2.5, 1.2, 3.5), requiredSpace: spacious));
            Assert.That(reachable.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(reachable.Candidate.SurfacePoint.X, Is.GreaterThan(5), "The graph must retain the narrow transition nodes.");
        }

        [Test]
        public void PreferredFallbackHardRejectionOffsetBoxAndSupportAreExplicit()
        {
            var q = Grid((x, y, z) => y == 0 || x == 4 && y == 2 && z == 3);
            var context = new SvoPlacementContext();
            var target = new SvoVector3(3.5, 1, 3.5);
            var unavailable = SvoPlacementSpace.Cylinder(10, 1.5);
            var fallback = context.Search(q, new SvoPlacementRequest(target, .1, 0, 0, SvoPlacementKind.Standable, preferredSpace: unavailable));
            Assert.That(fallback.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(fallback.MeetsPreferredSpace, Is.False);
            Assert.That(context.Search(q, new SvoPlacementRequest(target, .1, 0, 0, SvoPlacementKind.Standable, requiredSpace: unavailable)).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
            var offsetBox = SvoPlacementSpace.Box(new SvoVector3(.8, 1.5, .8), new SvoVector3(1, .75, 0));
            Assert.That(context.Search(q, new SvoPlacementRequest(target, .1, 0, 0, SvoPlacementKind.Standable, requiredSpace: offsetBox)).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
            var hole = Grid((x, y, z) => y == 0 && !(x == 4 && z == 3));
            Assert.That(context.Search(hole, new SvoPlacementRequest(target, .1, 0, 0, SvoPlacementKind.Standable, requiredSpace: SvoPlacementSpace.Cylinder(1.1, 1.5))).Status, Is.EqualTo(SvoPlacementStatus.NotFoundInDomain));
        }

        [Test]
        public void SpaceIsOptInLayeredBoundedAndLegacyCorrected()
        {
            var context = new SvoPlacementContext();
            var space = SvoPlacementSpace.Box(new SvoVector3(2, 1.5, 2));
            var target = new SvoVector3(-3.5, -7, 3.5);
            var legacy = Grid((x, y, z) => y == 7, true);
            var result = context.Search(legacy, new SvoPlacementRequest(target, .1, 0, 0, SvoPlacementKind.Standable, requiredSpace: space));
            Assert.That(result.Status, Is.EqualTo(SvoPlacementStatus.Found));
            Assert.That(result.Candidate.VoxelY, Is.EqualTo(7));
            Assert.That(result.SpaceChecks, Is.GreaterThan(0));
            Assert.That(context.Search(legacy, new SvoPlacementRequest(target, 1, 0, 0, requiredSpace: space)).Status, Is.EqualTo(SvoPlacementStatus.InvalidInput));
            Assert.That(context.Search(legacy, new SvoPlacementRequest(target, 1, 0, 0, SvoPlacementKind.Standable, requiredSpace: SvoPlacementSpace.Cylinder(1e9, 2))).Status, Is.EqualTo(SvoPlacementStatus.SearchLimit));
        }
    }
}
