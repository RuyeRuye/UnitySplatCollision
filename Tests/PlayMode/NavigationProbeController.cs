using System;
using UnityEngine;

namespace SplatCollision.Tests
{
    // A third locomotion implementation: deliberately neither Walk nor Fly.
    public sealed class NavigationProbeController : MonoBehaviour, ISvoNavigationController
    {
        public SvoMotionFrame MotionFrame => null;

        public Transform DrivenOverride { get; set; }

        public Transform DrivenTransform => DrivenOverride != null ? DrivenOverride : transform;

        public bool IsInitialized => true;

        public bool IsPaused
        {
            get; private set;
        }

        public float NavigationSpeedScale => 1;

        public bool HasSpawn => false;

        public bool HasManualInput
        {
            get; set;
        }

        public event Action Teleported;

        public ProbeSteering Steering
        {
            get; private set;
        }

        public bool TryCaptureMotionFrame(out SvoMappingSnapshot mapping, out string error) =>
            SvoMotionFrame.Capture(null, out mapping, out error);

        public ISvoNavigationSteering CreateNavigationSteering() => Steering = new ProbeSteering();

        public bool TryInitialize() => true;

        public void ClearInput() => HasManualInput = false;

        public void SetPaused(bool value) => IsPaused = value;

        public void SetInputSpeedMultiplier(float multiplier)
        {
        }

        public void AddLookDelta(Vector2 degrees)
        {
        }

        public bool TryTeleport(Pose pose, bool adjustPosition = true)
        {
            Teleported?.Invoke();
            return true;
        }

        public bool CaptureSpawn() => false;

        public bool TryResetToSpawn(bool adjustPosition = false) => false;

        public sealed class ProbeSteering : ISvoNavigationSteering
        {
            public bool IsActive
            {
                get; private set;
            }

            public SvoNavigationResult LastResult
            {
                get; private set;
            }

            public Vector3 Point;
            public float FieldOfView;
            public int Ticks, Cancels;
            public bool Complete, Reject;

            public bool Begin(Vector3 worldPoint, float speedMultiplier)
            {
                if (Reject)
                    return false;

                Point = worldPoint;
                IsActive = true;
                LastResult = SvoNavigationResult.None;
                return true;
            }

            public void Tick(float deltaTime, Vector3 worldPoint, float fieldOfView)
            {
                Ticks++;
                FieldOfView = fieldOfView;
                Point = worldPoint;
                if (!Complete)
                    return;

                IsActive = false;
                LastResult = SvoNavigationResult.Arrived;
            }

            public void Cancel()
            {
                Cancels++;
                IsActive = false;
                LastResult = SvoNavigationResult.Cancelled;
            }
        }
    }
}
