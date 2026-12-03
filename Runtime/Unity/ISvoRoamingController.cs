using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Common Unity lifecycle for different locomotion backends; motor inputs remain mode-specific.</summary>
    public interface ISvoRoamingController
    {
        /// <summary>Optional motion anchor; null means explicit world space.</summary>
        SvoMotionFrame MotionFrame { get; }

        /// <summary>Captures motion coordinates independently of every environment provider.</summary>
        bool TryCaptureMotionFrame(out SvoMappingSnapshot mapping, out string error);

        /// <summary>World pose output and self-exclusion root; its origin is the motor eye. Null if unavailable.</summary>
        Transform DrivenTransform { get; }

        /// <summary>Whether current data and body dimensions have been entered.</summary>
        bool IsInitialized { get; }

        /// <summary>Explicit UI pause state.</summary>
        bool IsPaused { get; }

        /// <summary>Business speed times the live input modifier, excluding per-target speed.</summary>
        float NavigationSpeedScale { get; }

        /// <summary>Whether the current driven object and motion frame have a captured spawn.</summary>
        bool HasSpawn { get; }

        /// <summary>Successful teleport notification for navigation cancellation.</summary>
        event Action Teleported;

        /// <summary>Enters ready data and dimensions without advancing time; works while paused.</summary>
        bool TryInitialize();

        /// <summary>Clears transient manual and navigation input.</summary>
        void ClearInput();

        /// <summary>Changes pause state, clearing motion only when the state changes.</summary>
        void SetPaused(bool value);

        /// <summary>Sets the live positive input speed modifier.</summary>
        void SetInputSpeedMultiplier(float multiplier);

        /// <summary>Queues consumed-once look degrees.</summary>
        void AddLookDelta(Vector2 degrees);

        /// <summary>Validates and teleports, optionally finding an adjusted spawn.</summary>
        bool TryTeleport(Pose pose, bool adjustPosition = true);

        /// <summary>Replaces spawn with the current initialized pose.</summary>
        bool CaptureSpawn();

        /// <summary>Restores the captured motion-frame-relative spawn; failure does not teleport.</summary>
        bool TryResetToSpawn(bool adjustPosition = false);
    }

    /// <summary>Common target lifecycle; this is straight-line steering, not route planning.</summary>
    public interface ISvoNavigation
    {
        /// <summary>Whether a target is active.</summary>
        bool IsNavigating { get; }

        /// <summary>Latest termination reason.</summary>
        SvoNavigationResult LastResult { get; }

        /// <summary>Raised once per active target completion.</summary>
        event Action<SvoNavigationResult> Completed;

        /// <summary>Starts steering toward a world point with a persistent business multiplier.</summary>
        bool TryNavigateTo(Vector3 point, Vector3 normal, float speedMultiplier = 1);

        /// <summary>Picks from a screen point and starts steering.</summary>
        bool TryNavigateFromScreen(Camera camera, Vector2 point, float speedMultiplier = 1);

        /// <summary>Cancels steering without teleporting.</summary>
        void Cancel();
    }
}
