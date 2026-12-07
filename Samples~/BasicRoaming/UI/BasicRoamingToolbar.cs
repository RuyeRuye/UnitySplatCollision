using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace SplatCollision.Samples
{
    public sealed class BasicRoamingToolbar : MonoBehaviour
    {
        const float StandingEyeHeight = 1.3f;

        [SerializeField] SvoCollider room;
        [SerializeField] SvoCharacterController walking;
        [SerializeField] SvoRoamingController roaming;
        [SerializeField] SvoPlayerInput playerInput;
        [SerializeField] RectTransform panel;
        [SerializeField] TMPro.TextMeshProUGUI modeLabel;
        [SerializeField] TMPro.TextMeshProUGUI status;
        [SerializeField] BaseInputModule legacyInput;
        [SerializeField] BaseInputModule newInput;
        readonly SvoPlacementContext placement = new SvoPlacementContext();
        Func<Vector2, bool> previousPointerBlock;

        void Awake()
        {
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            SetInputModule(newInput);
#elif ENABLE_LEGACY_INPUT_MANAGER
            SetInputModule(legacyInput);
#endif
        }

        void SetInputModule(BaseInputModule active)
        {
            if (legacyInput != null) legacyInput.enabled = legacyInput == active;
            if (newInput != null) newInput.enabled = newInput == active;
        }

        void OnEnable()
        {
            previousPointerBlock = playerInput.IsPointerBlockedAt;
            playerInput.IsPointerBlockedAt = IsPointerBlocked;
            roaming.ModeChanged += UpdateModeLabel;
            UpdateModeLabel(roaming.Mode);
        }

        void OnDisable()
        {
            if (roaming != null) roaming.ModeChanged -= UpdateModeLabel;
            if (playerInput != null && playerInput.IsPointerBlockedAt == IsPointerBlocked)
                playerInput.IsPointerBlockedAt = previousPointerBlock;
            previousPointerBlock = null;
        }

        bool IsPointerBlocked(Vector2 position) =>
            previousPointerBlock?.Invoke(position) == true ||
            (panel != null && panel.gameObject.activeInHierarchy && RectTransformUtility.RectangleContainsScreenPoint(panel, position));

        void UpdateModeLabel(SvoRoamingMode mode) =>
            modeLabel.text = mode == SvoRoamingMode.Walk ? "Walk: switch to Fly" : "Fly: switch to Walk";

        public void ToggleMode()
        {
            var next = roaming.Mode == SvoRoamingMode.Walk ? SvoRoamingMode.Fly : SvoRoamingMode.Walk;
            status.text = roaming.TrySetMode(next) ? "" : $"Could not switch to {next}.";
        }

        public void TeleportNearCenter()
        {
            var driven = roaming.DrivenTransform;
            if (driven == null || roaming.ActiveController == null || !room.IsReady ||
                !room.TryGetInstance(out var instance) || walking.Shape == null)
            {
                status.text = "Roaming or collision data is not ready.";
                return;
            }

            var grid = instance.Data.Metadata;
            var size = (grid.GridMax - grid.GridMin) * instance.Mapping.Scale;
            float verticalRange = (float)(size.Y * .5);
            float radius = (float)(Math.Sqrt(size.X * size.X + size.Z * size.Z) * .5);
            var request = new SvoWorldPlacementRequest(instance.WorldBounds.center, radius, verticalRange, verticalRange,
                SvoPlacementKind.Standable, height: walking.Shape.Height, bodyRadius: walking.Shape.Radius,
                eyeHeight: StandingEyeHeight);
            var result = room.FindPlacement(placement, request);
            if (result.Search.Status != SvoPlacementStatus.Found)
            {
                status.text = $"No teleport: {result.Search.Status}.";
                return;
            }

            var pose = new Pose(result.EyePosition, driven.rotation);
            status.text = roaming.TryTeleport(pose, adjustPosition: false) ? "Teleported near room center." : "Teleport rejected.";
        }
    }
}
