using UnityEditor;
using UnityEngine;

namespace SplatCollision.Editor
{
    /// <summary>Editor selection/pose adapters only; wire geometry is owned by the shape components.</summary>
    static class SvoMotionShapeGizmos
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawController(SvoMotionController controller, GizmoType flags)
        {
            if (controller.isActiveAndEnabled)
                DrawSource(controller);
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawBody(SplatBody body, GizmoType flags)
        {
            if (body.isActiveAndEnabled)
                DrawSource(body);
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawShape(SvoMotionShape shape, GizmoType flags)
        {
            // A local consumer supplies its own eye/center offset and mapped axis above.
            foreach (var component in shape.GetComponents<MonoBehaviour>())
                if (component is ISvoMotionShapeSource source && source.MotionShape == shape)
                    return;

            Draw(shape, shape.Capture(SvoMappingSnapshot.D(shape.transform.position),
                SvoMappingSnapshot.D(shape.transform.up)), false);
        }

        static void DrawSource(ISvoMotionShapeSource source)
        {
            if (source.MotionShape != null && source.TryCaptureMotionShape(out var geometry, out bool engaged))
                Draw(source.MotionShape, geometry, engaged);
        }

        static void Draw(SvoMotionShape shape, in CollisionShape geometry, bool engaged)
        {
            if (!geometry.IsValid)
                return;

            var color = Gizmos.color;
            var matrix = Gizmos.matrix;
            try
            {
                Gizmos.matrix = Matrix4x4.identity;
                Gizmos.color = engaged ? Color.cyan : Color.yellow;
                shape.DrawWire(geometry);
            }
            finally
            {
                Gizmos.color = color;
                Gizmos.matrix = matrix;
            }
        }
    }
}
