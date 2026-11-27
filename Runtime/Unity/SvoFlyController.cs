using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Unity eye-pose wrapper for frame-driven collision flight. Native keyboard smoothing is separate from navigation deltas.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-10)]
    public sealed class SvoFlyController : MonoBehaviour, ISvoRoamingController
    {
        [SerializeField] SvoCollider collisionSource;
        [SerializeField] Transform eyeTransform;
        [SerializeField, Min(.001f)] float sphereRadius = .2f;
        [SerializeField, Min(.01f)] float speedMultiplier = 1;
        [SerializeField] bool adjustSpawn = true;
        [SerializeField] bool updateAutomatically = true;
        readonly SvoFlyMotor motor = new SvoFlyMotor();
        Vector3 axes, keyVelocity;
        Vector2 look;
        SvoFlyInput navigation;
        float inputMultiplier = 1, previousScale, previousRadius;
        int version = -1;
        bool initialized, paused;
        readonly SvoSpawnState spawn = new SvoSpawnState();
        bool pendingEntry;
        Pose entryPose;

        /// <summary>Live modifier composed once with controller business speed, excluding target speed.</summary>
        public float NavigationSpeedScale => speedMultiplier * inputMultiplier;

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

        /// <summary>Collision source and its canonical mapping.</summary>
        public SvoCollider CollisionSource => collisionSource;

        /// <summary>Only the active Walk/Fly controller should write this eye transform.</summary>
        public Transform EyeTransform => eyeTransform != null ? eyeTransform : transform;

        /// <summary>Numerical flight state; input deltas are in canonical units.</summary>
        public SvoFlyMotor Motor => motor;

        /// <summary>Whether the current data/dimensions have been entered.</summary>
        public bool IsInitialized => initialized;

        /// <summary>Whether movement is explicitly paused.</summary>
        public bool IsPaused => paused;

        /// <summary>Local keyboard axes or unconsumed look currently override automatic navigation.</summary>
        public bool HasManualInput => axes.sqrMagnitude > 1e-8f || look.sqrMagnitude > 1e-8f;

        /// <summary>Automatic local spawn adjustment on entry/reconfiguration.</summary>
        public bool AdjustSpawn
        {
            get => adjustSpawn; set => adjustSpawn = value;
        }

        /// <summary>Whether Update invokes Tick.</summary>
        public bool UpdateAutomatically
        {
            get => updateAutomatically; set => updateAutomatically = value;
        }

        /// <summary>World-unit business speed multiplier.</summary>
        public float SpeedMultiplier
        {
            get => speedMultiplier; set
            {
                if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                    throw new ArgumentException("Invalid flight speed.");
                speedMultiplier = value;
            }
        }

        /// <summary>Latest readiness/configuration failure.</summary>
        public string LastError { get; private set; }

        /// <summary>Raised after an accepted teleport so navigation can cancel old targets.</summary>
        public event Action Teleported;

        /// <summary>Configures source and optional eye; resets input and re-enters on the next Tick.</summary>
        public void Configure(SvoCollider source, Transform eye = null)
        {
            collisionSource = source;
            eyeTransform = eye;
            initialized = false;
            pendingEntry = false;

            FillMissingReferences();
            ClearInput();
        }

        /// <summary>Normalized local right/up/forward keyboard axes, not a movement delta.</summary>
        public void SetMoveInput(Vector3 value)
        {
            if (!SvoCoordinateMapping.Finite(value))
                throw new ArgumentException("Invalid flight axes.");
            axes = Vector3.ClampMagnitude(value, 1);
        }

        /// <summary>Look degrees: X right, Y up, consumed once per Tick.</summary>
        public void AddLookDelta(Vector2 value)
        {
            if (!SvoCoordinateMapping.Finite(value.x) || !SvoCoordinateMapping.Finite(value.y))
                throw new ArgumentException("Invalid look.");
            look += value;
        }

        /// <summary>Keyboard boost/slow multiplier, normally 4 or .25.</summary>
        public void SetInputSpeedMultiplier(float value)
        {
            if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                throw new ArgumentException("Invalid input speed.");
            inputMultiplier = value;
        }

        /// <summary>Queues unsmoothed canonical navigation deltas for the next Tick.</summary>
        public void SetNavigationInput(SvoFlyInput value)
        {
            navigation = value;
        }

        /// <summary>Clears all input, including keyboard smoothing residuals.</summary>
        public void ClearInput()
        {
            axes = keyVelocity = Vector3.zero;
            look = Vector2.zero;
            navigation = default;
            inputMultiplier = 1;
        }

        /// <summary>Pauses without residual movement or old fallback state.</summary>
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
                initialized = false;
                LastError = collisionSource == null ? "Assign a SvoCollider." : collisionSource.LastError ?? "Collision data is not ready.";
                ClearInput();
                return false;
            }
            var m = instance.Mapping;
            if (!initialized || version != collisionSource.DataVersion || previousScale != m.Scale || previousRadius != sphereRadius)
            {
                var p = initialized && version == collisionSource.DataVersion ? motor.Position : m.ToCanonicalPoint(EyeTransform.position);
                double yaw = motor.Yaw, pitch = motor.Pitch;
                if (!initialized || version != collisionSource.DataVersion)
                    m.ToCanonicalAngles(EyeTransform.rotation, out yaw, out pitch);
                try
                {
                    motor.Configure(sphereRadius, 1.0 / m.Scale);
                }
                catch (ArgumentException e) { LastError = e.Message; return false; }
                motor.Attach(instance.Queries);
                if (pendingEntry)
                {
                    p = m.ToCanonicalPoint(entryPose.position);
                    m.ToCanonicalAngles(entryPose.rotation, out yaw, out pitch);
                }
                motor.Enter(p, yaw, pitch, pendingEntry ? false : adjustSpawn);
                pendingEntry = false;
                keyVelocity = Vector3.zero;
                navigation = default;
                initialized = true;
                version = collisionSource.DataVersion;
                previousScale = m.Scale;
                previousRadius = sphereRadius;
            }
            if (!spawn.IsCaptured)
            {
                EyeTransform.SetPositionAndRotation(instance.Mapping.ToWorldPoint(motor.Position), instance.Mapping.ToWorldRotation(motor.Yaw, motor.Pitch));
                spawn.Capture(this);
            }
            LastError = null;
            return true;
        }

        /// <summary>Updates a display frame with .992/.993 keyboard acceleration/deceleration; not walking fixed-step integration.</summary>
        public bool Tick(float dt)
        {
            if (!SvoCoordinateMapping.Finite(dt) || dt < 0)
                throw new ArgumentException("Invalid flight delta time.");
            if (paused || !Prepare(out var i))
            {
                look = Vector2.zero;
                navigation = default;
                return false;
            }
            var m = i.Mapping;
            var desired = axes * (4 * speedMultiplier * inputMultiplier);
            float damping = desired.sqrMagnitude > keyVelocity.sqrMagnitude ? .992f : .993f;
            keyVelocity = Vector3.LerpUnclamped(keyVelocity, desired, 1 - Mathf.Pow(damping, dt * 1000));
            if (desired.sqrMagnitude == 0 && keyVelocity.sqrMagnitude < 1e-4f)
                keyVelocity = Vector3.zero;
            var input = new SvoFlyInput { MoveRight = keyVelocity.x * -m.Handedness * dt / m.Scale, MoveUp = keyVelocity.y * dt / m.Scale, MoveForward = keyVelocity.z * dt / m.Scale, YawDelta = look.x * m.Handedness, PitchDelta = look.y };
            if (!HasManualInput)
            {
                input.MoveRight += navigation.MoveRight;
                input.MoveUp += navigation.MoveUp;
                input.MoveForward += navigation.MoveForward;
                input.YawDelta += navigation.YawDelta;
                input.PitchDelta += navigation.PitchDelta;
            }
            look = Vector2.zero;
            navigation = default;
            motor.Update(dt, input);
            EyeTransform.SetPositionAndRotation(m.ToWorldPoint(motor.Position), m.ToWorldRotation(motor.Yaw, motor.Pitch));
            return true;
        }

        /// <summary>Teleports after complete pose validation, with optional local free-sphere adjustment.</summary>
        public bool TryTeleport(Pose pose, bool adjustPosition = true)
        {
            var q = pose.rotation;
            if (!SvoCoordinateMapping.Finite(pose.position) || !SvoCoordinateMapping.Finite(q.x) || !SvoCoordinateMapping.Finite(q.y) || !SvoCoordinateMapping.Finite(q.z) || !SvoCoordinateMapping.Finite(q.w) || q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w < 1e-12f)
                return false;
            if (!Prepare(out var i))
                return false;
            var m = i.Mapping;
            m.ToCanonicalAngles(q, out double yaw, out double pitch);
            motor.Enter(m.ToCanonicalPoint(pose.position), yaw, pitch, adjustPosition);
            pendingEntry = false;

            ClearInput();
            EyeTransform.SetPositionAndRotation(m.ToWorldPoint(motor.Position), m.ToWorldRotation(motor.Yaw, motor.Pitch));
            Teleported?.Invoke();
            return true;
        }

        void OnDrawGizmosSelected()
        {
            if (!initialized || collisionSource == null || !collisionSource.TryGetInstance(out var i))
                return;
            Gizmos.color = motor.Engagement == SvoCollisionEngagement.Engaged ? Color.cyan : Color.yellow;
            Gizmos.DrawWireSphere(i.Mapping.ToWorldPoint(motor.Position), (float)motor.Radius * i.Mapping.Scale);
        }
    }
}
