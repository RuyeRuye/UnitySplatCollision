using System;
using NUnit.Framework;

namespace SplatCollision.Tests
{
    public sealed class CollisionCompositionTests
    {
        static readonly SvoVector3 Up = new SvoVector3(0, 1, 0);
        static readonly CollisionShape Sphere = new CollisionShape(new SvoVector3(2, 2, -2), .2);
        static readonly CollisionRayRequest Ray = new CollisionRayRequest(new SvoVector3(2, 3, -2), -Up, 10);

        sealed class Source : ICollisionProvider
        {
            internal CollisionProviderSnapshot Snapshot;

            internal Source(CollisionProviderSnapshot snapshot) { Snapshot = snapshot; }

            public CollisionProviderSnapshot Capture() => Snapshot;
        }

        sealed class Fake : CollisionProviderSnapshot
        {
            internal double Distance = 1, Depth;
            internal SvoVector3 Push;
            internal int NormalCalls, CorrectionCalls;
            internal CollisionQueryStatus State = CollisionQueryStatus.Complete;
            internal CollisionResidualState ResidualState = CollisionResidualState.Clear;
            internal CollisionBounds Box;
            internal int MaskLayer;
            internal object Identity;
            internal Action OnNormal;

            public override CollisionQueryStatus Status => State;

            public override CollisionBounds Bounds => Box;

            public override int Layer => MaskLayer;

            public override object Owner => Identity;

            public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
            {
                hit = new CollisionHit { Distance = Distance, Point = ray.Origin + ray.Direction * Distance };
                found = true;
                return State;
            }

            public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
            {
                NormalCalls++; normal = Up; OnNormal?.Invoke(); return State;
            }

            public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap)
            {
                overlap = ResidualState == CollisionResidualState.Overlapping; return State;
            }

            public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
            {
                correction = CorrectionCalls++ == 0 ? Push : default; return State;
            }

            public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
            {
                residual = new CollisionResidual(ResidualState, Depth, 1e-4); return State;
            }
        }

        [TestCase(.001)]
        [TestCase(1)]
        [TestCase(1000)]
        public void SvoResidualAndToleranceScalePerProvider(double scale)
        {
            var frame = new MotionFrameSnapshot(new SvoVector3(1000000, -200, 300), new SvoVector3(1, 0, 0), Up, new SvoVector3(0, 0, -1), scale);
            var provider = new SvoProviderSnapshot(SvoContractTests.Floor(), frame);
            var shape = new CollisionShape(frame.ToWorldPoint(new SvoVector3(1.5, 1.25 - 5e-5, 1.5)), .25 * scale);
            Assert.That(provider.EvaluateResidual(shape, CollisionFilter.All, out var residual), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(residual.Overlap, Is.EqualTo(CollisionResidualState.Overlapping));
            Assert.That(residual.Tolerance, Is.EqualTo(CollisionToleranceState.Within));
            Assert.That(residual.MaximumDepth, Is.EqualTo(5e-5 * scale).Within(Math.Max(1e-10, scale * 1e-10)));
            Assert.That(residual.AllowedDepth / scale, Is.EqualTo(1e-4).Within(1e-10));
        }

        [Test]
        public void OversizedSvoWorkAndInvalidShapesNeverBecomeClear()
        {
            var data = SvoCollisionData.FromBytes(new SvoMetadata("1.1", default, new SvoVector3(128, 128, 128), 1, 4, 5, 1, 0), SvoContractTests.Pack(SvoCollisionData.SolidLeaf));
            var snapshot = new SvoProviderSnapshot(data, MotionFrameSnapshot.World);
            Assert.That(snapshot.QueryOverlap(new CollisionShape(new SvoVector3(64, 64, -64), 40), CollisionFilter.All, out _), Is.EqualTo(CollisionQueryStatus.BudgetExceeded));
            Assert.That(snapshot.QueryOverlap(default, CollisionFilter.All, out _), Is.EqualTo(CollisionQueryStatus.InvalidInput));
            Assert.Throws<ArgumentException>(() => new SvoProviderSnapshot(data, default));
            using var context = new CollisionContext(); context.Register(new Source(snapshot)); using var scope = context.BeginQuery();
            var tilted = new CollisionShape(new SvoVector3(1, 1, -1), .2, new SvoVector3(1, 0, 0), .3);
            Assert.That(scope.Validate(tilted, CollisionCapabilities.Correction), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void OpposingSolidProvidersCannotCancelIntoFalseConvergence()
        {
            var data = SvoCollisionData.FromBytes(SvoContractTests.Metadata(leaves: 0), SvoContractTests.Pack(SvoCollisionData.SolidLeaf));
            using var context = new CollisionContext();
            var left = new MotionFrameSnapshot(new SvoVector3(-4, 0, 0), new SvoVector3(1, 0, 0), Up, new SvoVector3(0, 0, -1), 1);
            var right = new MotionFrameSnapshot(new SvoVector3(.2, 0, 0), new SvoVector3(1, 0, 0), Up, new SvoVector3(0, 0, -1), 1);
            context.Register(new Source(new SvoProviderSnapshot(data, left))); context.Register(new Source(new SvoProviderSnapshot(data, right)));
            using var scope = context.BeginQuery(); var result = scope.Resolve(new CollisionShape(new SvoVector3(.1, 2, -2), .2));
            Assert.That(result.Converged, Is.False);
            Assert.That(result.Status, Is.EqualTo(CollisionQueryStatus.BudgetExceeded));
            Assert.That(result.ResidualOverlap, Is.EqualTo(CollisionResidualState.Overlapping));
            Assert.That(result.ResidualWithinTolerance, Is.EqualTo(CollisionToleranceState.Exceeds));
        }

        [Test]
        public void NearestHitKeepsIdentityAndOnlyWinnerEvaluatesNormal()
        {
            using var context = new CollisionContext();
            var far = new Fake { Distance = 3 }; var near = new Fake();
            context.Register(new Source(far)); long id = context.Register(new Source(near));
            using var scope = context.BeginQuery();
            Assert.That(scope.Raycast(Ray, out var hit, out bool found), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(found); Assert.That(hit.ProviderId, Is.EqualTo(id));
            Assert.That(far.NormalCalls + near.NormalCalls, Is.Zero);
            Assert.That(scope.GetNormal(hit, out var normal), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(normal.Y, Is.EqualTo(1));
            Assert.That(far.NormalCalls, Is.Zero); Assert.That(near.NormalCalls, Is.EqualTo(1));
        }

        [Test]
        public void TiedHitsUseStableRegistrationOrder()
        {
            using var context = new CollisionContext();
            long id = context.Register(new Source(new Fake())); context.Register(new Source(new Fake()));
            using var scope = context.BeginQuery(); scope.Raycast(Ray, out var hit, out _);
            Assert.That(hit.ProviderId, Is.EqualTo(id));
        }

        [Test]
        public void ScopeCopiesAndHitTokensCannotReviveAfterPoolReuse()
        {
            using var context = new CollisionContext(); context.Register(new Source(new Fake()));
            var first = context.BeginQuery(); var copy = first;
            first.Raycast(Ray, out var hit, out _); first.Dispose();
            using var second = context.BeginQuery(); copy.Dispose();
            Assert.That(second.IsValid);
            Assert.That(copy.Raycast(Ray, out _, out _), Is.EqualTo(CollisionQueryStatus.Stale));
            Assert.That(second.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Stale));
        }

        [Test]
        public void TokensAreContextBoundAndRegistryMutationInvalidatesScope()
        {
            using var a = new CollisionContext(); using var b = new CollisionContext();
            a.Register(new Source(new Fake())); b.Register(new Source(new Fake()));
            using var sa = a.BeginQuery(); using var sb = b.BeginQuery();
            sa.Raycast(Ray, out var hit, out _);
            Assert.That(sb.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Stale));
            a.Register(new Source(new Fake()));
            Assert.That(sa.QueryOverlap(Sphere, out _), Is.EqualTo(CollisionQueryStatus.Stale));
        }

        [Test]
        public void DisposingContextInvalidatesOutstandingScopes()
        {
            var context = new CollisionContext(); var scope = context.BeginQuery(); context.Dispose();
            Assert.That(scope.IsValid, Is.False); scope.Dispose();
            Assert.Throws<ObjectDisposedException>(() => context.BeginQuery());
        }

        [Test]
        public void NullCaptureCannotDisappearAsClearSpace()
        {
            using var context = new CollisionContext(); context.Register(new Source(null));
            using var scope = context.BeginQuery();
            Assert.That(scope.QueryOverlap(Sphere, out _), Is.EqualTo(CollisionQueryStatus.Unavailable));
            Assert.That(scope.Raycast(Ray, out _, out _), Is.EqualTo(CollisionQueryStatus.Unavailable));
            Assert.That(scope.Resolve(Sphere).Converged, Is.False);
        }

        [Test]
        public void UnavailableCandidateCannotBeHiddenByAnEarlierHit()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new Fake())); context.Register(new Source(new Fake { State = CollisionQueryStatus.Unavailable }));
            using var scope = context.BeginQuery();
            Assert.That(scope.Raycast(Ray, out _, out _), Is.EqualTo(CollisionQueryStatus.Unavailable));
            Assert.That(scope.QueryOverlap(Sphere, out _), Is.EqualTo(CollisionQueryStatus.Unavailable));
        }

        [Test]
        public void BoundsExcludeDistantUnavailableSource()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new Fake { State = CollisionQueryStatus.Unavailable, Box = new CollisionBounds(new SvoVector3(100, 100, 100), new SvoVector3(101, 101, 101)) }));
            using var scope = context.BeginQuery();
            Assert.That(scope.QueryOverlap(Sphere, out bool overlap), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(overlap, Is.False);
        }

        [Test]
        public void LayerAndOwnerFilteringApplyBeforeReadiness()
        {
            using var context = new CollisionContext(); var owner = new object();
            context.Register(new Source(new Fake { MaskLayer = 3, Identity = owner, State = CollisionQueryStatus.Unavailable }));
            using var byLayer = context.BeginQuery(new CollisionFilter(1));
            using var byOwner = context.BeginQuery(new CollisionFilter(-1, owner));
            Assert.That(byLayer.QueryOverlap(Sphere, out _), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(byOwner.QueryOverlap(Sphere, out _), Is.EqualTo(CollisionQueryStatus.Complete));
        }

        [Test]
        public void UnionExitIsExplicitlyUnsupported()
        {
            using var context = new CollisionContext(); context.Register(new Source(new Fake())); context.Register(new Source(new Fake()));
            using var scope = context.BeginQuery();
            Assert.That(scope.Raycast(new CollisionRayRequest(Ray.Origin, Ray.Direction, 10, true), out _, out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void TinyStrictPenetrationMayConvergeWithinTolerance()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new Fake { ResidualState = CollisionResidualState.Overlapping, Depth = 5e-5 }));
            using var scope = context.BeginQuery(); var result = scope.Resolve(Sphere);
            Assert.That(result.Status, Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(result.Converged);
            Assert.That(result.ResidualOverlap, Is.EqualTo(CollisionResidualState.Overlapping));
            Assert.That(result.ResidualWithinTolerance, Is.EqualTo(CollisionToleranceState.Within));
        }

        [Test]
        public void NoCorrectionIsNotEvidenceOfConvergence()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new Fake { ResidualState = CollisionResidualState.Overlapping, Depth = .01 }));
            using var scope = context.BeginQuery(); var result = scope.Resolve(Sphere);
            Assert.That(result.Status, Is.EqualTo(CollisionQueryStatus.Complete)); Assert.That(result.Converged, Is.False);
            Assert.That(result.ResidualWithinTolerance, Is.EqualTo(CollisionToleranceState.Exceeds));
        }

        [Test]
        public void UnknownResidualCannotProveClearOrConverged()
        {
            using var context = new CollisionContext(); context.Register(new Source(new Fake { ResidualState = CollisionResidualState.Unknown }));
            using var scope = context.BeginQuery(); var result = scope.Resolve(Sphere);
            Assert.That(result.Status, Is.EqualTo(CollisionQueryStatus.Unsupported));
            Assert.That(result.ResidualOverlap, Is.EqualTo(CollisionResidualState.Unknown)); Assert.That(result.Converged, Is.False);
        }

        [Test]
        public void PositionalCorrectionDoesNotInventVelocityConstraints()
        {
            using var context = new CollisionContext(); context.Register(new Source(new Fake { Push = new SvoVector3(.1, .2, 0) }));
            using var scope = context.BeginQuery();
            Assert.That(scope.Resolve(Sphere).Correction.X, Is.EqualTo(.1).Within(1e-10));
            Assert.That(scope.QueryConstraints(Sphere, new CollisionContactConstraint[8], out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void MutationDuringDeferredNormalReturnsStale()
        {
            using var context = new CollisionContext();
            var fake = new Fake { OnNormal = () => context.Register(new Source(new Fake())) };
            context.Register(new Source(fake)); using var scope = context.BeginQuery(); scope.Raycast(Ray, out var hit, out _);
            Assert.That(scope.GetNormal(hit, out _), Is.EqualTo(CollisionQueryStatus.Stale));
        }

        [Test]
        public void DoubleFrameOrthonormalizesAcceptedFloatPrecisionAxes()
        {
            var frame = new MotionFrameSnapshot(new SvoVector3(1e6, -2, 3), new SvoVector3(.6, .8, 0), new SvoVector3(-.8, .60000001, 0), new SvoVector3(0, 0, -1), 17);
            var point = new SvoVector3(.1, 20, -3);
            Assert.That((frame.ToLocalPoint(frame.ToWorldPoint(point)) - point).Length, Is.LessThan(1e-10));
        }

        [TestCase("1.1")]
        [TestCase("1.0")]
        public void SvoStrictOverlapMatchesCoreAcrossTinyRadiiAndLegacyMapping(string version)
        {
            var data = SvoContractTests.Floor(version); var core = new SvoVoxelCollision(data);
            var frame = MotionFrameSnapshot.World; var snapshot = new SvoProviderSnapshot(data, frame); var random = new Random(7291);
            for (int i = 0; i < 800; i++)
            {
                double radius = i % 2 == 0 ? 1e-8 : .2;
                var p = new SvoVector3(random.NextDouble() * 4, 1 + (random.NextDouble() - .5) * radius * 4, random.NextDouble() * 4);
                if (version == "1.0") p = new SvoVector3(-p.X, -p.Y, p.Z);
                var shape = new CollisionShape(frame.ToWorldPoint(p), radius);
                Assert.That(snapshot.QueryOverlap(shape, CollisionFilter.All, out bool actual), Is.EqualTo(CollisionQueryStatus.Complete));
                Assert.That(actual, Is.EqualTo(core.OverlapsSphere(p, radius)), "sample " + i);
            }
        }

        [Test]
        public void SvoTangentTinyResidualTiltAndBufferContracts()
        {
            var frame = MotionFrameSnapshot.World; var snapshot = new SvoProviderSnapshot(SvoContractTests.Floor(), frame);
            var tangent = new CollisionShape(frame.ToWorldPoint(new SvoVector3(1.5, 1.25, 1.5)), .25);
            snapshot.EvaluateResidual(tangent, CollisionFilter.All, out var clear);
            Assert.That(clear.Overlap, Is.EqualTo(CollisionResidualState.Clear));
            var tiny = tangent.At(tangent.Center - Up * 5e-5);
            snapshot.EvaluateResidual(tiny, CollisionFilter.All, out var small);
            Assert.That(small.Overlap, Is.EqualTo(CollisionResidualState.Overlapping));
            Assert.That(small.Tolerance, Is.EqualTo(CollisionToleranceState.Within));
            Assert.That(snapshot.QueryConstraints(tangent, CollisionFilter.All, Span<CollisionContactConstraint>.Empty, out _), Is.EqualTo(CollisionQueryStatus.BufferTooSmall));
            var tilted = new CollisionShape(tangent.Center, .25, new SvoVector3(1, 1, 0).Normalized, .4);
            Assert.That(snapshot.QueryOverlap(tilted, CollisionFilter.All, out _), Is.EqualTo(CollisionQueryStatus.Unsupported));
        }

        [Test]
        public void ConstraintBroadPhaseIncludesContactBandOutsideGrid()
        {
            using var context = new CollisionContext();
            context.Register(new Source(new SvoProviderSnapshot(SvoContractTests.Floor(), MotionFrameSnapshot.World)));
            using var scope = context.BeginQuery();
            var shape = new CollisionShape(new SvoVector3(1.5, 1.2501, -1.5), .25);
            Assert.That(scope.QueryConstraints(shape, new CollisionContactConstraint[8], out int count), Is.EqualTo(CollisionQueryStatus.Complete));
            Assert.That(count, Is.GreaterThan(0));
        }
    }
}
