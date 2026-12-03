using UnityEngine;
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SplatCollision
{
    public sealed partial class SvoPlayerInput
    {
        // Normalize device APIs once. The interaction state machine never reads either backend directly.
        internal struct InputFrame
        {
            internal Vector2 Move, Pointer, Look;
            internal float Vertical;
            internal bool Jump, Fast, Slow, Escape, HasPointer, Pressed, Held, Released;
        }

        internal static InputFrame ReadInput()
        {
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            // Both deliberately chooses exactly one backend, even when no new-system device is connected.
            return ReadNewInput();
#elif ENABLE_LEGACY_INPUT_MANAGER
            return ReadLegacyInput();
#else
            return default;
#endif
        }

#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
        static InputFrame ReadNewInput()
        {
            var frame = new InputFrame();
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                frame.Move = new Vector2(
                    (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1 : 0),
                    (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1 : 0));
                frame.Jump = keyboard.spaceKey.isPressed;
                frame.Vertical = (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
                frame.Fast = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed;
                frame.Slow = keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed;
                frame.Escape = keyboard.escapeKey.wasPressedThisFrame;
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                frame.HasPointer = true;
                frame.Pointer = mouse.position.ReadValue();
                frame.Look = mouse.delta.ReadValue();
                frame.Pressed = mouse.leftButton.wasPressedThisFrame;
                frame.Held = mouse.leftButton.isPressed;
                frame.Released = mouse.leftButton.wasReleasedThisFrame;
            }
            return frame;
        }
#endif

#if ENABLE_LEGACY_INPUT_MANAGER
        static InputFrame ReadLegacyInput()
        {
            return new InputFrame
            {
                Move = new Vector2(
                    (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0) - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0),
                    (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0) - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0)),
                Jump = Input.GetKey(KeyCode.Space),
                Vertical = (Input.GetKey(KeyCode.E) ? 1 : 0) - (Input.GetKey(KeyCode.Q) ? 1 : 0),
                Fast = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
                Slow = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl),
                Escape = Input.GetKeyDown(KeyCode.Escape),
                HasPointer = Input.mousePresent,
                Pointer = Input.mousePosition,
                // Standard legacy Mouse X/Y axes use sensitivity .1; normalize to pixel-like look deltas.
                Look = Input.mousePresent ? new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10 : Vector2.zero,
                Pressed = Input.GetMouseButtonDown(0),
                Held = Input.GetMouseButton(0),
                Released = Input.GetMouseButtonUp(0)
            };
        }
#endif
    }
}
