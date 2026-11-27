using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Unity walking eye wrapper, not a PhysX CharacterController.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-10)]
    public sealed class SvoCharacterController : MonoBehaviour, ISvoRoamingController
    {
        [SerializeField] SvoCollider collisionSource;
        [SerializeField, Tooltip("Eye pose, not feet. Empty uses this Transform.")] Transform eyeTransform;
        [SerializeField, Min(.01f)] float capsuleHeight = 1.5f;
        [SerializeField, Min(.01f)] float capsuleRadius = .2f;
        [SerializeField, Min(0)] float eyeHeight = 1.3f;
        [SerializeField, Min(.01f)] float speedMultiplier = 1;
        [SerializeField] bool updateAutomatically = true;
        [SerializeField, Tooltip("Adjust on initial entry, data replacement, re-enable and dimension/scale changes. Does not affect ordinary ticks.")] bool adjustSpawn = true;
        [SerializeField] bool showDiagnostics = true;
        readonly SvoWalkMotor motor = new SvoWalkMotor();
        Vector2 move, look;
        float inputSpeedMultiplier = 1;
        bool jump, paused, initialized;
        int version = -1;
        float previousScale, previousHeight, previousRadius, previousEye;
        SvoWalkInput navigation;
        readonly SvoSpawnState spawn = new SvoSpawnState();
        bool pendingEntry;
        Pose entryPose;

        /// <summary>Live modifier composed once with controller business speed, excluding target speed.</summary>
        public float NavigationSpeedScale => speedMultiplier * inputSpeedMultiplier;

        /// <summary>Whether a spawn was captured for the currently configured source.</summary>
        public bool HasSpawn => spawn.Has(collisionSource);

        /// <summary>Replaces the source-relative spawn with the initialized current eye pose.</summary>
        public bool CaptureSpawn() => spawn.Capture(this);

        /// <summary>Restores the source-relative spawn; pause is preserved and adjustment is opt-in.</summary>
        public bool TryResetToSpawn(bool adjustPosition = false) => spawn.TryPose(collisionSource, out var pose) && TryTeleport(pose, adjustPosition);

        /// <summary>Restores spawn, returning false when unavailable or invalid.</summary>
        public bool ResetToSpawn(bool adjustPosition = false) => TryResetToSpawn(adjustPosition);

        internal void EnterMode(Pose pose)
        {
            entryPose = pose;
            pendingEntry = true;
            initialized = false;

            ClearInput();
            motor.ResetMotion();
            EyeTransform.SetPositionAndRotation(pose.position, pose.rotation);
        }

        void Reset() => FillMissingReferences();

        void OnValidate() => FillMissingReferences();

        void Awake() => FillMissingReferences();

        void FillMissingReferences() => SvoControllerBinding.Fill(this, ref collisionSource, ref eyeTransform);

        /// <summary>Configured SVO provider and scene mapping.</summary>
        public SvoCollider CollisionSource => collisionSource;

        /// <summary>Eye pose, not feet; only one active controller should write it.</summary>
        public Transform EyeTransform => eyeTransform != null ? eyeTransform : transform;

        /// <summary>Canonical numerical state; direct mutation requires coordinating wrapper lifecycle.</summary>
        public SvoWalkMotor Motor => motor;

        /// <summary>Whether the current data/dimensions have been entered.</summary>
        public bool IsInitialized => initialized;

        /// <summary>Automatic floor/fit adjustment on entry or reconfiguration; default preserves upstream behavior.</summary>
        public bool AdjustSpawn
        {
            get => adjustSpawn; set => adjustSpawn = value;
        }

        /// <summary>Whether movement is explicitly paused.</summary>
        public bool IsPaused => paused;

        /// <summary>Whether Update invokes Tick; disable for custom scheduling.</summary>
        public bool UpdateAutomatically
        {
            get => updateAutomatically; set => updateAutomatically = value;
        }

        /// <summary>Latest load, mapping or readiness failure; null after successful recovery.</summary>
        public string LastError { get; private set; }

        /// <summary>Positive business speed multiplier.</summary>
        public float SpeedMultiplier
        {
            get => speedMultiplier; set
            {
                if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                    throw new ArgumentException("Speed multiplier must be finite and positive.");
                speedMultiplier = value;
            }
        }

        /// <summary>Whether manual movement/look/jump overrides automatic steering.</summary>
        public bool HasManualInput => move.sqrMagnitude > 1e-8f || look.sqrMagnitude > 1e-8f || jump;

        /// <summary>Current world eye position.</summary>
        public Vector3 EyePosition => EyeTransform.position;

        /// <summary>Capsule center in the enclosing API coordinate space.</summary>
        public Vector3 CapsuleCenter => collisionSource != null && collisionSource.TryGetInstance(out var i) && initialized ? i.Mapping.ToWorldPoint(motor.CapsuleCenter) : EyePosition;

        /// <summary>World feet position, excluding the motor eye offset.</summary>
        public Vector3 FootPosition => collisionSource != null && collisionSource.TryGetInstance(out var i) && initialized ? i.Mapping.ToWorldPoint(motor.Position - new SvoVector3(0, motor.EyeHeight, 0)) : EyePosition;

        /// <summary>Raised after an accepted teleport; old target steering should cancel.</summary>
        public event Action Teleported;

        /// <summary>Binds source and scene collaborators; resets input/lifecycle state for the next update.</summary>
        public void Configure(SvoCollider source, Transform eye = null)
        {
            collisionSource = source;
            eyeTransform = eye;
            initialized = false;
            pendingEntry = false;

            FillMissingReferences();
            ClearInput();
        }

        /// <summary>Stores normalized movement axes until replaced; does not move immediately.</summary>
        public void SetMoveInput(Vector2 axes)
        {
            if (!SvoCoordinateMapping.Finite(axes.x) || !SvoCoordinateMapping.Finite(axes.y))
                throw new ArgumentException("Non-finite movement input.");
            move = Vector2.ClampMagnitude(axes, 1);
        }

        /// <summary>Degrees: positive X looks right, positive Y looks up. Deltas are consumed once.</summary>
        public void AddLookDelta(Vector2 degrees)
        {
            if (!SvoCoordinateMapping.Finite(degrees.x) || !SvoCoordinateMapping.Finite(degrees.y))
                throw new ArgumentException("Non-finite look input.");
            look += degrees;
        }

        /// <summary>Positive manual input multiplier, normally 2 for boost or .5 for slow.</summary>
        public void SetInputSpeedMultiplier(float multiplier)
        {
            if (!SvoCoordinateMapping.Finite(multiplier) || multiplier <= 0)
                throw new ArgumentException("Invalid input speed multiplier.");
            inputSpeedMultiplier = multiplier;
        }

        /// <summary>Stores held jump state; another jump requires release.</summary>
        public void SetJumpHeld(bool held)
        {
            jump = held;
        }

        /// <summary>Queues canonical displacement/angle deltas for the next Tick.</summary>
        public void SetNavigationInput(SvoWalkInput frame)
        {
            navigation = frame;
        }

        /// <summary>Clears manual and automatic queued input.</summary>
        public void ClearInput()
        {
            move = look = Vector2.zero;
            jump = false;
            navigation = default;
            inputSpeedMultiplier = 1;
        }

        /// <summary>Sets pause state and clears residual input/motion.</summary>
        public void SetPaused(bool value)
        {
            if (paused == value) return;
            paused = value;

            ClearInput();
            motor.ResetMotion();
        }

        void OnDisable()
        {
            ClearInput();
            motor.ResetMotion();
            initialized = false;
        }

        void Update()
        {
            if (updateAutomatically)
                Tick(Time.deltaTime);
        }

        /// <summary>Initializes ready collision data/body state without integrating time, including while paused.</summary>
        public bool TryInitialize() => Prepare(out _);

        bool Prepare(out SvoCollisionInstance instance)
        {
            instance = null;
            if (collisionSource == null || !collisionSource.TryGetInstance(out instance))
            {
                if (initialized)
                {
                    motor.ResetMotion();
                    initialized = false;
                }
                LastError = collisionSource == null ? "Assign a SvoCollider." : collisionSource.LastError ?? "Collision data is not ready.";
                return false;
            }
            var mapping = instance.Mapping;
            bool dimensionsChanged = previousScale != mapping.Scale || previousHeight != capsuleHeight || previousRadius != capsuleRadius || previousEye != eyeHeight;
            if (!initialized || version != collisionSource.DataVersion || dimensionsChanged)
            {
                var p = initialized && version == collisionSource.DataVersion ? motor.Position : mapping.ToCanonicalPoint(EyeTransform.position);
                double yaw = motor.Yaw, pitch = motor.Pitch;
                if (!initialized || version != collisionSource.DataVersion)
                    mapping.ToCanonicalAngles(EyeTransform.rotation, out yaw, out pitch);
                try
                {
                    motor.ConfigureDimensions(capsuleHeight, capsuleRadius, eyeHeight, 1.0 / mapping.Scale);
                }
                catch (ArgumentException e) { LastError = e.Message; return false; }
                motor.Attach(instance.Queries);
                if (pendingEntry)
                {
                    p = mapping.ToCanonicalPoint(entryPose.position);
                    mapping.ToCanonicalAngles(entryPose.rotation, out yaw, out pitch);
                }
                motor.Enter(p, yaw, pitch, pendingEntry ? false : adjustSpawn);
                pendingEntry = false;
                initialized = true;
                version = collisionSource.DataVersion;
                previousScale = mapping.Scale;
                previousHeight = capsuleHeight;
                previousRadius = capsuleRadius;
                previousEye = eyeHeight;
            }
            if (!spawn.IsCaptured)
            {
                EyeTransform.SetPositionAndRotation(instance.Mapping.ToWorldPoint(motor.Position), instance.Mapping.ToWorldRotation(motor.Yaw, motor.Pitch));
                spawn.Capture(this);
            }
            LastError = null;
            return true;
        }

        /// <summary>Consumes one display frame; walking integrates at fixed 1/60 s with at most ten substeps.</summary>
        public bool Tick(float dt)
        {
            if (!SvoCoordinateMapping.Finite(dt) || dt < 0)
                throw new ArgumentException("Invalid delta time.");
            if (paused || !Prepare(out var instance))
            {
                look = Vector2.zero;
                navigation = default;
                return false;
            }
            var mapping = instance.Mapping;
            var input = SvoWalkInput.FromAxes(move.x * -mapping.Handedness, move.y, jump, dt, speedMultiplier * inputSpeedMultiplier);
            input.YawDelta = look.x * mapping.Handedness;
            input.PitchDelta = look.y;
            if (!HasManualInput)
            {
                input.MoveRight += navigation.MoveRight;
                input.MoveForward += navigation.MoveForward;
                input.YawDelta += navigation.YawDelta;
                input.PitchDelta += navigation.PitchDelta;
            }
            look = Vector2.zero;
            navigation = default;
            motor.Update(dt, input);
            EyeTransform.SetPositionAndRotation(mapping.ToWorldPoint(motor.DisplayPosition), mapping.ToWorldRotation(motor.Yaw, motor.Pitch));
            return true;
        }

        /// <summary>Teleports with the existing floor/fit behavior, independently of the automatic spawn switch.</summary>
        public bool TryTeleport(Pose worldEyePose) => TryTeleport(worldEyePose, true);

        /// <summary>Validates the complete pose before changing motor state; optionally adjusts this teleport only.</summary>
        public bool TryTeleport(Pose worldEyePose, bool adjustPosition)
        {
            if (!SvoCoordinateMapping.Finite(worldEyePose.position))
                return false;
            var q = worldEyePose.rotation;
            if (!SvoCoordinateMapping.Finite(q.x) || !SvoCoordinateMapping.Finite(q.y) || !SvoCoordinateMapping.Finite(q.z) || !SvoCoordinateMapping.Finite(q.w) || q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w < 1e-12f)
                return false;
            if (!Prepare(out var instance))
                return false;
            var mapping = instance.Mapping;
            mapping.ToCanonicalAngles(q, out var yaw, out var pitch);
            motor.Enter(mapping.ToCanonicalPoint(worldEyePose.position), yaw, pitch, adjustPosition);
            pendingEntry = false;

            ClearInput();
            EyeTransform.SetPositionAndRotation(mapping.ToWorldPoint(motor.Position), mapping.ToWorldRotation(motor.Yaw, motor.Pitch));
            Teleported?.Invoke();
            return true;
        }

        void OnDrawGizmosSelected()
        {
            if (!showDiagnostics || !initialized || collisionSource == null || !collisionSource.TryGetInstance(out var i))
                return;
            var m = i.Mapping;
            var center = m.ToWorldPoint(motor.CapsuleCenter);
            var up = m.WorldUp;
            float half = (float)(motor.CapsuleHeight * .5 - motor.CapsuleRadius) * m.Scale, r = (float)motor.CapsuleRadius * m.Scale;
            Gizmos.color = motor.Engagement == SvoCollisionEngagement.Engaged ? Color.cyan : Color.yellow;
            Gizmos.DrawWireSphere(center + up * half, r);
            Gizmos.DrawWireSphere(center - up * half, r);
            var right = m.ToWorldVector(new SvoVector3(1, 0, 0)).normalized * r;
            var forward = m.ToWorldVector(new SvoVector3(0, 0, 1)).normalized * r;
            Gizmos.DrawLine(center + right + up * half, center + right - up * half);
            Gizmos.DrawLine(center - right + up * half, center - right - up * half);
            Gizmos.DrawLine(center + forward + up * half, center + forward - up * half);
            Gizmos.DrawLine(center - forward + up * half, center - forward - up * half);
            var foot = m.ToWorldPoint(motor.Position - new SvoVector3(0, motor.EyeHeight, 0));
            Gizmos.DrawRay(foot, -up);
            Gizmos.DrawRay(foot + right, -up);
            Gizmos.DrawRay(foot - right, -up);
            Gizmos.DrawRay(foot + forward, -up);
            Gizmos.DrawRay(foot - forward, -up);
        }
    }
}
