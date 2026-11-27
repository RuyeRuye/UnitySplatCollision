using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>SVO-picked or business-target horizontal walking; no pathfinding.</summary>
    [DisallowMultipleComponent, DefaultExecutionOrder(-20)]
    public sealed class SvoClickToMove : MonoBehaviour, ISvoNavigation
    {
        [SerializeField] SvoCharacterController character;
        [SerializeField] bool showTargetMarker = true;
        [SerializeField] SvoTargetMarkerStyle markerStyle = new SvoTargetMarkerStyle();

        SvoCharacterController subscribed;
        readonly SvoWalkSource targetSource = new SvoWalkSource();
        SvoCollider source;
        int version;
        SvoVector3 canonicalNormal;
        readonly SvoTargetMarker marker = new SvoTargetMarker();

        /// <summary>Mutable world-unit marker style; edits are reflected on the next active frame.</summary>
        public SvoTargetMarkerStyle MarkerStyle => markerStyle;

        /// <summary>Whether target steering remains active.</summary>
        public bool IsNavigating => targetSource.IsActive;

        /// <summary>Most recent target completion reason.</summary>
        public SvoNavigationResult LastResult => targetSource.LastResult;

        /// <summary>Raised once when an active target completes or cancels.</summary>
        public event Action<SvoNavigationResult> Completed;

        /// <summary>Binds source and scene collaborators; resets input/lifecycle state for the next update.</summary>
        public void Configure(SvoCharacterController controller)
        {
            if (subscribed != null)
            {
                subscribed.Teleported -= Cancel;
                subscribed.SetNavigationInput(default);
            }
            subscribed = null;

            Cancel();
            character = controller;

            FillMissingReferences();
            if (isActiveAndEnabled) RefreshSubscription();
        }

        void Reset() => FillMissingReferences();

        void OnValidate() { /* Subscription changes are reconciled on the main thread. */ }

        void FillMissingReferences()
        {
            if (character == null) character = GetComponent<SvoCharacterController>();
        }

        void RefreshSubscription()
        {
            if (subscribed == character) return;
            if (subscribed != null)
            {
                subscribed.Teleported -= Cancel;
                subscribed.SetNavigationInput(default);
            }

            Cancel();
            subscribed = character;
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
            ReleaseMarker();
        }

        /// <summary>Picks an SVO surface; inside-solid rays use their exit.</summary>
        public bool TryNavigate(Ray ray, float maxDistance = float.PositiveInfinity, float speedMultiplier = 1)
        {
            if (character == null || !character.isActiveAndEnabled || character.IsPaused || character.CollisionSource == null || !character.CollisionSource.Raycast(ray, out var h, maxDistance, true))
                return false;
            var normal = character.CollisionSource.EstimateSurfaceNormal(h.Point, h.ExitSolid ? -ray.direction : ray.direction);
            return TryNavigateTo(h.Point, normal, speedMultiplier);
        }

        /// <summary>Creates an eye-origin perspective ray and tries target navigation.</summary>
        public bool TryNavigateFromScreen(Camera camera, Vector2 screenPoint, float speedMultiplier = 1)
        {
            if (camera == null)
                return false;
            var ray = camera.ScreenPointToRay(screenPoint);
            if (!camera.orthographic)
                ray = new Ray(camera.transform.position, ray.direction.normalized);
            return TryNavigate(ray, camera.farClipPlane, speedMultiplier);
        }

        /// <summary>Starts steering to a finite world target, retaining canonical position under Root motion.</summary>
        public bool TryNavigateTo(Vector3 worldPoint, Vector3 worldNormal, float speedMultiplier = 1)
        {
            if (!isActiveAndEnabled || character == null || !character.isActiveAndEnabled || character.IsPaused || character.CollisionSource == null || !SvoCoordinateMapping.Finite(worldPoint) || !SvoCoordinateMapping.Finite(worldNormal) || !SvoCoordinateMapping.Finite(speedMultiplier) || speedMultiplier <= 0 || !character.CollisionSource.TryGetInstance(out var i))
                return false;
            source = character.CollisionSource;
            version = source.DataVersion;
            targetSource.NavigateTo(i.Mapping.ToCanonicalPoint(worldPoint), speedMultiplier);
            canonicalNormal = i.Mapping.ToCanonicalDirection(worldNormal).Normalized;
            if (canonicalNormal.LengthSquared < .1)
                canonicalNormal = new SvoVector3(0, 1, 0);

            UpdateMarker(i.Mapping);
            return true;
        }

        /// <summary>Cancels target steering and queued navigation input.</summary>
        public void Cancel()
        {
            Stop(SvoNavigationResult.Cancelled);
        }

        void Stop(SvoNavigationResult reason)
        {
            bool wasActive = targetSource.IsActive;
            targetSource.Cancel(reason);
            if (character != null)
                character.SetNavigationInput(default);
            marker.Hide();
            if (wasActive)
                Completed?.Invoke(reason);
        }

        void Update()
        {
            RefreshSubscription();
            if (!targetSource.IsActive)
                return;
            if (character == null || character.IsPaused || !character.isActiveAndEnabled || character.HasManualInput || source == null || source != character.CollisionSource || source.DataVersion != version || !source.TryGetInstance(out var i))
            {
                Cancel();
                return;
            }
            if (!character.IsInitialized)
                return;
            var frame = targetSource.Update(Time.deltaTime, character.Motor.DisplayPosition, character.Motor.Yaw, 1.0 / i.Mapping.Scale, character.NavigationSpeedScale);
            character.SetNavigationInput(frame);
            if (!targetSource.IsActive)
            {
                marker.Hide();
                Completed?.Invoke(targetSource.LastResult);
            }
            else
                UpdateMarker(i.Mapping);
        }

        void UpdateMarker(SvoMappingSnapshot mapping)
        {
            if (!showTargetMarker)
            {
                marker.Hide();
                return;
            }
            marker.Show(mapping.ToWorldPoint(targetSource.Target), mapping.ToWorldNormal(canonicalNormal), markerStyle);
        }

        void ReleaseMarker() => marker.Dispose();
    }
}
