using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Collision-ray or business-target automatic flight. Targets remain canonical when Root moves; never routes around obstacles.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-20)]
    public sealed class SvoClickToFly : MonoBehaviour, ISvoNavigation
    {
        [SerializeField] SvoFlyController controller;
        [SerializeField] Camera viewCamera;
        [SerializeField] SvoTargetMarkerStyle markerStyle = new SvoTargetMarkerStyle();
        SvoFlyController subscribed;
        readonly SvoFlySource targetSource = new SvoFlySource();
        readonly SvoTargetMarker marker = new SvoTargetMarker();
        SvoCollider source;
        SvoVector3 canonicalNormal;
        int version;

        /// <summary>Active automatic flight state.</summary>
        public bool IsNavigating => targetSource.IsActive;

        /// <summary>Most recent termination reason.</summary>
        public SvoNavigationResult LastResult => targetSource.LastResult;

        /// <summary>Mutable world-unit marker appearance.</summary>
        public SvoTargetMarkerStyle MarkerStyle => markerStyle;

        /// <summary>Raised once when an active flight completes or is cancelled.</summary>
        public event Action<SvoNavigationResult> Completed;

        /// <summary>Binds a controller and optional camera for FOV-dependent standoff.</summary>
        public void Configure(SvoFlyController flight, Camera camera = null)
        {
            if (subscribed != null)
            {
                subscribed.Teleported -= Cancel;
                subscribed.SetNavigationInput(default);
            }
            subscribed = null;

            Cancel();
            controller = flight;
            viewCamera = camera;

            FillMissingReferences();
            if (isActiveAndEnabled) RefreshSubscription();
        }

        void Reset() => FillMissingReferences();

        void OnValidate() { /* Subscription changes are reconciled on the main thread. */ }

        void FillMissingReferences()
        {
            if (controller == null) controller = GetComponent<SvoFlyController>();
            if (viewCamera == null && controller != null) viewCamera = controller.EyeTransform.GetComponent<Camera>();
        }

        void RefreshSubscription()
        {
            if (subscribed == controller) return;
            if (subscribed != null)
            {
                subscribed.Teleported -= Cancel;
                subscribed.SetNavigationInput(default);
            }

            Cancel();
            subscribed = controller;
            if (subscribed != null) subscribed.Teleported += Cancel;
        }

        void OnEnable() { FillMissingReferences(); RefreshSubscription(); }

        void OnDisable()
        {
            if (subscribed != null)
            {
                subscribed.Teleported -= Cancel;
                subscribed.SetNavigationInput(default);
            }
            subscribed = null;

            Cancel();
            marker.Dispose();
        }

        /// <summary>Picks an SVO surface. A ray inside solid uses its exit, not a fake t=0 surface.</summary>
        public bool TryNavigate(Ray ray, float maxDistance = float.PositiveInfinity, float speedMultiplier = 1)
        {
            if (controller == null || !controller.isActiveAndEnabled || controller.IsPaused || controller.CollisionSource == null || !controller.CollisionSource.Raycast(ray, out var hit, maxDistance, true))
                return false;
            var normal = controller.CollisionSource.EstimateSurfaceNormal(hit.Point, hit.ExitSolid ? -ray.direction : ray.direction);
            return TryNavigateTo(hit.Point, normal, speedMultiplier);
        }

        /// <summary>Converts a screen point to an eye-origin ray for perspective cameras.</summary>
        public bool TryNavigateFromScreen(Camera camera, Vector2 point, float speedMultiplier = 1)
        {
            if (camera == null)
                return false;
            viewCamera = camera;
            var ray = camera.ScreenPointToRay(point);
            if (!camera.orthographic)
                ray = new Ray(camera.transform.position, ray.direction.normalized);
            return TryNavigate(ray, camera.farClipPlane, speedMultiplier);
        }

        /// <summary>Starts flight toward a finite business world point, stopping at FOV standoff rather than entering the surface.</summary>
        public bool TryNavigateTo(Vector3 point, Vector3 normal, float speedMultiplier = 1)
        {
            if (!isActiveAndEnabled || controller == null || !controller.isActiveAndEnabled || controller.IsPaused || controller.CollisionSource == null || !SvoCoordinateMapping.Finite(point) || !SvoCoordinateMapping.Finite(normal) || !SvoCoordinateMapping.Finite(speedMultiplier) || speedMultiplier <= 0 || !controller.CollisionSource.TryGetInstance(out var i))
                return false;
            source = controller.CollisionSource;
            version = source.DataVersion;
            targetSource.NavigateTo(i.Mapping.ToCanonicalPoint(point), speedMultiplier);
            canonicalNormal = i.Mapping.ToCanonicalDirection(normal).Normalized;
            if (canonicalNormal.LengthSquared < .1)
                canonicalNormal = new SvoVector3(0, 1, 0);

            Draw(i.Mapping);
            return true;
        }

        /// <summary>Clears target and queued flight deltas; does not teleport.</summary>
        public void Cancel()
        {
            bool active = targetSource.IsActive;
            targetSource.Cancel();
            if (controller != null)
                controller.SetNavigationInput(default);
            marker.Hide();
            if (active)
                Completed?.Invoke(SvoNavigationResult.Cancelled);
        }

        void Update()
        {
            RefreshSubscription();
            if (!targetSource.IsActive)
                return;
            if (controller == null || !controller.isActiveAndEnabled || controller.IsPaused || controller.HasManualInput || source == null || source != controller.CollisionSource || source.DataVersion != version || !source.TryGetInstance(out var i))
            {
                Cancel();
                return;
            }
            if (!controller.IsInitialized)
                return;
            var frame = targetSource.Update(Time.deltaTime, controller.Motor.Position, controller.Motor.Yaw, controller.Motor.Pitch, viewCamera != null ? viewCamera.fieldOfView : 90, 1.0 / i.Mapping.Scale, controller.NavigationSpeedScale);
            controller.SetNavigationInput(frame);
            if (targetSource.IsActive)
                Draw(i.Mapping);
            else
            {
                marker.Hide();
                Completed?.Invoke(targetSource.LastResult);
            }
        }

        void Draw(SvoMappingSnapshot mapping) => marker.Show(mapping.ToWorldPoint(targetSource.Target), mapping.ToWorldNormal(canonicalNormal), markerStyle);
    }
}
