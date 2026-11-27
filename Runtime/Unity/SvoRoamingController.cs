using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Locomotion mode; independent of Browse/FirstPerson mouse interaction.</summary>
    public enum SvoRoamingMode
    {
        /// <summary>Grounded capsule locomotion.</summary>
        Walk,

        /// <summary>Three-dimensional camera-sphere locomotion.</summary>
        Fly,
    }

    /// <summary>Coordinates one eye writer across Walk/Fly, preserving world pose and cancelling residual input/targets.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-120)]
    public sealed class SvoRoamingController : MonoBehaviour
    {
        [SerializeField] SvoCharacterController walk;
        [SerializeField] SvoFlyController fly;
        [SerializeField] SvoClickToMove clickToMove;
        [SerializeField] SvoClickToFly clickToFly;
        [SerializeField] SvoRoamingMode mode = SvoRoamingMode.Walk;
        bool paused, applied;
        SvoRoamingMode appliedMode;
        ISvoRoamingController active;
        ISvoNavigation navigation;
        readonly SvoSpawnState spawn = new SvoSpawnState();

        /// <summary>Applied locomotion mode; Inspector edits are reconciled before input on Update.</summary>
        public SvoRoamingMode Mode => applied ? appliedMode : mode;

        /// <summary>Current successfully selected controller, or null before a valid selection.</summary>
        public ISvoRoamingController ActiveController => active;

        /// <summary>Optional navigation for the applied mode.</summary>
        public ISvoNavigation ActiveNavigation => navigation;

        /// <summary>Active eye transform.</summary>
        public Transform EyeTransform => active != null ? active.EyeTransform : transform;

        /// <summary>Whether both locomotion controllers are paused.</summary>
        public bool IsPaused => paused;

        /// <summary>Whether the shared spawn belongs to the active source.</summary>
        public bool HasSpawn => active != null && spawn.Has(active.CollisionSource);

        /// <summary>Raised once after a successful mode change, not an idempotent request.</summary>
        public event Action<SvoRoamingMode> ModeChanged;

        /// <summary>Binds both controllers and optional click sources; missing local references are filled.</summary>
        public void Configure(SvoCharacterController walking, SvoFlyController flying, SvoClickToMove walkingClick = null, SvoClickToFly flyingClick = null)
        {
            CancelNavigation();
            walk = walking; fly = flying; clickToMove = walkingClick; clickToFly = flyingClick;

            FillMissingReferences();
            ApplyRequested();
        }

        void FillMissingReferences()
        {
            if (walk == null) walk = GetComponent<SvoCharacterController>();
            if (fly == null) fly = GetComponent<SvoFlyController>();
            if (clickToMove == null) clickToMove = GetComponent<SvoClickToMove>();
            if (clickToFly == null) clickToFly = GetComponent<SvoClickToFly>();
        }

        void Reset() => FillMissingReferences();

        void OnValidate() { /* Serialized requests are applied on the main-thread Update, never here. */ }

        void Awake() { FillMissingReferences(); ApplyRequested(); }

        void Update() => ApplyRequested();

        void LateUpdate()
        {
            if (!spawn.IsCaptured && active != null && active.IsInitialized) spawn.Capture(active);
        }

        bool ApplyRequested()
        {
            var requested = mode;
            ISvoRoamingController next = requested == SvoRoamingMode.Walk ? (ISvoRoamingController)walk : requested == SvoRoamingMode.Fly ? fly : null;
            var behaviour = next as Behaviour;
            if (behaviour == null || !behaviour.gameObject.activeInHierarchy)
            {
                if (applied) mode = appliedMode;
                return false;
            }
            ISvoNavigation nextNavigation = requested == SvoRoamingMode.Fly ? (ISvoNavigation)clickToFly : clickToMove;
            if (applied && requested == appliedMode && ReferenceEquals(next, active) && ReferenceEquals(nextNavigation, navigation)) return true;
            var pose = new Pose(EyeTransform.position, EyeTransform.rotation);
            if (!SvoControllerBinding.Valid(pose)) { if (applied) mode = appliedMode; return false; }
            bool switching = applied;
            bool notify = applied && requested != appliedMode;
            if (!spawn.IsCaptured && active != null && active.IsInitialized) spawn.Capture(active);

            CancelNavigation();
            if (active != null)
            {
                active.ClearInput();
                if (active is Behaviour old) old.enabled = false;
            }
            if (walk != null) { walk.enabled = requested == SvoRoamingMode.Walk; walk.ClearInput(); walk.SetPaused(paused); }
            if (fly != null) { fly.enabled = requested == SvoRoamingMode.Fly; fly.ClearInput(); fly.SetPaused(paused); }
            if (clickToMove != null) clickToMove.enabled = requested == SvoRoamingMode.Walk;
            if (clickToFly != null) clickToFly.enabled = requested == SvoRoamingMode.Fly;
            active = next;
            navigation = nextNavigation;
            appliedMode = requested; applied = true;
            if (switching)
            {
                if (requested == SvoRoamingMode.Fly) fly.EnterMode(pose); else walk.EnterMode(pose);
            }
            if (notify) ModeChanged?.Invoke(appliedMode);
            return true;
        }

        /// <summary>Changes locomotion without moving the eye or requesting a cursor lock.</summary>
        public bool TrySetMode(SvoRoamingMode value)
        {
            mode = value;
            return ApplyRequested();
        }

        /// <summary>Cancels both click sources, including the inactive mode.</summary>
        public void CancelNavigation()
        {
            if (clickToMove != null) clickToMove.Cancel();
            if (clickToFly != null) clickToFly.Cancel();
        }

        /// <summary>Applies UI pause to both modes; repeating the same state does not reset motion.</summary>
        public void SetPaused(bool value)
        {
            if (paused == value) return;
            paused = value;

            CancelNavigation();
            if (walk != null) walk.SetPaused(value);
            if (fly != null) fly.SetPaused(value);
        }

        /// <summary>Teleports through the active backend. Failure leaves targets and pose unchanged.</summary>
        public bool TryTeleport(Pose pose, bool adjustPosition = true)
        {
            if (active == null || !SvoControllerBinding.Valid(pose) || !active.TryInitialize()) return false;
            // Capture before the first POI teleport, even if it precedes the first automatic Tick/LateUpdate.
            if (!spawn.IsCaptured) spawn.Capture(active);
            if (!active.TryTeleport(pose, adjustPosition)) return false;

            CancelNavigation();
            return true;
        }

        /// <summary>Replaces the shared, source-relative spawn with the initialized active eye pose.</summary>
        public bool CaptureSpawn() => active != null && spawn.Capture(active);

        /// <summary>Restores the shared spawn in the active mode, preserving UI pause.</summary>
        public bool TryResetToSpawn(bool adjustPosition = false) => active != null && spawn.TryPose(active.CollisionSource, out var pose) && TryTeleport(pose, adjustPosition);

        /// <summary>Restores spawn, returning false when unavailable or invalid.</summary>
        public bool ResetToSpawn(bool adjustPosition = false) => TryResetToSpawn(adjustPosition);
    }
}
