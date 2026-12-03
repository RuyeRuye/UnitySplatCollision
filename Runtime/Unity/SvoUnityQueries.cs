using UnityEngine;

namespace SplatCollision
{
    /// <summary>Unity conveniences over the numerical protocol. Failure states are never collapsed to a miss.</summary>
    public static class SvoUnityQueries
    {
        /// <summary>Queries a world ray in a caller-owned synchronous scope. Only Complete makes found/hit authoritative.</summary>
        /// <param name="scope">Live scope; the caller must dispose it.</param>
        /// <param name="ray">World-space ray, not canonical space.</param>
        /// <param name="hit">Winning hit when Complete and found is true.</param>
        /// <param name="found">False is a proven miss only when status is Complete.</param>
        /// <param name="maxDistance">Nonnegative world distance; infinity is allowed.</param>
        /// <param name="exitSolid">Requests a solid exit; combined-source exits may be Unsupported.</param>
        /// <param name="needNormal">Resolves the winning normal within the scope.</param>
        public static CollisionQueryStatus Raycast(this CollisionQueryScope scope, Ray ray, out CollisionHit hit, out bool found,
            double maxDistance = double.PositiveInfinity, bool exitSolid = false, bool needNormal = false) =>
            scope.Raycast(ray.ToCollisionRayRequest(maxDistance, exitSolid, needNormal), out hit, out found);

        /// <summary>One-shot world ray query. Owns/disposes its scope and resolves normals by default.</summary>
        /// <remarks>Returned geometry/feature values may be read after return, but deferred GetNormal cannot use the disposed scope.
        /// Null filter means All; explicitly supplying a zero layer mask still means no layers.</remarks>
        public static CollisionQueryStatus Raycast(this CollisionContext context, Ray ray, out CollisionHit hit, out bool found,
            double maxDistance = double.PositiveInfinity, CollisionFilter? filter = null, bool exitSolid = false, bool needNormal = true)
        {
            using var scope = context.BeginQuery(filter ?? CollisionFilter.All);
            return scope.Raycast(ray, out hit, out found, maxDistance, exitSolid, needNormal);
        }

        /// <summary>Tests strict world-sphere overlap. Touching alone is not overlap; inspect status before overlap.</summary>
        public static CollisionQueryStatus QuerySphere(this CollisionQueryScope scope, Vector3 center, double radius, out bool overlap) =>
            scope.QueryOverlap(new CollisionShape(center.ToSvoVector3(), radius), out overlap);

        /// <summary>Tests strict world-capsule overlap. HalfSegment excludes both hemispherical caps.</summary>
        public static CollisionQueryStatus QueryCapsule(this CollisionQueryScope scope, Vector3 center, Vector3 axis,
            double radius, double halfSegment, out bool overlap) =>
            scope.QueryOverlap(new CollisionShape(center.ToSvoVector3(), radius, axis.ToSvoVector3(), halfSegment), out overlap);

        /// <summary>Resolves a world sphere. Complete alone does not prove convergence; inspect Converged and residual fields.</summary>
        public static CollisionResolveResult ResolveSphere(this CollisionQueryScope scope, Vector3 center, double radius) =>
            scope.Resolve(new CollisionShape(center.ToSvoVector3(), radius));

        /// <summary>Resolves a world capsule; axis support depends on the backend. HalfSegment excludes caps.</summary>
        public static CollisionResolveResult ResolveCapsule(this CollisionQueryScope scope, Vector3 center, Vector3 axis,
            double radius, double halfSegment) =>
            scope.Resolve(new CollisionShape(center.ToSvoVector3(), radius, axis.ToSvoVector3(), halfSegment));
    }
}
