using UnityEngine;

namespace SplatCollision
{
    /// <summary>Optional target-steering capability, independent of the movement-axis protocol.</summary>
    public interface ISvoNavigationController : ISvoRoamingController
    {
        bool HasManualInput
        {
            get;
        }

        /// <summary>Creates independent target state for one navigator, which owns its lifetime.</summary>
        ISvoNavigationSteering CreateNavigationSteering();
    }

    /// <summary>Mode-specific target input generation. Picking, anchoring and markers belong to the navigator.</summary>
    public interface ISvoNavigationSteering
    {
        bool IsActive
        {
            get;
        }

        SvoNavigationResult LastResult
        {
            get;
        }

        bool Begin(Vector3 worldPoint, float speedMultiplier);

        void Tick(float deltaTime, Vector3 worldPoint, float fieldOfView);

        /// <summary>Clears target and queued navigation input without querying geometry.</summary>
        void Cancel();
    }

    internal sealed class SvoWalkNavigationSteering : ISvoNavigationSteering
    {
        readonly SvoCharacterController controller;
        readonly SvoWalkSource source = new SvoWalkSource();

        internal SvoWalkNavigationSteering(SvoCharacterController controller)
        {
            this.controller = controller;
        }

        public bool IsActive => source.IsActive;

        public SvoNavigationResult LastResult => source.LastResult;

        public bool Begin(Vector3 worldPoint, float speedMultiplier)
        {
            if (!controller.TryCaptureMotionFrame(out var mapping, out _))
                return false;

            source.NavigateTo(mapping.ToCanonicalPoint(worldPoint), speedMultiplier);
            return true;
        }

        public void Tick(float deltaTime, Vector3 worldPoint, float fieldOfView)
        {
            if (!controller.TryCaptureMotionFrame(out var mapping, out _))
            {
                Cancel();
                return;
            }

            var drift = source.Target - mapping.ToCanonicalPoint(worldPoint);
            var input = source.Update(deltaTime, controller.Motor.DisplayPosition + drift,
                controller.Motor.Yaw, 1.0 / mapping.Scale, controller.NavigationSpeedScale);
            controller.SetNavigationInput(input);
        }

        public void Cancel()
        {
            source.Cancel();
            if (controller != null)
                controller.SetNavigationInput(default);
        }
    }

    internal sealed class SvoFlyNavigationSteering : ISvoNavigationSteering
    {
        readonly SvoFlyController controller;
        readonly SvoFlySource source = new SvoFlySource();

        internal SvoFlyNavigationSteering(SvoFlyController controller)
        {
            this.controller = controller;
        }

        public bool IsActive => source.IsActive;

        public SvoNavigationResult LastResult => source.LastResult;

        public bool Begin(Vector3 worldPoint, float speedMultiplier)
        {
            if (!controller.TryCaptureMotionFrame(out var mapping, out _))
                return false;

            source.NavigateTo(mapping.ToCanonicalPoint(worldPoint), speedMultiplier);
            return true;
        }

        public void Tick(float deltaTime, Vector3 worldPoint, float fieldOfView)
        {
            if (!controller.TryCaptureMotionFrame(out var mapping, out _))
            {
                Cancel();
                return;
            }

            var drift = source.Target - mapping.ToCanonicalPoint(worldPoint);
            var input = source.Update(deltaTime, controller.Motor.Position + drift,
                controller.Motor.Yaw, controller.Motor.Pitch, fieldOfView,
                1.0 / mapping.Scale, controller.NavigationSpeedScale);
            controller.SetNavigationInput(input);
        }

        public void Cancel()
        {
            source.Cancel();
            if (controller != null)
                controller.SetNavigationInput(default);
        }
    }
}
