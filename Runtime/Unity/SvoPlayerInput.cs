using System;
using System.Collections.Generic;
using UnityEngine;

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

    /// <summary>New/legacy input adapter for Browse/FirstPerson and active Walk/Fly input.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-100)]
    public sealed partial class SvoPlayerInput : MonoBehaviour
    {
        [SerializeField, Tooltip("Standalone ISvoRoamingController target; ignored while Roaming is assigned.")]
        MonoBehaviour controller;
        [SerializeField] SvoClickNavigation clickNavigation;
        [SerializeField] SvoRoamingController roaming;
        readonly Dictionary<Type, Func<ISvoRoamingController, ISvoPlayerInputHandler>> handlers =
            new Dictionary<Type, Func<ISvoRoamingController, ISvoPlayerInputHandler>>();
        ISvoRoamingController bound;
        MonoBehaviour boundComponent;
        ISvoPlayerInputHandler handler;

        ISvoRoamingController Active
        {
            get
            {
                var target = roaming != null ? roaming.ActiveController : controller as ISvoRoamingController;
                return target is MonoBehaviour component && component != null && component.isActiveAndEnabled ? target : null;
            }
        }

        /// <summary>Binding diagnostic. Custom targets require an explicitly registered handler.</summary>
        public string LastError { get; private set; }

        ISvoNavigation Navigation => roaming != null ? roaming.ActiveNavigation : clickNavigation;

        [SerializeField] Camera viewCamera;
        [SerializeField] SvoInteractionMode mode = SvoInteractionMode.Browse;
        [SerializeField] bool invertY;
        Vector2 pressPosition;
        bool tracking, dragged, suspended, ownsCursor, pendingLock, applicationPaused;
        float unlockedAt = -10;

        ISvoPlayerInputSource movementSource;

        /// <summary>Legacy host UI callback for the mouse pointer.</summary>
        public Func<bool> IsPointerBlocked;

        /// <summary>Host UI hit test at a Unity screen position for mouse and touch.</summary>
        public Func<Vector2, bool> IsPointerBlockedAt;

        /// <summary>Assigns one optional movement source; null restores keyboard-only movement.</summary>
        public void SetMovementSource(ISvoPlayerInputSource source)
        {
            if (ReferenceEquals(movementSource, source))
                return;

            movementSource?.ResetInput();
            movementSource = source;
            movementSource?.ResetInput();
            ClearMovement();
        }

        /// <summary>Current interaction mode; not the locomotion mode.</summary>
        public SvoInteractionMode Mode => mode;

        /// <summary>Binds source and scene collaborators; resets input/lifecycle state for the next update.</summary>
        public void Configure(ISvoRoamingController target, SvoClickNavigation click, Camera camera)
        {
            if (target != null && !(target is MonoBehaviour))
                throw new ArgumentException("Input targets must be MonoBehaviour components.", nameof(target));
            ResetInput();
            ReleaseBinding();
            controller = target as MonoBehaviour;
            clickNavigation = click;
            viewCamera = camera;

            FillMissingReferences();
        }

        /// <summary>Registers an exact controller type on this adapter, not globally. Resolved only when binding.</summary>
        /// <remarks>Replacing a registration clears the old handler. No reflection discovery or input broadcast is performed.</remarks>
        public void RegisterHandler<T>(Func<T, ISvoPlayerInputHandler> factory) where T : MonoBehaviour, ISvoRoamingController
        {
            if (factory == null)
                throw new ArgumentNullException(nameof(factory));

            handlers[typeof(T)] = target => factory((T)target);
            ReleaseBinding();
        }

        void Reset()
        {
            MonoBehaviour candidate = null;
            foreach (var component in GetComponents<MonoBehaviour>())
            {
                if (!(component is ISvoRoamingController))
                    continue;
                if (candidate != null)
                {
                    candidate = null;
                    break;
                }
                candidate = component;
            }
            controller = candidate;
            FillMissingReferences();
        }

        void FillMissingReferences()
        {
            if (clickNavigation == null)
                clickNavigation = GetComponent<SvoClickNavigation>();
            if (roaming == null)
                roaming = GetComponent<SvoRoamingController>();
            var driven = Active?.DrivenTransform;
            if (viewCamera == null && driven != null)
                viewCamera = driven.GetComponent<Camera>();
        }

        void OnEnable()
        {
            FillMissingReferences();
            EnableTouchInput();
#if UNITY_WEBGL && !UNITY_EDITOR && ((SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM) || ENABLE_LEGACY_INPUT_MANAGER)
            UnityEngine.WebGLInput.stickyCursorLock = false;
#endif
            if (mode == SvoInteractionMode.FirstPerson)
                pendingLock = true;
        }

        void OnDisable()
        {
            ResetInput();
            DisableTouchInput();
            ReleaseBinding();
            UnlockCursor();
            suppressMouseUntilUp = false;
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
            if (suspended || applicationPaused || !Application.isFocused)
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

        void ReleaseBinding()
        {
            if (bound != null)
            {
                if (boundComponent != null)
                    handler?.Clear();
                movementSource?.ResetInput();
                tracking = dragged = false;
                touchId = null;
            }
            handler = null;
            bound = null;
            boundComponent = null;
        }

        void RefreshBinding()
        {
            var target = Active;
            if (ReferenceEquals(bound, target) && (target == null || boundComponent != null))
                return;

            ReleaseBinding();
            LastError = null;
            bound = target;
            boundComponent = target as MonoBehaviour;
            if (boundComponent == null)
                return;
            if (handlers.TryGetValue(target.GetType(), out var factory))
                handler = factory(target);
            else if (target is SvoCharacterController walk)
                handler = new SvoWalkPlayerInputHandler(walk);
            else if (target is SvoFlyController fly)
                handler = new SvoFlyPlayerInputHandler(fly);
            if (handler == null)
                LastError = "No player input handler for " + target.GetType().Name + ". RegisterHandler<T> explicitly.";
        }

        void ResetInput()
        {
            tracking = dragged = pendingLock = false;
            touchId = null;
            movementSource?.ResetInput();
            ClearMovement();
        }

        void Pause(bool value)
        {
            if (roaming != null)
                roaming.SetPaused(value);
            else
                Active?.SetPaused(value);
        }

        void CancelNavigation()
        {
            if (roaming != null)
            {
                roaming.CancelNavigation();
                return;
            }
            if (clickNavigation != null)
                clickNavigation.Cancel();
        }

        void ClearMovement()
        {
            RefreshBinding();
            if (boundComponent != null)
                handler?.Clear();
        }

        internal void ApplyMovement(in SvoPlayerInputState input)
        {
            RefreshBinding();
            if (boundComponent != null && !bound.IsPaused && !suspended)
                handler?.ApplyMovement(input);
        }

        internal SvoPlayerInputState ReadMovement(in InputFrame input)
        {
            if (movementSource != null && movementSource.TryReadMovement(out var supplied) &&
                SvoCoordinateMapping.Finite(supplied.Move.x) && SvoCoordinateMapping.Finite(supplied.Move.y) &&
                SvoCoordinateMapping.Finite(supplied.Vertical))
                return supplied;

            return new SvoPlayerInputState(input.Move, input.Vertical, input.Jump, input.Fast, input.Slow);
        }

        void Look(Vector2 value) => handler?.ApplyLook(value);

        void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                ResetInput();
                UnlockCursor();
            }
        }

        void OnApplicationPause(bool paused)
        {
            applicationPaused = paused;
            if (paused)
                OnApplicationFocus(false);
        }

        bool IsMouseBlocked(Vector2 position) =>
            IsPointerBlockedAt?.Invoke(position) == true || IsPointerBlocked?.Invoke() == true;

        void Update()
        {
            RefreshBinding();
            var active = Active;
            if (active == null || handler == null || active.IsPaused || suspended || applicationPaused || !Application.isFocused)
            {
                ResetInput();
                return;
            }
            var input = ReadInput();
            if (input.Escape)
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
                if (input.HasPointer && input.Pressed && !IsMouseBlocked(input.Pointer))
                    RequestLock();
                if (pendingLock && Time.unscaledTime - unlockedAt >= 1.5f)
                    RequestLock();
                return;
            }
            ApplyMovement(ReadMovement(input));

            // A touch can also produce a mouse press. Suppress that gesture through its release.
            if (mode == SvoInteractionMode.Browse && ProcessTouches())
            {
                tracking = dragged = false;
                suppressMouseUntilUp = input.Held || input.Pressed;
                return;
            }
            if (suppressMouseUntilUp)
            {
                suppressMouseUntilUp = input.Held;
                return;
            }
            if (!input.HasPointer)
            {
                tracking = dragged = false;
                return;
            }
            Vector2 position = input.Pointer, delta = input.Look;
            if (mode == SvoInteractionMode.FirstPerson)
            {
                Look(new Vector2(delta.x, delta.y * (invertY ? -1 : 1)) * .5f);
                return;
            }
            if (input.Pressed)
            {
                tracking = !IsMouseBlocked(position);
                dragged = false;
                pressPosition = position;
            }
            if (tracking && input.Held)
            {
                dragged |= (position - pressPosition).sqrMagnitude > 16;
                if (dragged)
                    Look(new Vector2(delta.x, delta.y * (invertY ? -1 : 1)) * .5f);
            }
            if (input.Released)
            {
                if (tracking && !dragged && viewCamera != null && !IsMouseBlocked(position))
                {
                    Navigation?.TryNavigateFromScreen(viewCamera, position);
                }
                tracking = false;
            }
        }
    }
}
