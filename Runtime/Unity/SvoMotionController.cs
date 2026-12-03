using System;
using UnityEngine;
using UnityEngine.Serialization;

namespace SplatCollision
{
    /// <summary>Operation-level lifecycle shared by Viewer motors. Failed candidates are discarded without collision queries.</summary>
    public abstract class SvoMotionController : MonoBehaviour, ISvoRoamingController, ISvoMotionShapeSource
    {
        [SerializeField, Tooltip("Optional motion anchor, independent of collision geometry. Missing component means world space.")] 
        SvoMotionFrame motionFrame;
        [SerializeField, FormerlySerializedAs("eyeTransform"), Tooltip("Moves this whole Transform. Its origin is the motor eye, not the feet. Empty uses the component host.")]
        Transform drivenTransform;
        [SerializeField] LayerMask collisionLayers = ~0;
        [SerializeField, Min(.01f)] float speedMultiplier = 1;
        [SerializeField] bool adjustSpawn = true;
        [SerializeField] bool updateAutomatically = true;
        readonly SvoMotorCollisionBridge bridge = new SvoMotorCollisionBridge();
        readonly SvoSpawnState spawn = new SvoSpawnState();
        bool initialized, paused, operating;
        bool initialEntry = true;
        double previousRadius, previousHalf, previousEye;
        float previousScale;
        SvoMappingSnapshot committedMapping;
        SvoMotionBinding observedBinding;
        bool bindingObserved;

        public abstract SvoMotionShape MotionShape
        {
            get;
        }

        public bool TryCaptureMotionShape(out CollisionShape geometry, out bool engaged)
        {
            geometry = default;
            engaged = false;
            var driven = DrivenTransform;
            if (driven == null || MotionShape == null || !TryCaptureMotionFrame(out var mapping, out _))
                return false;

            bool current = IsInitialized;
            engaged = current && Engagement == SvoCollisionEngagement.Engaged;
            var numeric = SvoMotionFrame.Numeric(mapping);
            var eye = current ? Position : numeric.ToLocalPoint(SvoMappingSnapshot.D(driven.position));
            geometry = ShapeAt(eye, numeric);
            return geometry.IsValid;
        }

        public SvoMotionFrame MotionFrame => motionFrame;

        /// <summary>The sole pose output and self-exclusion root. Null if the assigned target was destroyed during Play.</summary>
        public Transform DrivenTransform => drivenTransform != null ? drivenTransform :
            SvoMotionFrame.RuntimeDestroyed(drivenTransform) ? null : transform;

        SvoMotionBinding CurrentBinding => new SvoMotionBinding(DrivenTransform, motionFrame);

        public bool IsInitialized => initialized && observedBinding.Matches(CurrentBinding);

        public bool IsPaused => paused;

        public bool HasSpawn => spawn.Has(CurrentBinding);

        public string LastError
        {
            get; private set;
        }

        public CollisionQueryStatus LastQueryStatus { get; private set; } = CollisionQueryStatus.Unavailable;

        public bool AdjustSpawn
        {
            get => adjustSpawn; set => adjustSpawn = value;
        }

        public bool UpdateAutomatically
        {
            get => updateAutomatically; set => updateAutomatically = value;
        }

        public float SpeedMultiplier
        {
            get => speedMultiplier;
            set
            {
                if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                    throw new ArgumentException("Invalid speed multiplier.");
                speedMultiplier = value;
            }
        }

        public abstract float NavigationSpeedScale
        {
            get;
        }

        protected abstract double Radius
        {
            get;
        }

        protected abstract double HalfSegment
        {
            get;
        }

        protected virtual double EyeOffset => 0;

        protected virtual double CenterOffset => 0;

        protected abstract SvoVector3 Position
        {
            get;
        }

        protected abstract SvoVector3 DisplayPosition
        {
            get;
        }

        protected abstract double Yaw
        {
            get;
        }

        protected abstract double Pitch
        {
            get;
        }

        protected abstract SvoCollisionEngagement Engagement
        {
            get;
        }

        public event Action Teleported;

        protected virtual void Reset() => motionFrame = GetComponentInParent<SvoMotionFrame>();

        /// <summary>Binds motion coordinates and the driven object. Null target uses the component host.</summary>
        public void Configure(SvoMotionFrame frame = null, Transform drivenTransform = null)
        {
            var previous = CurrentBinding;
            motionFrame = frame;
            this.drivenTransform = drivenTransform;
            var binding = CurrentBinding;
            if (!previous.Matches(binding) || bindingObserved && !observedBinding.Matches(binding))
                Rebind(binding, initialEntry && !initialized);
        }

        void Rebind(in SvoMotionBinding binding, bool allowInitialAdjustment)
        {
            observedBinding = binding;
            bindingObserved = true;
            initialEntry = allowInitialAdjustment;
            spawn.Clear();
            Invalidate();
        }

        public bool TryCaptureMotionFrame(out SvoMappingSnapshot mapping, out string error) =>
            SvoMotionFrame.Capture(motionFrame, out mapping, out error);

        public abstract void ClearInput();

        public abstract void SetInputSpeedMultiplier(float multiplier);

        public abstract void AddLookDelta(Vector2 degrees);

        protected abstract void CreateMotor(ISvoCollision collision, float scale);

        protected abstract void EnterMotor(SvoVector3 position, double yaw, double pitch);

        protected abstract void UpdateMotor(float dt, SvoMappingSnapshot mapping);

        protected abstract void DiscardMotor();

        // Never call Attach, Enter, ResetMotion, or any query-capable motor method from this path.
        void Invalidate()
        {
            initialized = false;
            ClearInput();
            DiscardMotor();
        }

        public void SetPaused(bool value)
        {
            if (paused == value)
                return;
            paused = value;
            Invalidate();
        }

        protected virtual void OnDisable() => Invalidate();

        protected virtual void Update()
        {
            if (updateAutomatically)
                Tick(Time.deltaTime);
        }

        public bool TryInitialize() => Operate(0, false, null, false, false);

        public bool Tick(float dt)
        {
            if (!SvoCoordinateMapping.Finite(dt) || dt < 0)
                throw new ArgumentException("Invalid delta time.");
            if (paused)
            {
                ClearInput();
                return false;
            }
            return Operate(dt, true, null, false, false);
        }

        public bool TryTeleport(Pose pose, bool adjustPosition = true)
        {
            if (!SvoControllerBinding.Valid(pose))
                return false;
            bool success = Operate(0, false, pose, adjustPosition, false);
            if (success)
            {
                ClearInput();
                Teleported?.Invoke();
            }
            return success;
        }

        // Stage the new motor without touching the shared rig or disabling its previous writer.
        internal bool TryEnterMode(Pose pose, Transform driven) => driven != null && ReferenceEquals(driven, DrivenTransform) &&
            SvoControllerBinding.Valid(pose) && Operate(0, false, pose, false, true);

        internal void CommitModePose(Transform driven)
        {
            if (!IsInitialized || !ReferenceEquals(observedBinding.Driven, driven))
                return;
            driven.SetPositionAndRotation(committedMapping.ToWorldPoint(Position), committedMapping.ToWorldRotation(Yaw, Pitch));
        }

        public bool CaptureSpawn() => spawn.Capture(this);

        public bool TryResetToSpawn(bool adjustPosition = false) => TryGetSpawn(out var pose) && TryTeleport(pose, adjustPosition);

        public bool ResetToSpawn(bool adjustPosition = false) => TryResetToSpawn(adjustPosition);

        CollisionShape ShapeAt(SvoVector3 eye, MotionFrameSnapshot frame) => new CollisionShape(frame.ToWorldPoint(eye) + frame.Y * CenterOffset, Radius, frame.Y, HalfSegment);

        protected virtual SvoVector3 AdjustPosition(SvoVector3 position, SvoMappingSnapshot mapping, in CollisionQueryScope scope) => position;

        protected static void Require(CollisionQueryStatus status)
        {
            if (status != CollisionQueryStatus.Complete)
                throw new MotorQueryAbortedException(status);
        }

        SvoVector3 AdjustEntry(SvoVector3 position, SvoMappingSnapshot mapping, in CollisionQueryScope scope, MotionFrameSnapshot numeric)
        {
            position = AdjustPosition(position, mapping, scope);
            var result = scope.Resolve(ShapeAt(position, numeric));
            Require(result.Status);
            if (!result.Converged || result.Correction.Length > Math.Max(2, Radius * 8))
                throw new MotorQueryAbortedException(CollisionQueryStatus.Unavailable);
            return position + numeric.ToLocalVector(result.Correction);
        }

        internal bool TryGetSpawn(out Pose pose) => spawn.TryPose(CurrentBinding, out pose);

        bool Fail(CollisionQueryStatus status, string error)
        {
            LastQueryStatus = status;
            LastError = error;
            Invalidate();
            return false;
        }

        bool Operate(float dt, bool integrate, Pose? teleport, bool adjustPosition, bool stage)
        {
            if (operating)
                return false;
            var driven = DrivenTransform;
            if (driven == null)
                return Fail(CollisionQueryStatus.InvalidInput, "The Driven Transform was destroyed during Play. Reconfigure the controller explicitly.");
            if (!TryCaptureMotionFrame(out var mapping, out var error))
                return Fail(CollisionQueryStatus.InvalidInput, error);
            var binding = new SvoMotionBinding(driven, motionFrame);
            if (!bindingObserved)
            {
                observedBinding = binding;
                bindingObserved = true;
            }
            else if (!observedBinding.Matches(binding))
                Rebind(binding, false);
            if (!Application.isPlaying || !SplatCollisionManager.TryGetExisting(out var manager) || !manager.IsReady)
                return Fail(CollisionQueryStatus.Unavailable, "Collision environment is not ready.");
            var context = manager.Context;
            if (context.ProviderCount == 0)
                return Fail(CollisionQueryStatus.Unavailable, "Collision environment is not ready.");

            var originalPose = new Pose(driven.position, driven.rotation);
            using var scope = context.BeginQuery(new CollisionFilter(collisionLayers, driven.gameObject));
            var numeric = SvoMotionFrame.Numeric(mapping);
            var pose = teleport ?? originalPose;
            var start = initialized && !teleport.HasValue ? Position : mapping.ToCanonicalPoint(pose.position);
            var preflight = scope.Validate(ShapeAt(start, numeric), CollisionCapabilities.Correction | CollisionCapabilities.StrictOverlap | CollisionCapabilities.Raycast);
            if (preflight != CollisionQueryStatus.Complete)
                return Fail(preflight, preflight == CollisionQueryStatus.Unsupported
                    ? "Collision shape is unsupported by a candidate backend. SVO capsules must align with that source's local Up."
                    : "Collision environment: " + preflight);
            operating = true;
            bridge.Begin(scope, numeric);
            try
            {
                var spawnPose = originalPose;
                bool reenter = !initialized || previousScale != mapping.Scale || previousRadius != Radius || previousHalf != HalfSegment || previousEye != EyeOffset;
                if (reenter || teleport.HasValue)
                {
                    double yaw = Yaw, pitch = Pitch;
                    if (!initialized || teleport.HasValue)
                        mapping.ToCanonicalAngles(pose.rotation, out yaw, out pitch);
                    if (reenter)
                        CreateMotor(bridge, mapping.Scale);
                    if (teleport.HasValue && !stage && !spawn.Has(binding) && !initialized)
                    {
                        var initial = mapping.ToCanonicalPoint(originalPose.position);
                        if (adjustSpawn)
                            initial = AdjustEntry(initial, mapping, scope, numeric);
                        mapping.ToCanonicalAngles(originalPose.rotation, out var initialYaw, out var initialPitch);
                        EnterMotor(initial, initialYaw, initialPitch);
                        spawnPose = new Pose(mapping.ToWorldPoint(Position), mapping.ToWorldRotation(Yaw, Pitch));
                    }
                    if (teleport.HasValue ? adjustPosition : adjustSpawn && (initialEntry || initialized && reenter))
                    {
                        start = AdjustEntry(start, mapping, scope, numeric);
                    }
                    EnterMotor(start, yaw, pitch);
                }
                if (integrate)
                    UpdateMotor(dt, mapping);
                // Validate cached fallback against this operation's environment, preserving Viewer Held behavior.
                if (Engagement == SvoCollisionEngagement.Engaged)
                {
                    Require(scope.EvaluateResidual(ShapeAt(Position, numeric), out _, out var tolerance));
                    if (tolerance != CollisionToleranceState.Within)
                        return Fail(CollisionQueryStatus.Unavailable, "Final pose exceeds collision tolerance.");
                }
                if (!scope.IsValid)
                    return Fail(CollisionQueryStatus.Stale, "Collision scope expired.");
                if (!binding.Matches(CurrentBinding))
                    return Fail(CollisionQueryStatus.Stale, "Motion binding changed during the operation.");
                initialized = true;
                initialEntry = false;
                committedMapping = mapping;
                previousScale = mapping.Scale;
                previousRadius = Radius;
                previousHalf = HalfSegment;
                previousEye = EyeOffset;
                LastError = null;
                LastQueryStatus = CollisionQueryStatus.Complete;
                if (!stage)
                {
                    driven.SetPositionAndRotation(mapping.ToWorldPoint(integrate ? DisplayPosition : Position), mapping.ToWorldRotation(Yaw, Pitch));
                    if (!spawn.Has(binding))
                        spawn.CapturePose(binding, teleport.HasValue ? spawnPose : new Pose(driven.position, driven.rotation), mapping);
                }
                return true;
            }
            catch (MotorQueryAbortedException e) { return Fail(e.Status, e.Message); }
            catch (ArgumentException e) { return Fail(CollisionQueryStatus.InvalidInput, e.Message); }
            finally { bridge.End(); operating = false; }
        }
    }
}
