using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Shared picking, anchoring and target lifecycle. Steering is supplied by the controller.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-20)]
    public sealed class SvoClickNavigation : MonoBehaviour, ISvoNavigation
    {
        [SerializeField, Tooltip("Component implementing ISvoNavigationController.")] MonoBehaviour controller;
        [SerializeField] Camera viewCamera;
        [SerializeField] bool showTargetMarker = true;
        [SerializeField] SvoTargetMarkerStyle markerStyle = new SvoTargetMarkerStyle();

        MonoBehaviour boundComponent;
        ISvoNavigationController bound;
        ISvoNavigationSteering steering;
        SvoNavigationAnchor targetAnchor = new SvoNavigationAnchor();
        SvoNavigationAnchor candidateAnchor = new SvoNavigationAnchor();
        readonly SvoTargetMarker marker = new SvoTargetMarker();
        SvoNavigationResult lastResult;
        SvoMotionBinding targetBinding;

        public SvoTargetMarkerStyle MarkerStyle => markerStyle;

        public ISvoNavigationController Controller => boundComponent != null ? bound : null;

        public bool IsNavigating => steering != null && steering.IsActive;

        public SvoNavigationResult LastResult => lastResult;

        public event Action<SvoNavigationResult> Completed;

        public void Configure(ISvoNavigationController target, Camera camera = null)
        {
            viewCamera = camera;
            SetController(target);
        }

        /// <summary>Rebinds steering without discarding an explicitly configured view camera.</summary>
        public void SetController(ISvoNavigationController target)
        {
            if (target != null && !(target is MonoBehaviour))
                throw new ArgumentException("Navigation controllers must be MonoBehaviour components.", nameof(target));

            Unbind();
            controller = target as MonoBehaviour;
            if (isActiveAndEnabled)
                RefreshBinding();
        }

        void Reset()
        {
            // Infer only an unambiguous local capability, never a scene-wide source or motion mode.
            MonoBehaviour candidate = null;
            foreach (var component in GetComponents<MonoBehaviour>())
            {
                if (!(component is ISvoNavigationController))
                    continue;
                if (candidate != null)
                    return;

                candidate = component;
            }
            controller = candidate;
        }

        void OnEnable() => RefreshBinding();

        void OnDisable()
        {
            Unbind();
            marker.Dispose();
        }

        void RefreshBinding()
        {
            if (boundComponent == controller && (controller == null || bound != null))
                return;

            Unbind();
            if (controller == null || !(controller is ISvoNavigationController capability))
                return;

            boundComponent = controller;
            bound = capability;
            steering = bound.CreateNavigationSteering();
            bound.Teleported += Cancel;
        }

        void Unbind()
        {
            Cancel();
            if (bound != null)
                bound.Teleported -= Cancel;

            steering = null;
            bound = null;
            boundComponent = null;
        }

        bool Ready => isActiveAndEnabled && boundComponent != null &&
            boundComponent.isActiveAndEnabled && bound != null && !bound.IsPaused && steering != null;

        public bool TryNavigate(Ray ray, float maxDistance = float.PositiveInfinity, float speedMultiplier = 1)
        {
            RefreshBinding();
            if (!Ready || !ValidSpeed(speedMultiplier))
                return false;
            var controller = bound;
            var binding = SvoMotionBinding.Capture(controller);
            if (binding.Driven == null ||
                !candidateAnchor.Pick(ray, maxDistance, binding.Driven.gameObject, out var point, out _))
                return false;
            if (!Ready || !ReferenceEquals(controller, bound) || !binding.Matches(SvoMotionBinding.Capture(controller)) ||
                !steering.Begin(point, speedMultiplier))
                return false;

            var previousAnchor = targetAnchor;
            targetAnchor = candidateAnchor;
            candidateAnchor = previousAnchor;
            targetBinding = binding;
            lastResult = SvoNavigationResult.None;
            UpdateMarker();
            return true;
        }

        public bool TryNavigateFromScreen(Camera camera, Vector2 screenPoint, float speedMultiplier = 1)
        {
            if (camera == null)
                return false;

            var ray = camera.ScreenPointToRay(screenPoint);
            if (!camera.orthographic)
                ray = new Ray(camera.transform.position, ray.direction.normalized);

            if (!TryNavigate(ray, camera.farClipPlane, speedMultiplier))
                return false;

            viewCamera = camera;
            return true;
        }

        public bool TryNavigateTo(Vector3 point, Vector3 normal, float speedMultiplier = 1) =>
            TryNavigateTo(point, normal, speedMultiplier, null);

        /// <summary>Null target anchor means world space, independently of the motion frame.</summary>
        public bool TryNavigateTo(Vector3 point, Vector3 normal, float speedMultiplier, Transform anchor)
        {
            RefreshBinding();
            if (!Ready || !ValidSpeed(speedMultiplier) ||
                !SvoCoordinateMapping.Finite(point) || !SvoCoordinateMapping.Finite(normal))
                return false;
            var binding = SvoMotionBinding.Capture(bound);
            if (binding.Driven == null || !steering.Begin(point, speedMultiplier))
                return false;

            targetAnchor.Set(point, normal, anchor);
            targetBinding = binding;
            lastResult = SvoNavigationResult.None;
            UpdateMarker();
            return true;
        }

        static bool ValidSpeed(float value) => SvoCoordinateMapping.Finite(value) && value > 0;

        public void Cancel()
        {
            bool active = IsNavigating;
            steering?.Cancel();
            targetBinding = default;
            marker.Hide();
            if (!active)
                return;

            lastResult = SvoNavigationResult.Cancelled;
            Completed?.Invoke(lastResult);
        }

        void Update()
        {
            RefreshBinding();
            if (!IsNavigating)
                return;

            if (!Ready || bound.HasManualInput ||
                !targetAnchor.TryGet(out var point, out _) ||
                !bound.TryCaptureMotionFrame(out _, out _) || targetBinding.Driven == null ||
                !targetBinding.Matches(SvoMotionBinding.Capture(bound)))
            {
                Cancel();
                return;
            }
            if (!bound.IsInitialized)
                return;

            var camera = viewCamera != null ? viewCamera : targetBinding.Driven.GetComponent<Camera>();
            steering.Tick(Time.deltaTime, point, camera != null ? camera.fieldOfView : 90);
            if (IsNavigating)
            {
                UpdateMarker();
                return;
            }

            marker.Hide();
            lastResult = steering.LastResult;
            Completed?.Invoke(lastResult);
        }

        void UpdateMarker()
        {
            if (showTargetMarker && targetAnchor.TryGet(out var point, out var normal))
                marker.Show(point, normal, markerStyle);
            else
                marker.Hide();
        }
    }
}
