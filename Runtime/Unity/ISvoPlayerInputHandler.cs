using UnityEngine;

namespace SplatCollision
{
    /// <summary>Device-independent held input intent. Axes are controls, not world-space directions or displacements.</summary>
    public readonly struct SvoPlayerInputState
    {
        /// <summary>Planar control axes: horizontal/right and vertical/forward.</summary>
        public readonly Vector2 Move;
        /// <summary>Separate lift axis, interpreted only by movement handlers that support it.</summary>
        public readonly float Vertical;
        /// <summary>Held jump intent and fast/slow modifiers; each handler owns its mode-specific meaning.</summary>
        public readonly bool JumpHeld, Fast, Slow;

        /// <summary>Creates device-independent held control intent, not a motor displacement.</summary>
        /// <param name="move">Finite planar control axes.</param>
        /// <param name="vertical">Finite lift axis, independent of forward movement.</param>
        /// <param name="jumpHeld">Held jump intent, ignored by the default Fly handler.</param>
        /// <param name="fast">Fast mode; takes precedence if slow is also true.</param>
        /// <param name="slow">Slow mode; scaling is controller-specific.</param>
        public SvoPlayerInputState(Vector2 move, float vertical = 0, bool jumpHeld = false, bool fast = false, bool slow = false)
        {
            Move = move;
            Vertical = vertical;
            JumpHeld = jumpHeld;
            Fast = fast;
            Slow = slow;
        }
    }

    /// <summary>Optional host input, such as a screen joystick. Does not write to controllers directly.</summary>
    public interface ISvoPlayerInputSource
    {
        /// <summary>Return true to supply this frame's movement state instead of the keyboard.</summary>
        bool TryReadMovement(out SvoPlayerInputState input);

        /// <summary>Discard held controls and pending presses; require a fresh press after a reset.</summary>
        void ResetInput();
    }

    /// <summary>One target's interpretation of player commands. Never reads devices or owns controller ticking.</summary>
    /// <remarks>Created once per binding. Clear must clear held commands and restore its input speed modifier without querying geometry.</remarks>
    public interface ISvoPlayerInputHandler
    {
        /// <summary>Injects this frame of held semantic commands into the bound controller, without ticking it.</summary>
        void ApplyMovement(in SvoPlayerInputState input);

        /// <summary>Consumed-once look in degrees, after pointer-mode and sensitivity handling.</summary>
        void ApplyLook(Vector2 degrees);

        /// <summary>Clears held/transient commands and restores the input multiplier without querying collisions.</summary>
        void Clear();
    }

    internal sealed class SvoWalkPlayerInputHandler : ISvoPlayerInputHandler
    {
        readonly SvoCharacterController controller;

        internal SvoWalkPlayerInputHandler(SvoCharacterController controller) => this.controller = controller;

        public void ApplyMovement(in SvoPlayerInputState input)
        {
            controller.SetMoveInput(input.Move);
            controller.SetJumpHeld(input.JumpHeld);
            controller.SetInputSpeedMultiplier(input.Fast ? 2 : input.Slow ? .5f : 1);
        }

        public void ApplyLook(Vector2 degrees) => controller.AddLookDelta(degrees);

        public void Clear()
        {
            if (controller == null)
                return;

            controller.ClearInput();
            controller.SetInputSpeedMultiplier(1);
        }
    }

    internal sealed class SvoFlyPlayerInputHandler : ISvoPlayerInputHandler
    {
        readonly SvoFlyController controller;

        internal SvoFlyPlayerInputHandler(SvoFlyController controller) => this.controller = controller;

        public void ApplyMovement(in SvoPlayerInputState input)
        {
            controller.SetMoveInput(new Vector3(input.Move.x, input.Vertical, input.Move.y));
            controller.SetInputSpeedMultiplier(input.Fast ? 4 : input.Slow ? .25f : 1);
        }

        public void ApplyLook(Vector2 degrees) => controller.AddLookDelta(degrees);

        public void Clear()
        {
            if (controller == null)
                return;

            controller.ClearInput();
            controller.SetInputSpeedMultiplier(1);
        }
    }
}
