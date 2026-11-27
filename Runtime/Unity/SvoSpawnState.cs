using UnityEngine;

namespace SplatCollision
{
    // Bound to source identity, not data revision: replacement must not silently move spawn.
    internal sealed class SvoSpawnState
    {
        SvoCollider source;

        SvoVector3 position;
        double yaw, pitch;

        internal bool IsCaptured { get; private set; }

        internal bool Has(SvoCollider current) => current != null && source == current;

        internal bool Capture(ISvoRoamingController controller)
        {
            if (controller == null || !controller.IsInitialized || controller.CollisionSource == null || !controller.CollisionSource.TryGetInstance(out var i)) return false;
            var pose = new Pose(controller.EyeTransform.position, controller.EyeTransform.rotation);
            if (!SvoControllerBinding.Valid(pose)) return false;
            IsCaptured = true;
            source = controller.CollisionSource;
            position = i.Mapping.ToCanonicalPoint(pose.position);
            i.Mapping.ToCanonicalAngles(pose.rotation, out yaw, out pitch);
            return true;
        }

        internal bool TryPose(SvoCollider current, out Pose pose)
        {
            pose = default;
            if (!Has(current) || !current.TryGetInstance(out var i)) return false;
            pose = new Pose(i.Mapping.ToWorldPoint(position), i.Mapping.ToWorldRotation(yaw, pitch));
            return SvoControllerBinding.Valid(pose);
        }
    }

    internal static class SvoControllerBinding
    {
        internal static bool Valid(Pose pose)
        {
            var q = pose.rotation;
            return SvoCoordinateMapping.Finite(pose.position) && SvoCoordinateMapping.Finite(q.x) && SvoCoordinateMapping.Finite(q.y) && SvoCoordinateMapping.Finite(q.z) && SvoCoordinateMapping.Finite(q.w) && q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w >= 1e-12f;
        }

        internal static void Fill(MonoBehaviour owner, ref SvoCollider source, ref Transform eye)
        {
            if (source == null) source = owner.GetComponentInParent<SvoCollider>();
            if (source == null)
            {
                var walk = owner.GetComponent<SvoCharacterController>();
                var fly = owner.GetComponent<SvoFlyController>();
                var a = walk != null ? walk.CollisionSource : null;
                var b = fly != null ? fly.CollisionSource : null;
                if (a == null || b == null || a == b) source = a != null ? a : b;
            }
            if (eye == null)
            {
                var cameras = owner.GetComponentsInChildren<Camera>(true);
                if (cameras.Length == 1) eye = cameras[0].transform;
            }
        }
    }
}
