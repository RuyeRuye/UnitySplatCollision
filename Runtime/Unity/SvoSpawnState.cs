using UnityEngine;

namespace SplatCollision
{
    internal readonly struct SvoMotionBinding
    {
        internal readonly Transform Driven;
        internal readonly SvoMotionFrame Frame;
        readonly int revision;

        internal SvoMotionBinding(Transform driven, SvoMotionFrame frame)
        {
            Driven = driven;
            Frame = frame;
            revision = frame != null ? frame.BindingRevision : 0;
        }

        internal bool Matches(in SvoMotionBinding other) => ReferenceEquals(Driven, other.Driven) &&
            ReferenceEquals(Frame, other.Frame) && revision == other.revision;

        internal bool IsValid => Driven != null && (ReferenceEquals(Frame, null) || Frame != null);

        internal static SvoMotionBinding Capture(ISvoRoamingController controller) =>
            new SvoMotionBinding(controller.DrivenTransform, controller.MotionFrame);
    }

    // Anchored to the driven object and motion coordinates, never to an environment provider.
    internal sealed class SvoSpawnState
    {
        SvoMotionBinding captured;
        SvoVector3 position;
        double yaw, pitch;

        internal bool Has(in SvoMotionBinding binding) => binding.IsValid && captured.Matches(binding);

        internal void Clear() => captured = default;

        internal bool Capture(ISvoRoamingController controller)
        {
            if (!controller.TryCaptureMotionFrame(out var mapping, out _) || !controller.IsInitialized)
                return false;
            var binding = SvoMotionBinding.Capture(controller);
            if (!binding.IsValid)
                return false;
            return CapturePose(binding, new Pose(binding.Driven.position, binding.Driven.rotation), mapping);
        }

        internal bool CapturePose(in SvoMotionBinding binding, Pose pose, SvoMappingSnapshot mapping)
        {
            if (!binding.IsValid || !SvoControllerBinding.Valid(pose))
                return false;
            captured = binding;
            position = mapping.ToCanonicalPoint(pose.position);
            mapping.ToCanonicalAngles(pose.rotation, out yaw, out pitch);
            return true;
        }

        internal bool TryPose(in SvoMotionBinding binding, out Pose pose)
        {
            pose = default;
            if (!Has(binding) || !SvoMotionFrame.Capture(binding.Frame, out var mapping, out _) ||
                !binding.Matches(new SvoMotionBinding(binding.Driven, binding.Frame)))
                return false;
            pose = new Pose(mapping.ToWorldPoint(position), mapping.ToWorldRotation(yaw, pitch));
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
    }
}
