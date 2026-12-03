using UnityEngine;

namespace SplatCollision
{
    /// <summary>Numerical motion-query geometry only. Transform children never imply a compound collider.</summary>
    public abstract class SvoMotionShape : MonoBehaviour
    {
        /// <summary>Captures numerical geometry; dimensions are world units, not Transform scale.</summary>
        public abstract CollisionShape Capture(SvoVector3 center, SvoVector3 up);

        protected internal abstract void DrawWire(in CollisionShape geometry);
    }

    /// <summary>Supplies the actual query pose to shape visualization without reading input or querying collisions.</summary>
    public interface ISvoMotionShapeSource
    {
        SvoMotionShape MotionShape
        {
            get;
        }

        bool TryCaptureMotionShape(out CollisionShape geometry, out bool engaged);
    }
}
