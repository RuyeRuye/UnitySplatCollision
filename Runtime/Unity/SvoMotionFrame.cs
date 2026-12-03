using UnityEngine;

namespace SplatCollision
{
    /// <summary>Optional motion anchor, independent of collision geometry. Missing component means world space.</summary>
    [DisallowMultipleComponent]
    public sealed class SvoMotionFrame : MonoBehaviour
    {
        [SerializeField] Transform root;
        [SerializeField] SvoCoordinateMapping mapping = new SvoCoordinateMapping();
        Transform observedRoot;
        bool rootObserved;
        int bindingRevision;

        /// <summary>Changes on explicit root/calibration rebinding, not when the same anchor moves.</summary>
        public int BindingRevision => bindingRevision;

        /// <summary>Optional world anchor; null uses calibration based at world origin.</summary>
        public Transform Root => root;

        /// <summary>Explicitly rebinds the motion anchor/calibration; null anchor is intentional world-based calibration.</summary>
        /// <param name="anchor">World anchor, or null to clear the binding. Destroyed references are not an intentional clear.</param>
        /// <param name="calibration">Replacement calibration; null retains the current one.</param>
        public void Configure(Transform anchor, SvoCoordinateMapping calibration = null)
        {
            root = anchor;
            if (calibration != null)
                mapping = calibration;
            observedRoot = root;
            rootObserved = true;
            bindingRevision++;
        }

        /// <summary>Captures the current mapping without collision queries. Empty/editor-null roots use world-based calibration; runtime destruction fails.</summary>
        public bool TryCapture(out SvoMappingSnapshot snapshot, out string error)
        {
            ObserveRoot();
            snapshot = default;
            if (RuntimeDestroyed(root))
            {
                error = "The motion Root was destroyed during Play. Configure a new frame explicitly.";
                return false;
            }
            if (mapping == null)
            {
                error = "Missing motion calibration.";
                return false;
            }
            return mapping.TryCapture(root, out snapshot, out error);
        }

        void OnValidate() => ObserveRoot();

        void ObserveRoot()
        {
            if (!rootObserved)
            {
                observedRoot = root;
                rootObserved = true;
                return;
            }
            if (ReferenceEquals(observedRoot, root))
                return;

            observedRoot = root;
            bindingRevision++;
        }

        // Editor serialization may retain fake-null wrappers. Only a current, nonzero-ID destroyed
        // reference during Play is an accidental runtime loss; there is no serialized binding history.
        internal static bool RuntimeDestroyed(Object reference) => Application.isPlaying &&
            !ReferenceEquals(reference, null) && reference == null && reference.GetInstanceID() != 0;

        public static bool Capture(SvoMotionFrame component, out SvoMappingSnapshot snapshot, out string error)
        {
            if (RuntimeDestroyed(component))
            {
                snapshot = default;
                error = "Motion Frame was destroyed during Play. Reconfigure explicitly.";
                return false;
            }
            if (component != null)
                return component.TryCapture(out snapshot, out error);
            return SvoMappingSnapshot.TryCreate(Matrix4x4.Scale(new Vector3(1, 1, -1)), true, out snapshot, out error);
        }

        public static MotionFrameSnapshot Numeric(SvoMappingSnapshot mapping)
        {
            var m = mapping.WorldFromCanonical;
            var x = ((Vector3)m.GetColumn(0)).normalized;
            var y = ((Vector3)m.GetColumn(1)).normalized;
            // Re-orthogonalize accepted float matrices before using transpose as a numerical inverse.
            y = (y - Vector3.Dot(x, y) * x).normalized;
            var z = Vector3.Cross(x, y).normalized * mapping.Handedness;
            return new MotionFrameSnapshot(SvoMappingSnapshot.D(m.GetColumn(3)), SvoMappingSnapshot.D(x), SvoMappingSnapshot.D(y), SvoMappingSnapshot.D(z), mapping.Scale);
        }
    }
}
