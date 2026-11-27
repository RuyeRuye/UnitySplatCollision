#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SplatCollision
{
    /// <summary>Mouse interaction state, independent of Walk/Fly locomotion.</summary>
    public enum SvoInteractionMode
    {
        /// <summary>Free cursor with drag-to-look and click navigation.</summary>
        Browse,

        /// <summary>Explicit cursor lock with relative mouse look.</summary>
        FirstPerson,
    }

    /// <summary>Optional Input System adapter for Browse/FirstPerson and active Walk/Fly input.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-100)]
    public sealed class SvoPlayerInput : MonoBehaviour
    {
        [SerializeField] SvoCharacterController character;
        [SerializeField] SvoClickToMove clickToMove;
        [SerializeField] SvoFlyController fly;
        [SerializeField] SvoClickToFly clickToFly;
        [SerializeField] SvoRoamingController roaming;

        bool Flying => roaming != null ? roaming.Mode == SvoRoamingMode.Fly : fly != null && fly.isActiveAndEnabled;

        ISvoRoamingController Active => roaming != null ? roaming.ActiveController : Flying ? (ISvoRoamingController)fly : character;

        ISvoNavigation Navigation => roaming != null ? roaming.ActiveNavigation : Flying ? (ISvoNavigation)clickToFly : clickToMove;

        [SerializeField] Camera viewCamera;
        [SerializeField] SvoInteractionMode mode = SvoInteractionMode.Browse;
        [SerializeField] bool invertY;
        Vector2 pressPosition;
        bool tracking, dragged, suspended, ownsCursor, pendingLock;
        float unlockedAt = -10;

        /// <summary>Host UI callback to suppress pointer navigation; package has no UI dependency.</summary>
        public Func<bool> IsPointerBlocked;

        /// <summary>Current interaction mode; not the locomotion mode.</summary>
        public SvoInteractionMode Mode => mode;

        /// <summary>Binds source and scene collaborators; resets input/lifecycle state for the next update.</summary>
        public void Configure(SvoCharacterController controller, SvoClickToMove click, Camera camera)
        {
            character = controller;
            clickToMove = click;
            viewCamera = camera;

            FillMissingReferences();
        }

        void Reset() => FillMissingReferences();

        void OnValidate() => FillMissingReferences();

        void FillMissingReferences()
        {
            if (character == null) character = GetComponent<SvoCharacterController>();
            if (fly == null) fly = GetComponent<SvoFlyController>();
            if (clickToMove == null) clickToMove = GetComponent<SvoClickToMove>();
            if (clickToFly == null) clickToFly = GetComponent<SvoClickToFly>();
            if (roaming == null) roaming = GetComponent<SvoRoamingController>();
            var eye = roaming != null ? roaming.EyeTransform : character != null ? character.EyeTransform : fly != null ? fly.EyeTransform : null;
            if (viewCamera == null && eye != null) viewCamera = eye.GetComponent<Camera>();
        }

        void OnEnable()
        {
            FillMissingReferences();
#if UNITY_WEBGL && !UNITY_EDITOR
            UnityEngine.WebGLInput.stickyCursorLock=false;
#endif
            if (mode == SvoInteractionMode.FirstPerson)
                pendingLock = true;
        }

        void OnDisable()
        {
            ResetInput();
            UnlockCursor();
        }

        /// <summary>Changes mouse mode, clears input/targets and requests/releases cursor lock.</summary>
        public void SetMode(SvoInteractionMode value)
        {
            mode = value;

            ResetInput();
            CancelNavigation();
            if (value == SvoInteractionMode.Browse)
                UnlockCursor();
            else
                RequestLock();
        }

        /// <summary>Pauses both locomotion modes for UI and releases cursor lock when active.</summary>
        public void SetUiMode(bool active)
        {
            suspended = active;

            ResetInput();
            Pause(active);
            if (active)
            {
                CancelNavigation();
                UnlockCursor();
            }
        }

        /// <summary>Clears UI suspension and restores input for the active locomotion mode.</summary>
        public void ResumeNavigation()
        {
            suspended = false;

            ResetInput();
            Pause(false);
            if (mode == SvoInteractionMode.FirstPerson)
                RequestLock();
        }

        /// <summary>Releases owned cursor lock and starts the relock cooldown.</summary>
        public void UnlockCursor()
        {
            pendingLock = false;
            if (ownsCursor)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                unlockedAt = Time.unscaledTime;
            }
            ownsCursor = false;
        }

        void RequestLock()
        {
            if (suspended || !Application.isFocused)
                return;
            if (Time.unscaledTime - unlockedAt < 1.5f)
            {
                pendingLock = true;
                return;
            }
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
            ownsCursor = true;
            pendingLock = false;
        }

        void ResetInput()
        {
            tracking = dragged = pendingLock = false;
            if (roaming != null)
            {
                var active = roaming.ActiveController;
                active?.ClearInput();
                active?.SetInputSpeedMultiplier(1);
                return;
            }
            if (fly != null)
            {
                fly.ClearInput();
                fly.SetInputSpeedMultiplier(1);
            }
            if (character != null)
            {
                character.ClearInput();
                character.SetInputSpeedMultiplier(1);
            }
        }

        void Pause(bool value)
        {
            if (roaming != null)
                roaming.SetPaused(value);
            else
            {
                if (character != null)
                    character.SetPaused(value);
                if (fly != null)
                    fly.SetPaused(value);
            }
        }

        void CancelNavigation()
        {
            if (roaming != null)
            {
                roaming.CancelNavigation();
                return;
            }
            if (clickToMove != null)
                clickToMove.Cancel();
            if (clickToFly != null)
                clickToFly.Cancel();
        }

        void ClearMovement()
        {
            if (roaming != null)
            {
                roaming.ActiveController?.ClearInput();
                return;
            }
            if (character != null)
                character.ClearInput();
            if (fly != null)
                fly.ClearInput();
        }

        void Look(Vector2 value) => Active?.AddLookDelta(value);

        void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                ResetInput();
                UnlockCursor();
            }
        }

        void Update()
        {
            var active = Active;
            if (active == null || suspended || !Application.isFocused)
            {
                ResetInput();
                return;
            }
            bool blocked = IsPointerBlocked?.Invoke() ?? false;
            var keyboard = Keyboard.current;
            var mouse = Mouse.current;
            if (keyboard != null && keyboard.escapeKey.wasPressedThisFrame)
            {
                SetMode(SvoInteractionMode.Browse);
                return;
            }
            if (mode == SvoInteractionMode.FirstPerson && ownsCursor && Cursor.lockState != CursorLockMode.Locked)
            {
                ownsCursor = false;
                pendingLock = false;
                unlockedAt = Time.unscaledTime;
                ResetInput();
            }
            if (mode == SvoInteractionMode.FirstPerson && Cursor.lockState != CursorLockMode.Locked)
            {
                ClearMovement();
                if (!blocked && mouse != null && mouse.leftButton.wasPressedThisFrame)
                    RequestLock();
                if (pendingLock && Time.unscaledTime - unlockedAt >= 1.5f)
                    RequestLock();
                return;
            }
            Vector2 axes = Vector2.zero;
            bool jump = false;
            float vertical = 0, speed = 1;
            if (keyboard != null)
            {
                axes.x = (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed ? 1 : 0) - (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed ? 1 : 0);
                axes.y = (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed ? 1 : 0) - (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed ? 1 : 0);
                jump = keyboard.spaceKey.isPressed;
                vertical = (keyboard.eKey.isPressed ? 1 : 0) - (keyboard.qKey.isPressed ? 1 : 0);
                speed = keyboard.leftShiftKey.isPressed || keyboard.rightShiftKey.isPressed ? (Flying ? 4 : 2) : keyboard.leftCtrlKey.isPressed || keyboard.rightCtrlKey.isPressed ? (Flying ? .25f : .5f) : 1;
            }
            if (active is SvoFlyController flying)
                flying.SetMoveInput(new Vector3(axes.x, vertical, axes.y));
            else if (active is SvoCharacterController walking)
            {
                walking.SetMoveInput(axes);
                walking.SetJumpHeld(jump);
            }
            active.SetInputSpeedMultiplier(speed);
            if (mouse == null)
                return;
            Vector2 position = mouse.position.ReadValue(), delta = mouse.delta.ReadValue();
            if (mode == SvoInteractionMode.FirstPerson)
            {
                Look(new Vector2(delta.x, delta.y * (invertY ? -1 : 1)) * .5f);
                return;
            }
            if (mouse.leftButton.wasPressedThisFrame)
            {
                tracking = !blocked;
                dragged = false;
                pressPosition = position;
            }
            if (tracking && mouse.leftButton.isPressed)
            {
                dragged |= (position - pressPosition).sqrMagnitude > 16;
                if (dragged)
                    Look(new Vector2(delta.x, delta.y * (invertY ? -1 : 1)) * .5f);
            }
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                if (tracking && !dragged && !blocked && viewCamera != null)
                {
                    Navigation?.TryNavigateFromScreen(viewCamera, position);
                }
                tracking = false;
            }
        }
    }
}
#endif
