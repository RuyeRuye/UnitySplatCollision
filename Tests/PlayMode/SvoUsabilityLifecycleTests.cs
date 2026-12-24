using NUnit.Framework;
using UnityEngine;

namespace SplatCollision.Tests
{
    public sealed class SvoUsabilityLifecycleTests
    {
        GameObject environment, actor, frameObject;
        SvoCollider source;

        [SetUp]
        public void Create()
        {
            environment = new GameObject("usability floor");
            actor = new GameObject("usability eye");
            frameObject = new GameObject("independent reference frame");
            source = environment.AddComponent<SvoCollider>();
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2);
            Assert.That(source.Load(SvoCollisionData.FromBytes(metadata, new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 })), Is.True, source.LastError);
            actor.transform.position = new Vector3(1.5f, 3, -1.5f);
        }

        [TearDown]
        public void Cleanup()
        {
            Object.DestroyImmediate(actor);
            Object.DestroyImmediate(frameObject);
            Object.DestroyImmediate(environment);
        }

        [TestCase(25, 0)]
        [TestCase(0, 30)]
        public void WalkMovesAndLooksWhenEnvironmentAndFrameTiltTogether(float x, float z)
        {
            environment.transform.rotation = Quaternion.Euler(x, 12, z);
            source.ConfigureRoot(environment.transform);
            var frame = frameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(environment.transform);
            actor.transform.SetPositionAndRotation(environment.transform.TransformPoint(new Vector3(1.5f, 3, -1.5f)), environment.transform.rotation);
            var walk = actor.AddComponent<SvoCharacterController>();
            walk.UpdateAutomatically = false;
            walk.Configure(frame);
            Assert.That(walk.Tick(0), Is.True, walk.LastError);
            var before = actor.transform.position;
            var rotation = actor.transform.rotation;
            for (int i = 0; i < 10; i++)
            {
                walk.SetMoveInput(Vector2.up);
                walk.AddLookDelta(new Vector2(1, .5f));
                Assert.That(walk.Tick(1f / 60), Is.True, walk.LastError);
            }
            Assert.That(Vector3.Distance(actor.transform.position, before), Is.GreaterThan(.01));
            Assert.That(Quaternion.Angle(rotation, actor.transform.rotation), Is.GreaterThan(1));
        }

        [Test]
        public void TiltedWalkAgainstUnalignedSvoReportsUnsupportedButSphereFlightStillWorks()
        {
            frameObject.transform.rotation = Quaternion.Euler(15, 0, 0);
            var frame = frameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(frameObject.transform);
            var walk = actor.AddComponent<SvoCharacterController>();
            walk.UpdateAutomatically = false;
            walk.AdjustSpawn = false;
            walk.Configure(frame);
            Assert.That(walk.Tick(0), Is.False);
            Assert.That(walk.LastQueryStatus, Is.EqualTo(CollisionQueryStatus.Unsupported));
            Assert.That(walk.LastError, Does.Contain("local Up"));
            walk.enabled = false;
            var fly = actor.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            fly.AdjustSpawn = false;
            fly.Configure(frame);
            Assert.That(fly.Tick(0), Is.True, fly.LastError);
            var before = actor.transform.position;
            fly.SetMoveInput(Vector3.up);
            fly.AddLookDelta(new Vector2(5, 2));
            Assert.That(fly.Tick(.05f), Is.True, fly.LastError);
            Assert.That(Vector3.Distance(before, actor.transform.position), Is.GreaterThan(0));
        }

        [Test]
        public void ExplicitRebindPreservesWorldPoseClearsInputAndCancelsOldTarget()
        {
            var frame = frameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(null);
            var fly = actor.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            fly.AdjustSpawn = false;
            fly.Configure(frame);
            Assert.That(fly.Tick(0), Is.True);
            var navigation = actor.AddComponent<SvoClickNavigation>();
            navigation.Configure(fly);
            Assert.That(navigation.TryNavigateTo(new Vector3(3, 3, -3), Vector3.up));
            var before = actor.transform.position;
            fly.SetMoveInput(Vector3.up);
            frameObject.transform.position = new Vector3(100, 0, 0);
            frame.Configure(frameObject.transform);
            Assert.That(fly.Tick(0), Is.True, fly.LastError);
            Assert.That(Vector3.Distance(before, actor.transform.position), Is.LessThan(1e-4));
            Assert.That(fly.HasManualInput, Is.False);
            navigation.SendMessage("Update");
            Assert.That(navigation.IsNavigating, Is.False);
            Assert.That(navigation.LastResult, Is.EqualTo(SvoNavigationResult.Cancelled));
            fly.Configure(null);
            Assert.That(fly.Tick(0), Is.True, fly.LastError);
            Assert.That(Vector3.Distance(before, actor.transform.position), Is.LessThan(1e-4));
        }

        [Test]
        public void DestroyedFrameFailsUntilExplicitWorldReconfiguration()
        {
            var frame = frameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(null);
            var fly = actor.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            fly.AdjustSpawn = false;
            fly.Configure(frame);
            Assert.That(fly.Tick(0));
            Object.DestroyImmediate(frame);
            Assert.That(fly.Tick(0), Is.False);
            Assert.That(fly.LastError, Does.Contain("destroyed"));
            fly.Configure(null);
            Assert.That(fly.Tick(0), Is.True, fly.LastError);
        }

        sealed class ProbeHandler : ISvoPlayerInputHandler
        {
            internal int Moves, Clears;
            internal SvoPlayerInputState Last;

            public void ApplyMovement(in SvoPlayerInputState input) { Moves++; Last = input; }

            public void ApplyLook(Vector2 degrees) { }

            public void Clear() => Clears++;
        }

        [Test]
        public void CustomInputHandlerResolvesOnceAndClearsOnRebindPauseAndDisable()
        {
            var first = actor.AddComponent<NavigationProbeController>();
            var second = frameObject.AddComponent<NavigationProbeController>();
            var input = environment.AddComponent<SvoPlayerInput>();
            var firstHandler = new ProbeHandler();
            var secondHandler = new ProbeHandler();
            int factories = 0;
            input.RegisterHandler<NavigationProbeController>(target =>
            {
                factories++;
                return target == first ? firstHandler : secondHandler;
            });
            input.Configure(first, null, null);
            input.ApplyMovement(new SvoPlayerInputState(Vector2.one, 1, true, true));
            input.ApplyMovement(default);
            Assert.That(firstHandler.Moves, Is.EqualTo(2));
            Assert.That(secondHandler.Moves, Is.Zero, "Never broadcast to another enabled controller.");
            Assert.That(factories, Is.EqualTo(1));
            input.Configure(second, null, null);
            Assert.That(firstHandler.Clears, Is.GreaterThan(0));
            input.ApplyMovement(new SvoPlayerInputState(Vector2.up, -1, false, false, true));
            Assert.That(secondHandler.Last.Vertical, Is.EqualTo(-1));
            Assert.That(secondHandler.Last.Slow);
            input.SetUiMode(true);
            input.ApplyMovement(default);
            Assert.That(secondHandler.Moves, Is.EqualTo(1));
            input.ResumeNavigation();
            input.ApplyMovement(default);
            Assert.That(secondHandler.Moves, Is.EqualTo(2));
            second.enabled = false;
            input.ApplyMovement(default);
            Assert.That(secondHandler.Clears, Is.GreaterThan(0));
            Assert.That(secondHandler.Moves, Is.EqualTo(2));
            input.enabled = false;
        }

        sealed class MovementSource : ISvoPlayerInputSource
        {
            internal bool Active;
            internal int Resets;
            internal SvoPlayerInputState Input;

            public bool TryReadMovement(out SvoPlayerInputState input)
            {
                input = Input;
                return Active;
            }

            public void ResetInput()
            {
                Active = false;
                Resets++;
            }
        }

        [Test]
        public void ExternalMovementOverridesWholeFrameAndClearsOnLifecycleChanges()
        {
            var input = environment.AddComponent<SvoPlayerInput>();
            var first = actor.AddComponent<NavigationProbeController>();
            var second = frameObject.AddComponent<NavigationProbeController>();
            input.Configure(first, null, null);
            var source = new MovementSource();
            input.SetMovementSource(source);
            var keyboard = new SvoPlayerInput.InputFrame { Move = Vector2.up, Jump = true, Slow = true };
            Assert.That(input.ReadMovement(keyboard).Move, Is.EqualTo(Vector2.up));

            source.Active = true;
            source.Input = new SvoPlayerInputState(Vector2.right, fast: true);
            var chosen = input.ReadMovement(keyboard);
            Assert.That(chosen.Move, Is.EqualTo(Vector2.right));
            Assert.That(chosen.Fast && !chosen.Slow && !chosen.JumpHeld);

            source.Input = new SvoPlayerInputState(new Vector2(float.NaN, 0));
            Assert.That(input.ReadMovement(keyboard).Move, Is.EqualTo(Vector2.up));
            input.SetUiMode(true);
            Assert.That(source.Active, Is.False);
            input.ResumeNavigation();
            source.Active = true;
            input.SendMessage("OnApplicationFocus", false);
            Assert.That(source.Active, Is.False);
            source.Active = true;
            input.Configure(second, null, null);
            Assert.That(source.Active, Is.False);
            source.Active = true;
            input.SetMovementSource(null);
            Assert.That(source.Active, Is.False);
            Assert.That(source.Resets, Is.GreaterThanOrEqualTo(5));
        }

        [Test]
        public void MissingHandlerIsDiagnosedAndDefaultWalkFlyHandlersPreserveSemantics()
        {
            var input = environment.AddComponent<SvoPlayerInput>();
            var probe = actor.AddComponent<NavigationProbeController>();
            input.Configure(probe, null, null);
            input.ApplyMovement(default);
            Assert.That(input.LastError, Does.Contain("RegisterHandler"));
            var walk = actor.AddComponent<SvoCharacterController>();
            walk.UpdateAutomatically = false;
            input.Configure(walk, null, null);
            input.ApplyMovement(new SvoPlayerInputState(Vector2.zero, 0, true, true));
            Assert.That(input.LastError, Is.Null);
            Assert.That(walk.HasManualInput);
            Assert.That(walk.NavigationSpeedScale, Is.EqualTo(2));
            var fly = frameObject.AddComponent<SvoFlyController>();
            fly.UpdateAutomatically = false;
            input.Configure(fly, null, null);
            input.ApplyMovement(new SvoPlayerInputState(Vector2.zero, 1, false, false, true));
            Assert.That(walk.HasManualInput, Is.False);
            Assert.That(walk.NavigationSpeedScale, Is.EqualTo(1));
            Assert.That(fly.HasManualInput);
            Assert.That(fly.NavigationSpeedScale, Is.EqualTo(.25f));
            input.enabled = false;
            Assert.That(fly.HasManualInput, Is.False);
            Assert.That(fly.NavigationSpeedScale, Is.EqualTo(1));
        }
    }
}
