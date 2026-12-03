using UnityEngine;

namespace SplatCollision
{
    /// <summary>Target identity/anchoring, independent of motion coordinates and unrelated provider revisions.</summary>
    internal sealed class SvoNavigationAnchor
    {
        Transform anchor;
        bool anchored, sourceBound;
        Vector3 point, normal;
        SvoCollider source;
        int version;

        internal void Set(Vector3 worldPoint, Vector3 worldNormal, Transform targetAnchor = null)
        {
            anchor = targetAnchor;
            anchored = targetAnchor != null;
            source = null;
            sourceBound = false;
            point = anchored ? anchor.InverseTransformPoint(worldPoint) : worldPoint;
            normal = anchored ? anchor.localToWorldMatrix.transpose.MultiplyVector(worldNormal).normalized : worldNormal.normalized;
            if (normal.sqrMagnitude < .1f)
                normal = Vector3.up;
        }

        internal bool TryGet(out Vector3 worldPoint, out Vector3 worldNormal)
        {
            worldPoint = worldNormal = default;
            if (anchored && anchor == null)
                return false;
            if (sourceBound && (source == null || source.DataVersion != version || !source.IsReady))
                return false;
            worldPoint = anchored ? anchor.TransformPoint(point) : point;
            worldNormal = anchored ? anchor.worldToLocalMatrix.transpose.MultiplyVector(normal).normalized : normal;
            return SvoCoordinateMapping.Finite(worldPoint) && SvoCoordinateMapping.Finite(worldNormal);
        }

        internal bool Pick(Ray ray, float maxDistance, GameObject owner, out Vector3 worldPoint, out Vector3 worldNormal)
        {
            worldPoint = worldNormal = default;
            if (!SplatCollisionManager.TryGetExisting(out var manager) || !manager.IsReady)
                return false;
            using var scope = manager.Context.BeginQuery(new CollisionFilter(-1, owner));
            var request = new CollisionRayRequest(SvoMappingSnapshot.D(ray.origin), SvoMappingSnapshot.D(ray.direction), maxDistance);
            if (scope.Raycast(request, out var hit, out bool found) != CollisionQueryStatus.Complete || !found)
                return false;
            if (hit.Kind == CollisionHitKind.Containing)
            {
                request = new CollisionRayRequest(request.Origin, request.Direction, maxDistance, true);
                if (scope.Raycast(request, out hit, out found) != CollisionQueryStatus.Complete || !found)
                    return false;
            }
            if (scope.GetNormal(hit, out var n) != CollisionQueryStatus.Complete)
                return false;
            worldPoint = SvoMappingSnapshot.F(hit.Point);
            worldNormal = SvoMappingSnapshot.F(n);
            var component = hit.Feature as Component;
            var svo = component as SvoCollider;
            Set(worldPoint, worldNormal, svo != null ? svo.Root : component != null ? component.transform : null);
            source = svo;
            sourceBound = source != null;
            if (sourceBound)
                version = source.DataVersion;
            return true;
        }
    }
}
