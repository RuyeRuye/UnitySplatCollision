using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Viewer-style walking, including Held's synthetic floor and deferred wall attachment. Not a standard KCC.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-10), RequireComponent(typeof(SvoCapsuleShape))]
    public sealed class SvoCharacterController : SvoMotionController, ISvoNavigationController
    {
        [SerializeField] SvoCapsuleShape shape;
        [SerializeField, Min(0)] float eyeHeight = 1.3f;
        SvoWalkMotor motor;
        Vector2 move, look;
        float inputSpeedMultiplier = 1;
        bool jump;
        SvoWalkInput navigation;

        public SvoCapsuleShape Shape => shape != null ? shape : (shape = GetComponent<SvoCapsuleShape>());

        public SvoWalkMotor Motor => motor ??= new SvoWalkMotor();

        public override SvoMotionShape MotionShape => Shape;

        public override float NavigationSpeedScale => SpeedMultiplier * inputSpeedMultiplier;

        public ISvoNavigationSteering CreateNavigationSteering() => new SvoWalkNavigationSteering(this);

        public bool HasManualInput => move.sqrMagnitude > 1e-8f || look.sqrMagnitude > 1e-8f || jump;

        public Vector3 EyePosition => DrivenTransform?.position ?? default;

        public Vector3 CapsuleCenter => TryCaptureMotionFrame(out var mapping, out _) && IsInitialized ? mapping.ToWorldPoint(Motor.CapsuleCenter) : EyePosition;

        public Vector3 FootPosition => TryCaptureMotionFrame(out var mapping, out _) && IsInitialized ? mapping.ToWorldPoint(Motor.Position - new SvoVector3(0, Motor.EyeHeight, 0)) : EyePosition;

        protected override double Radius => Shape != null ? Shape.Radius : double.NaN;

        protected override double HalfSegment => Shape != null ? Shape.Height * .5 - Shape.Radius : double.NaN;

        protected override double EyeOffset => eyeHeight;

        protected override double CenterOffset => Shape != null ? Shape.Height * .5 - eyeHeight : double.NaN;

        protected override SvoVector3 Position => motor != null ? motor.Position : default;

        protected override SvoVector3 DisplayPosition => motor != null ? motor.DisplayPosition : default;

        protected override double Yaw => motor != null ? motor.Yaw : 0;

        protected override double Pitch => motor != null ? motor.Pitch : 0;

        protected override SvoCollisionEngagement Engagement => motor != null ? motor.Engagement : SvoCollisionEngagement.Unavailable;

        public void SetMoveInput(Vector2 axes)
        {
            if (!SvoCoordinateMapping.Finite(axes.x) || !SvoCoordinateMapping.Finite(axes.y))
                throw new ArgumentException("Invalid movement input.");
            move = Vector2.ClampMagnitude(axes, 1);
        }

        public override void AddLookDelta(Vector2 degrees)
        {
            if (!SvoCoordinateMapping.Finite(degrees.x) || !SvoCoordinateMapping.Finite(degrees.y))
                throw new ArgumentException("Invalid look input.");
            look += degrees;
        }

        public override void SetInputSpeedMultiplier(float multiplier)
        {
            if (!SvoCoordinateMapping.Finite(multiplier) || multiplier <= 0)
                throw new ArgumentException("Invalid input speed multiplier.");
            inputSpeedMultiplier = multiplier;
        }

        public void SetJumpHeld(bool held) => jump = held;

        public void SetNavigationInput(SvoWalkInput frame) => navigation = frame;

        public override void ClearInput()
        {
            move = look = Vector2.zero;
            jump = false;
            navigation = default;
            inputSpeedMultiplier = 1;
        }

        protected override void DiscardMotor() => motor = null;

        protected override void CreateMotor(ISvoCollision collision, float scale)
        {
            motor = new SvoWalkMotor();
            motor.ConfigureDimensions(Shape.Height, Shape.Radius, eyeHeight, 1.0 / scale);
            motor.Attach(collision);
        }

        protected override void EnterMotor(SvoVector3 position, double yaw, double pitch) => motor.Enter(position, yaw, pitch, false);

        protected override SvoVector3 AdjustPosition(SvoVector3 position, SvoMappingSnapshot mapping, in CollisionQueryScope scope)
        {
            var numeric = SvoMotionFrame.Numeric(mapping);
            var ray = new CollisionRayRequest(numeric.ToWorldPoint(position), -numeric.Y, 10);
            Require(scope.Raycast(ray, out var hit, out bool found));
            if (found && hit.Kind != CollisionHitKind.Containing)
                position = numeric.ToLocalPoint(hit.Point + numeric.Y * (eyeHeight + .2));
            return position;
        }

        protected override void UpdateMotor(float dt, SvoMappingSnapshot mapping)
        {
            var input = SvoWalkInput.FromAxes(move.x * -mapping.Handedness, move.y, jump, dt, SpeedMultiplier * inputSpeedMultiplier);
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
        }

    }
}
