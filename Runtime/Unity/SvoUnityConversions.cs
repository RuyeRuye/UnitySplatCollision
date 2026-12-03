using UnityEngine;

namespace SplatCollision
{
    /// <summary>Component-wise numeric conversions only. These do not change axes, units or coordinate spaces.</summary>
    public static class SvoUnityConversions
    {
        /// <summary>Copies Unity float components to doubles, without a coordinate transform.</summary>
        public static SvoVector3 ToSvoVector3(this Vector3 value) => new SvoVector3(value.x, value.y, value.z);

        /// <summary>Copies doubles to Unity floats. Precision is reduced; out-of-range values may become infinity.</summary>
        public static Vector3 ToVector3(this SvoVector3 value) => new Vector3((float)value.X, (float)value.Y, (float)value.Z);

        /// <summary>Creates a world-space request, normalizing direction. No canonical-axis conversion is applied.</summary>
        /// <param name="ray">World-space ray; direction must be finite and nonzero.</param>
        /// <param name="maxDistance">Nonnegative world distance, not a ray parameter; infinity is allowed.</param>
        /// <param name="exitSolid">Requests a solid exit; combined-source exits may be Unsupported.</param>
        /// <param name="needNormal">Resolves the winning normal within the operation.</param>
        public static CollisionRayRequest ToCollisionRayRequest(this Ray ray, double maxDistance = double.PositiveInfinity,
            bool exitSolid = false, bool needNormal = false) =>
            new CollisionRayRequest(ray.origin.ToSvoVector3(), ray.direction.ToSvoVector3(), maxDistance, exitSolid, needNormal);

        /// <summary>Converts to a Unity ray; query flags and maximum distance are not part of Unity Ray.</summary>
        public static Ray ToRay(this CollisionRayRequest request) => new Ray(request.Origin.ToVector3(), request.Direction.ToVector3());

        /// <summary>Copies a world AABB without transforming coordinates.</summary>
        public static CollisionBounds ToCollisionBounds(this Bounds bounds) => new CollisionBounds(bounds.min.ToSvoVector3(), bounds.max.ToSvoVector3());
    }
}
