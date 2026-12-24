#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace SplatCollision.Tests
{
    public sealed class SvoInputLifecycleTests
    {
        static void Invoke(SvoPlayerInput input, string method) => typeof(SvoPlayerInput).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(input, null);

        static SvoMotionFrame Frame(SvoCollider source)
        {
            var frame = source.GetComponent<SvoMotionFrame>();
            if (frame == null) frame = source.gameObject.AddComponent<SvoMotionFrame>();
            frame.Configure(source.Root, source.Mapping);
            return frame;
        }

        [Test]
        public void NewBackendCapturesDeviceStateWithoutDependingOnEditorFocus()
        {
            var previousKeyboard = Keyboard.current;
            var previousMouse = Mouse.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.D, Key.E, Key.Space, Key.LeftShift, Key.Escape));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(80, 90), delta = new Vector2(2, -3), buttons = 1 });
                InputSystem.Update();
                var input = SvoPlayerInput.ReadInput();
                Assert.That(input.Move, Is.EqualTo(Vector2.one));
                Assert.That(input.Vertical, Is.EqualTo(1));
                Assert.That(input.Jump && input.Fast && input.Escape && input.HasPointer && input.Pressed && input.Held);
                Assert.That(input.Pointer, Is.EqualTo(new Vector2(80, 90)));
                Assert.That(input.Look, Is.EqualTo(new Vector2(2, -3)));

                InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                InputSystem.QueueStateEvent(mouse, new MouseState());
                InputSystem.Update();
                input = SvoPlayerInput.ReadInput();
                Assert.That(input.Move, Is.EqualTo(Vector2.zero));
                Assert.That(input.Released && !input.Held && !input.Jump && !input.Fast);
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keyboard);
                if (previousKeyboard != null && previousKeyboard.added) previousKeyboard.MakeCurrent();
                if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
            }
        }

        [Test]
        public void NewBackendTracksQueuedTouchAndReleasesCancelledContact()
        {
            var owner = new GameObject("touch input probe");
            var device = InputSystem.AddDevice<Touchscreen>();
            try
            {
                var input = owner.AddComponent<SvoPlayerInput>();
                int starts = 0;
                input.IsPointerBlockedAt = position =>
                {
                    Assert.That(position, Is.EqualTo(new Vector2(100, 200)));
                    starts++;
                    return false;
                };

                foreach (var phase in new[] { UnityEngine.InputSystem.TouchPhase.Began, UnityEngine.InputSystem.TouchPhase.Canceled,
                    UnityEngine.InputSystem.TouchPhase.Began })
                {
                    InputSystem.QueueStateEvent(device, new TouchState { touchId = 42, phase = phase, position = new Vector2(100, 200) });
                    InputSystem.Update();
                    Assert.That(input.ProcessTouches(), Is.True);
                }
                Assert.That(starts, Is.EqualTo(2));
            }
            finally
            {
                InputSystem.RemoveDevice(device);
                Object.DestroyImmediate(owner);
            }
        }

        [UnityTest]
        public IEnumerator RemoteCoordinatorOwnsMovementResetAndNavigation()
        {
            var owner = new GameObject("remote input controllers");
            var adapter = new GameObject("separate input adapter");
            var previous = Keyboard.current;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                var source = owner.AddComponent<SvoCollider>();
                Assert.That(source.Load(SvoCollisionData.TakeOwnership(new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2), new byte[12])), Is.True, source.LastError);
                owner.transform.position = new Vector3(2, 2, -2);
                var walk = owner.AddComponent<SvoCharacterController>(); walk.Configure(Frame(source)); walk.UpdateAutomatically = false;
                var fly = owner.AddComponent<SvoFlyController>(); fly.Configure(Frame(source)); fly.UpdateAutomatically = false;
                var walkClick = owner.AddComponent<SvoClickNavigation>(); walkClick.Configure(walk);
                var modes = owner.AddComponent<SvoRoamingController>(); modes.Configure(walk, fly, walkClick);
                var input = adapter.AddComponent<SvoPlayerInput>();
                typeof(SvoPlayerInput).GetField("roaming", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(input, modes);
                InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.W, Key.LeftShift));
                InputSystem.Update();
                foreach (var mode in new[] { SvoRoamingMode.Walk, SvoRoamingMode.Fly })
                {
                    Assert.That(modes.TrySetMode(mode), Is.True);
                    Assert.That(modes.ActiveController.TryInitialize(), Is.True);
                    Invoke(input, "Update");
                    if (Application.isFocused)
                    {
                        Assert.That((mode == SvoRoamingMode.Walk ? walk.HasManualInput : fly.HasManualInput), Is.True);
                        Assert.That(modes.ActiveController.NavigationSpeedScale, Is.EqualTo(mode == SvoRoamingMode.Fly ? 4 : 2));
                    }
                    modes.ActiveController.SetInputSpeedMultiplier(3);
                    if (mode == SvoRoamingMode.Walk) walk.SetMoveInput(Vector2.one); else fly.SetMoveInput(Vector3.one);
                    Invoke(input, "ClearMovement");
                    Assert.That((mode == SvoRoamingMode.Walk ? walk.HasManualInput : fly.HasManualInput), Is.False);
                    Assert.That(modes.ActiveController.NavigationSpeedScale, Is.EqualTo(1));
                    Assert.That(modes.ActiveNavigation.TryNavigateTo(new Vector3(3, 2, -3), Vector3.up), Is.True);
                    input.SetUiMode(true);
                    Assert.That(modes.IsPaused, Is.True);
                    Assert.That(modes.ActiveNavigation.IsNavigating, Is.False);
                    Assert.That((mode == SvoRoamingMode.Walk ? walk.HasManualInput : fly.HasManualInput), Is.False);
                    input.ResumeNavigation();
                    Assert.That(modes.IsPaused, Is.False);
                }
                input.enabled = false;
                yield return null;
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                if (previous != null && previous.added) previous.MakeCurrent();
                Object.DestroyImmediate(adapter);
                Object.DestroyImmediate(owner);
            }
        }

        [UnityTest]
        public IEnumerator DisablingUnownedAdapterDoesNotReleaseAnotherCursorLock()
        {
            var owner = new GameObject("unowned cursor adapter");
            var oldLock = Cursor.lockState;
            bool oldVisible = Cursor.visible;
            try
            {
                var input = owner.AddComponent<SvoPlayerInput>();
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
                input.UnlockCursor();
                Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.Locked));
                Assert.That(Cursor.visible, Is.False);
                input.enabled = false;
                Assert.That(Cursor.lockState, Is.EqualTo(CursorLockMode.Locked));
                yield return null;
            }
            finally
            {
                Cursor.lockState = oldLock;
                Cursor.visible = oldVisible;
                Object.DestroyImmediate(owner);
            }
        }
    }
}
#endif
