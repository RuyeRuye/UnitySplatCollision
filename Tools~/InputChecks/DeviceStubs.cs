// Only the device-reading source is under test. These doubles are not Unity runtime/device validation.
using System.Collections.Generic;

namespace UnityEngine
{
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 zero => default;
        public static Vector2 operator *(Vector2 v, float f) => new Vector2(v.x * f, v.y * f);
    }

    public enum KeyCode { W, A, S, D, UpArrow, DownArrow, LeftArrow, RightArrow, E, Q, Space, LeftShift, RightShift, LeftControl, RightControl, Escape }

    public static class Input
    {
        public static readonly HashSet<KeyCode> Keys = new HashSet<KeyCode>();
        public static int Calls;
        public static bool mousePresent = true, Pressed = true, Held = true, Released;
        public static Vector2 mousePosition = new Vector2(80, 90);
        public static bool GetKey(KeyCode key) { Calls++; return Keys.Contains(key); }
        public static bool GetKeyDown(KeyCode key) => GetKey(key);
        public static float GetAxisRaw(string axis) { Calls++; return axis == "Mouse X" ? .2f : -.3f; }
        public static bool GetMouseButtonDown(int button) { Calls++; return Pressed; }
        public static bool GetMouseButton(int button) { Calls++; return Held; }
        public static bool GetMouseButtonUp(int button) { Calls++; return Released; }
    }
}

namespace UnityEngine.InputSystem
{
    public sealed class Button
    {
        public bool isPressed, wasPressedThisFrame, wasReleasedThisFrame;
    }

    public sealed class VectorControl
    {
        public UnityEngine.Vector2 Value;
        public UnityEngine.Vector2 ReadValue() => Value;
    }

    public sealed class Keyboard
    {
        public static Keyboard current = new Keyboard();
        public Button wKey = new Button(), aKey = new Button(), sKey = new Button(), dKey = new Button();
        public Button upArrowKey = new Button(), downArrowKey = new Button(), leftArrowKey = new Button(), rightArrowKey = new Button();
        public Button eKey = new Button(), qKey = new Button(), spaceKey = new Button(), escapeKey = new Button();
        public Button leftShiftKey = new Button(), rightShiftKey = new Button(), leftCtrlKey = new Button(), rightCtrlKey = new Button();
    }

    public sealed class Mouse
    {
        public static Mouse current = new Mouse();
        public VectorControl position = new VectorControl(), delta = new VectorControl();
        public Button leftButton = new Button();
    }
}
