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

    /// <summary>Coordinates one driven object across Walk/Fly, preserving world pose and cancelling residual input/targets.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-120)]
    public sealed class SvoRoamingController : MonoBehaviour
    {
        [SerializeField] SvoCharacterController walk;
        [SerializeField] SvoFlyController fly;
        [SerializeField] SvoClickNavigation clickNavigation;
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

        /// <summary>The active controller's pose output, or this Transform before selection.</summary>
        public Transform DrivenTransform => active != null ? active.DrivenTransform : transform;

        /// <summary>Whether both locomotion controllers are paused.</summary>
        public bool IsPaused => paused;

        /// <summary>Whether the shared spawn belongs to the active driven object and motion frame.</summary>
        public bool HasSpawn => active != null && spawn.Has(SvoMotionBinding.Capture(active));

        /// <summary>Raised once after a successful mode change, not an idempotent request.</summary>
        public event Action<SvoRoamingMode> ModeChanged;

        /// <summary>Binds both controllers and an optional shared navigator; missing local references are filled.</summary>
        public void Configure(SvoCharacterController walking, SvoFlyController flying, SvoClickNavigation targetNavigation = null)
        {
            var oldWalk = walk;
            var oldFly = fly;
            var oldNavigation = clickNavigation;
            walk = walking;
            fly = flying;
            clickNavigation = targetNavigation;

            FillMissingReferences();
            if (!ApplyRequested() && applied)
            {
                walk = oldWalk;
                fly = oldFly;
                clickNavigation = oldNavigation;
            }
        }

        void FillMissingReferences()
        {
            if (walk == null)
                walk = GetComponent<SvoCharacterController>();
            if (fly == null)
                fly = GetComponent<SvoFlyController>();
            if (clickNavigation == null)
                clickNavigation = GetComponent<SvoClickNavigation>();
        }

        void Reset() => FillMissingReferences();

        void OnValidate()
        { /* Serialized requests are applied on the main-thread Update, never here. */
        }

        void Awake()
        {
            FillMissingReferences();
            ApplyRequested();
        }

        void Update() => ApplyRequested();

        void LateUpdate()
        {
            if (active != null && active.IsInitialized && !HasSpawn)
                spawn.Capture(active);
        }

        bool ApplyRequested()
        {
            var requested = mode;
            ISvoRoamingController next = requested == SvoRoamingMode.Walk ? (ISvoRoamingController)walk : requested == SvoRoamingMode.Fly ? fly : null;
            var behaviour = next as Behaviour;
            if (behaviour == null || !behaviour.gameObject.activeInHierarchy)
            {
                if (applied)
                    mode = appliedMode;
                return false;
            }
            ISvoNavigation nextNavigation = clickNavigation;
            if (applied && requested == appliedMode && ReferenceEquals(next, active) && ReferenceEquals(nextNavigation, navigation))
                return true;
            bool switching = applied;
            var driven = next.DrivenTransform;
            if (driven == null || switching && !ReferenceEquals(driven, DrivenTransform))
            {
                if (applied)
                    mode = appliedMode;
                return false;
            }
            var pose = new Pose(driven.position, driven.rotation);
            if (!SvoControllerBinding.Valid(pose))
            {
                if (applied)
                    mode = appliedMode;
                return false;
            }
            bool notify = applied && requested != appliedMode;
            if (active != null && active.IsInitialized && !HasSpawn)
                spawn.Capture(active);

            if (switching)
            {
                var destination = (SvoMotionController)next;
                destination.SetPaused(paused);
                destination.ClearInput();
                if (!destination.TryEnterMode(pose, driven))
                {
                    mode = appliedMode;
                    return false;
                }
            }
            CancelNavigation();
            if (active != null)
            {
                active.ClearInput();
                if (active is Behaviour old)
                    old.enabled = false;
            }
            if (walk != null)
            {
                walk.enabled = requested == SvoRoamingMode.Walk;
                walk.ClearInput();
                walk.SetPaused(paused);
            }
            if (fly != null)
            {
                fly.enabled = requested == SvoRoamingMode.Fly;
                fly.ClearInput();
                fly.SetPaused(paused);
            }
            if (clickNavigation != null)
                clickNavigation.SetController((ISvoNavigationController)next);
            active = next;
            navigation = nextNavigation;
            appliedMode = requested;
            applied = true;
            if (switching)
            {
                ((SvoMotionController)next).CommitModePose(driven);
            }
            if (notify)
                ModeChanged?.Invoke(appliedMode);
            return true;
        }

        /// <summary>Changes locomotion on the same driven object without requesting a cursor lock.</summary>
        public bool TrySetMode(SvoRoamingMode value)
        {
            mode = value;
            return ApplyRequested();
        }

        /// <summary>Cancels the shared target navigator.</summary>
        public void CancelNavigation()
        {
            if (navigation is SvoClickNavigation appliedNavigation && appliedNavigation != null)
                appliedNavigation.Cancel();
        }

        /// <summary>Applies UI pause to both modes; repeating the same state does not reset motion.</summary>
        public void SetPaused(bool value)
        {
            if (paused == value)
                return;
            paused = value;

            CancelNavigation();
            if (walk != null)
                walk.SetPaused(value);
            if (fly != null)
                fly.SetPaused(value);
        }

        /// <summary>Teleports through the active backend. Failure leaves targets and pose unchanged.</summary>
        public bool TryTeleport(Pose pose, bool adjustPosition = true)
        {
            if (active == null || !SvoControllerBinding.Valid(pose))
                return false;
            var controller = active;
            var driven = controller.DrivenTransform;
            if (!controller.TryTeleport(pose, adjustPosition))
                return false;
            var binding = SvoMotionBinding.Capture(controller);
            // The controller captured its pre-teleport spawn inside the operation, before event callbacks.
            if (ReferenceEquals(binding.Driven, driven) && !spawn.Has(binding) &&
                controller is SvoMotionController motion && motion.TryGetSpawn(out var initial) && controller.TryCaptureMotionFrame(out var mapping, out _))
                spawn.CapturePose(binding, initial, mapping);
            CancelNavigation();
            return true;
        }

        /// <summary>Replaces the shared, motion-frame-relative spawn with the initialized active eye pose.</summary>
        public bool CaptureSpawn() => active != null && spawn.Capture(active);

        /// <summary>Restores the shared spawn in the active mode, preserving UI pause.</summary>
        public bool TryResetToSpawn(bool adjustPosition = false) => active != null && spawn.TryPose(SvoMotionBinding.Capture(active), out var pose) && TryTeleport(pose, adjustPosition);

        /// <summary>Restores spawn, returning false when unavailable or invalid.</summary>
        public bool ResetToSpawn(bool adjustPosition = false) => TryResetToSpawn(adjustPosition);
    }
}
