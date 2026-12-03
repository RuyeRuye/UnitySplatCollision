using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Frame-driven Viewer flight. Keyboard smoothing remains separate from navigation deltas.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-10), RequireComponent(typeof(SvoSphereShape))]
    public sealed class SvoFlyController : SvoMotionController, ISvoNavigationController
    {
        [SerializeField] SvoSphereShape shape;
        SvoFlyMotor motor;
        Vector3 axes, keyVelocity;
        Vector2 look;
        SvoFlyInput navigation;
        float inputMultiplier = 1;

        public SvoSphereShape Shape => shape != null ? shape : (shape = GetComponent<SvoSphereShape>());

        public SvoFlyMotor Motor => motor ?? (motor = new SvoFlyMotor());

        public override SvoMotionShape MotionShape => Shape;

        public override float NavigationSpeedScale => SpeedMultiplier * inputMultiplier;

        public ISvoNavigationSteering CreateNavigationSteering() => new SvoFlyNavigationSteering(this);

        public bool HasManualInput => axes.sqrMagnitude > 1e-8f || look.sqrMagnitude > 1e-8f;

        protected override double Radius => Shape != null ? Shape.Radius : double.NaN;

        protected override double HalfSegment => 0;

        protected override SvoVector3 Position => motor != null ? motor.Position : default;

        protected override SvoVector3 DisplayPosition => Position;

        protected override double Yaw => motor != null ? motor.Yaw : 0;

        protected override double Pitch => motor != null ? motor.Pitch : 0;

        protected override SvoCollisionEngagement Engagement => motor != null ? motor.Engagement : SvoCollisionEngagement.Unavailable;

        public void SetMoveInput(Vector3 value)
        {
            if (!SvoCoordinateMapping.Finite(value))
                throw new ArgumentException("Invalid flight axes.");
            axes = Vector3.ClampMagnitude(value, 1);
        }

        public override void AddLookDelta(Vector2 value)
        {
            if (!SvoCoordinateMapping.Finite(value.x) || !SvoCoordinateMapping.Finite(value.y))
                throw new ArgumentException("Invalid look input.");
            look += value;
        }

        public override void SetInputSpeedMultiplier(float value)
        {
            if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                throw new ArgumentException("Invalid input speed multiplier.");
            inputMultiplier = value;
        }

        public void SetNavigationInput(SvoFlyInput value) => navigation = value;

        public override void ClearInput()
        {
            axes = keyVelocity = Vector3.zero;
            look = Vector2.zero;
            navigation = default;
            inputMultiplier = 1;
        }

        protected override void DiscardMotor() => motor = null;

        protected override void CreateMotor(ISvoCollision collision, float scale)
        {
            motor = new SvoFlyMotor();
            motor.Configure(Shape.Radius, 1.0 / scale);
            motor.Attach(collision);
        }

        protected override void EnterMotor(SvoVector3 position, double yaw, double pitch) => motor.Enter(position, yaw, pitch, false);

        protected override void UpdateMotor(float dt, SvoMappingSnapshot mapping)
        {
            var desired = axes * (4 * SpeedMultiplier * inputMultiplier);
            float damping = desired.sqrMagnitude > keyVelocity.sqrMagnitude ? .992f : .993f;
            keyVelocity = Vector3.LerpUnclamped(keyVelocity, desired, 1 - Mathf.Pow(damping, dt * 1000));
            if (desired.sqrMagnitude == 0 && keyVelocity.sqrMagnitude < 1e-4f)
                keyVelocity = Vector3.zero;
            var input = new SvoFlyInput
            {
                MoveRight = keyVelocity.x * -mapping.Handedness * dt / mapping.Scale,
                MoveUp = keyVelocity.y * dt / mapping.Scale,
                MoveForward = keyVelocity.z * dt / mapping.Scale,
                YawDelta = look.x * mapping.Handedness,
                PitchDelta = look.y
            };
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
        }

    }
}
