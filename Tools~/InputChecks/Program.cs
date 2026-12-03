using System;
using SplatCollision;
using UnityEngine;
using UnityEngine.InputSystem;

static class Program
{
    static void Check(bool value, string message)
    {
        if (!value) throw new Exception(message);
    }

    static void Main()
    {
        Input.Keys.UnionWith(new[] { KeyCode.W, KeyCode.D, KeyCode.E, KeyCode.Space, KeyCode.LeftShift, KeyCode.Escape });
        var key = Keyboard.current;
        key.wKey.isPressed = key.dKey.isPressed = key.eKey.isPressed = key.spaceKey.isPressed = key.leftShiftKey.isPressed = key.escapeKey.wasPressedThisFrame = true;
        Mouse.current.position.Value = new Vector2(80, 90);
        Mouse.current.delta.Value = new Vector2(2, -3);
        Mouse.current.leftButton.isPressed = Mouse.current.leftButton.wasPressedThisFrame = true;
        var frame = SvoPlayerInput.ReadInput();
#if ENABLE_INPUT_SYSTEM || ENABLE_LEGACY_INPUT_MANAGER
        Check(frame.Move.x == 1 && frame.Move.y == 1 && frame.Vertical == 1, "Movement mapping");
        Check(frame.Jump && frame.Fast && frame.Escape && frame.HasPointer && frame.Pressed && frame.Held && !frame.Released, "Buttons");
        Check(frame.Pointer.x == 80 && frame.Pointer.y == 90 && Math.Abs(frame.Look.x - 2) < 1e-6 && Math.Abs(frame.Look.y + 3) < 1e-6, "Pointer/look normalization");
#endif
#if ENABLE_INPUT_SYSTEM
        Check(Input.Calls == 0, "Both must never poll legacy input");
        Keyboard.current = null;
        Mouse.current = null;
        frame = SvoPlayerInput.ReadInput();
        Check(!frame.HasPointer && frame.Move.x == 0 && !frame.Jump && Input.Calls == 0, "Device loss must not fallback to a second backend");
        Console.WriteLine("PASS new/Both priority, mappings, device loss, no legacy calls (device doubles).");
#elif ENABLE_LEGACY_INPUT_MANAGER
        Check(Input.Calls > 0, "Legacy branch was not exercised");
        Input.Keys.Clear();
        Input.Pressed = Input.Held = false;
        Input.Released = true;
        frame = SvoPlayerInput.ReadInput();
        Check(frame.Move.x == 0 && frame.Move.y == 0 && !frame.Jump && !frame.Fast && frame.Released && !frame.Held, "Release mapping");
        Input.Keys.Add(KeyCode.A); Input.Keys.Add(KeyCode.S); Input.Keys.Add(KeyCode.Q); Input.Keys.Add(KeyCode.RightControl);
        frame = SvoPlayerInput.ReadInput();
        Check(frame.Move.x == -1 && frame.Move.y == -1 && frame.Vertical == -1 && frame.Slow, "Negative axes and right modifier");
        Input.mousePresent = false;
        frame = SvoPlayerInput.ReadInput();
        Check(!frame.HasPointer && frame.Look.x == 0, "Missing mouse");
        Console.WriteLine("PASS legacy movement/look/buttons/releases/modifiers (device doubles).");
#else
        Check(!frame.HasPointer && frame.Move.x == 0 && frame.Move.y == 0 && Input.Calls == 0, "Backend-less build must be inert");
        Console.WriteLine("PASS no-backend inert input frame (device doubles).");
#endif
    }
}
