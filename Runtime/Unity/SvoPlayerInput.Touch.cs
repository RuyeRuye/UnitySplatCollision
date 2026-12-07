using UnityEngine;
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem.EnhancedTouch;
using EnhancedTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using InputSystemTouchPhase = UnityEngine.InputSystem.TouchPhase;
#endif

namespace SplatCollision
{
    public sealed partial class SvoPlayerInput
    {
        const float TouchTapSeconds = .35f;
        const float TouchDragFraction = .008f;
        const float TouchDegreesPerShortSide = 150;

        int? touchId;
        Vector2 touchStart, touchLast;
        float touchStartedAt;
        bool touchDragged, suppressMouseUntilUp;

        static void EnableTouchInput()
        {
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            EnhancedTouchSupport.Enable();
#endif
        }

        static void DisableTouchInput()
        {
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            EnhancedTouchSupport.Disable();
#endif
        }

        internal bool ProcessTouches()
        {
            bool trackedTouchSeen = false;
            int count = 0;
            float shortSide = Mathf.Max(1, Mathf.Min(Screen.width, Screen.height));
            float now = Time.unscaledTime;
#if SPLAT_COLLISION_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var touches = EnhancedTouch.activeTouches;
            count = touches.Count;
            for (int i = 0; i < count; i++)
            {
                var touch = touches[i];
                trackedTouchSeen |= ProcessTouch(touch.touchId, touch.screenPosition,
                    touch.phase == InputSystemTouchPhase.Began, touch.phase == InputSystemTouchPhase.Ended,
                    touch.phase == InputSystemTouchPhase.Canceled, now, shortSide);
            }
#elif ENABLE_LEGACY_INPUT_MANAGER
            count = Input.touchCount;
            for (int i = 0; i < count; i++)
            {
                var touch = Input.GetTouch(i);
                trackedTouchSeen |= ProcessTouch(touch.fingerId, touch.position,
                    touch.phase == TouchPhase.Began, touch.phase == TouchPhase.Ended,
                    touch.phase == TouchPhase.Canceled, now, shortSide);
            }
#endif
            if (!trackedTouchSeen)
                touchId = null;
            return count != 0;
        }

        internal bool ProcessTouch(int id, Vector2 position, bool began, bool ended, bool cancelled, float now, float shortSide)
        {
            if (began)
            {
                if (touchId.HasValue || IsPointerBlockedAt?.Invoke(position) == true)
                    return touchId == id;

                touchId = id;
                touchStart = touchLast = position;
                touchStartedAt = now;
                touchDragged = false;
                return true;
            }
            if (touchId != id)
                return false;
            if (cancelled)
            {
                touchId = null;
                return true;
            }

            float slop = TouchDragFraction * shortSide;
            touchDragged |= (position - touchStart).sqrMagnitude > slop * slop;
            if (touchDragged)
            {
                var delta = (position - touchLast) * (TouchDegreesPerShortSide / shortSide);
                if (delta.sqrMagnitude > 0)
                    Look(new Vector2(delta.x, invertY ? -delta.y : delta.y));
            }
            touchLast = position;
            if (ended)
            {
                touchId = null;
                if (!touchDragged && now - touchStartedAt <= TouchTapSeconds && viewCamera != null &&
                    IsPointerBlockedAt?.Invoke(position) != true)
                    Navigation?.TryNavigateFromScreen(viewCamera, position);
            }
            return true;
        }
    }
}
