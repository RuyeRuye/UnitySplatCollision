using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Lightweight fixed-step linear motion against registered environments. It never registers itself as geometry.</summary>
    [DisallowMultipleComponent]
    public sealed class SplatBody : MonoBehaviour, ISvoMotionShapeSource
    {
        [SerializeField, Tooltip("Assign one sphere/capsule shape. Only an unambiguous local shape is filled on creation/Reset; no shape is added automatically.")] SvoMotionShape shape;
        [SerializeField] bool isKinematic;
        [SerializeField] bool useGravity = true;
        [SerializeField] bool interpolate = true;
        readonly SplatBodyMotor motor = new SplatBodyMotor();
        SplatCollisionManager service;
        Vector3? pendingMove;
        Vector3 lastWritten;
        bool hasWritten;

        /// <summary>Explicit numerical shape. Missing/ambiguous shapes must be configured; no sphere is added implicitly.</summary>
        public SvoMotionShape Shape => shape;

        void Awake() => FillUnambiguousShape();

        void Reset() => FillUnambiguousShape();

        void FillUnambiguousShape()
        {
            if (shape != null)
                return;

            var shapes = GetComponents<SvoMotionShape>();
            if (shapes.Length == 1)
                shape = shapes[0];
        }

        public SvoMotionShape MotionShape => Shape;

        public bool TryCaptureMotionShape(out CollisionShape geometry, out bool engaged)
        {
            engaged = motor.IsInitialized;
            geometry = Shape != null
                ? Shape.Capture(SvoMappingSnapshot.D(transform.position), SvoMappingSnapshot.D(transform.up))
                : default;
            return geometry.IsValid;
        }

        public SplatBodyMotor Motor => motor;

        public bool IsKinematic
        {
            get => isKinematic;
            set
            {
                if (isKinematic == value)
                    return;
                isKinematic = value;
                Invalidate();
            }
        }

        public bool UseGravity
        {
            get => useGravity; set => useGravity = value;
        }

        public Vector3 Gravity { get; set; } = new Vector3(0, -9.8f, 0);

        public Vector3 Velocity
        {
            get => SvoMappingSnapshot.F(motor.Velocity);
            set
            {
                if (!SvoMappingSnapshot.D(value).IsFinite)
                    throw new ArgumentException("Invalid body velocity.");
                motor.Velocity = SvoMappingSnapshot.D(value);
            }
        }

        public CollisionQueryStatus LastQueryStatus { get; private set; } = CollisionQueryStatus.Unavailable;

        public void Configure(SvoMotionShape geometry)
        {
            shape = geometry;
            Invalidate();
        }

        void Invalidate()
        {
            motor.Invalidate();
            pendingMove = null;
            hasWritten = false;
        }

        void OnDisable() => Invalidate();

        public void MovePosition(Vector3 target)
        {
            if (!isKinematic)
                throw new InvalidOperationException("MovePosition requires a kinematic SplatBody.");
            if (!SvoMappingSnapshot.D(target).IsFinite)
                throw new ArgumentException("Invalid body target.");
            pendingMove = target;
        }

        public bool TryTeleport(Vector3 position, bool adjustPosition = false)
        {
            if (!SvoMappingSnapshot.D(position).IsFinite)
            {
                LastQueryStatus = CollisionQueryStatus.InvalidInput;
                Invalidate();
                return false;
            }
            if (!TryEnvironment(out var context))
                return false;
            using var scope = context.BeginQuery(new CollisionFilter(-1, gameObject));
            var body = Shape != null ? Shape.Capture(SvoMappingSnapshot.D(position), SvoMappingSnapshot.D(transform.up)) : default;
            if (!motor.TryInitialize(scope, body, adjustPosition))
            {
                LastQueryStatus = motor.LastStatus;
                Invalidate();
                return false;
            }
            pendingMove = null;
            LastQueryStatus = CollisionQueryStatus.Complete;
            WritePosition(motor.Position);
            return true;
        }

        bool TryEnvironment(out CollisionContext context)
        {
            context = null;
            if (!Application.isPlaying || !SplatCollisionManager.TryGetExisting(out var manager) || !manager.IsReady)
            {
                LastQueryStatus = CollisionQueryStatus.Unavailable;
                Invalidate();
                return false;
            }

            context = manager.Context;
            if (context.ProviderCount == 0)
            {
                LastQueryStatus = CollisionQueryStatus.Unavailable;
                Invalidate();
                return false;
            }

            if (!ReferenceEquals(service, manager))
            {
                if (service != null)
                    Invalidate();

                service = manager;
            }

            return true;
        }

        void FixedUpdate() => Tick(Time.fixedDeltaTime);

        /// <summary>One fixed step. Do not also call manually while this component's FixedUpdate is enabled.</summary>
        public bool Tick(float dt)
        {
            if (!MotionFrameSnapshot.Finite(dt) || dt <= 0)
                throw new ArgumentException("Invalid body delta time.");
            if (Shape == null)
            {
                Invalidate();
                LastQueryStatus = CollisionQueryStatus.InvalidInput;
                return false;
            }
            if (!TryEnvironment(out var context))
                return false;
            if (hasWritten && transform.position != lastWritten)
                Invalidate();
            using var scope = context.BeginQuery(new CollisionFilter(-1, gameObject));
            var body = Shape.Capture(SvoMappingSnapshot.D(transform.position), SvoMappingSnapshot.D(transform.up));
            var requestedVelocity = motor.Velocity;
            if (!motor.IsInitialized)
            {
                if (!motor.TryInitialize(scope, body))
                {
                    LastQueryStatus = motor.LastStatus;
                    pendingMove = null;
                    return false;
                }
                motor.Velocity = requestedVelocity;
            }
            SvoVector3? target = pendingMove.HasValue ? SvoMappingSnapshot.D(pendingMove.Value) : (SvoVector3?)null;
            pendingMove = null;
            bool complete = motor.TryStep(scope, body, dt, useGravity ? SvoMappingSnapshot.D(Gravity) : default, isKinematic, target);
            LastQueryStatus = motor.LastStatus;
            if (!complete)
                return false;
            WritePosition(motor.Position);
            return true;
        }

        void Update()
        {
            if (!interpolate || !motor.IsInitialized)
                return;
            double alpha = Math.Max(0, Math.Min(1, (Time.timeAsDouble - Time.fixedTimeAsDouble) / Time.fixedDeltaTime));
            WritePosition(SvoVector3.Lerp(motor.PreviousPosition, motor.Position, alpha));
        }

        void WritePosition(SvoVector3 position)
        {
            lastWritten = SvoMappingSnapshot.F(position);
            transform.position = lastWritten;
            hasWritten = true;
        }
    }
}
