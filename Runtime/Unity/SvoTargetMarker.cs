using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>World-unit target appearance, shared by Walk/Fly marker implementations.</summary>
    [Serializable]
    public sealed class SvoTargetMarkerStyle
    {
        /// <summary>Whether an active target is drawn.</summary>
        public bool visible = true;

        /// <summary>Line tint including alpha.</summary>
        public Color color = new Color(1, 1, 1, 0.6f);

        /// <summary>Ring radius in world units.</summary>
        [Min(.001f)] public float radius = .2f;

        /// <summary>Line width in world units.</summary>
        [Min(.001f)] public float width = .03f;

        /// <summary>Offset along the surface normal in world units.</summary>
        [Min(0)] public float surfaceOffset = .005f;

        internal bool Valid => SvoCoordinateMapping.Finite(radius) && radius > 0 && SvoCoordinateMapping.Finite(width) && width > 0 && SvoCoordinateMapping.Finite(surfaceOffset) && surfaceOffset >= 0 &&
            SvoCoordinateMapping.Finite(color.r) && SvoCoordinateMapping.Finite(color.g) && SvoCoordinateMapping.Finite(color.b) && SvoCoordinateMapping.Finite(color.a);
    }

    internal sealed class SvoTargetMarker : IDisposable
    {
        static readonly Vector2[] Circle = MakeCircle();
        readonly Vector3[] points = new Vector3[48];
        LineRenderer line; Material material;
        Vector3 previousPoint, previousNormal;
        Color previousColor;
        float previousRadius, previousWidth, previousOffset;
        bool dirty = true;

        static Vector2[] MakeCircle()
        {
            var p = new Vector2[48];
            for (int i = 0; i < p.Length; i++)
            {
                float a = i * Mathf.PI * 2 / p.Length;
                p[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            }
            return p;
        }

        internal void Hide()
        {
            if (line != null)
                line.gameObject.SetActive(false);
        }

        internal void Show(Vector3 point, Vector3 normal, SvoTargetMarkerStyle style)
        {
            if (style == null || !style.visible || !style.Valid || !SvoCoordinateMapping.Finite(point) || !SvoCoordinateMapping.Finite(normal))
            {
                Hide();
                return;
            }
            if (line == null)
            {
                var shader = Resources.Load<Shader>("SplatCollision/TargetMarker");
                if (shader == null)
                    return;
                material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
                var go = new GameObject("SVO target marker") { hideFlags = HideFlags.HideAndDontSave };
                line = go.AddComponent<LineRenderer>();
                line.sharedMaterial = material;
                line.useWorldSpace = true;
                line.loop = true;
                line.positionCount = 48;
                line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                line.receiveShadows = false;
                dirty = true;
            }
            line.gameObject.SetActive(true);
            if (!dirty && point.Equals(previousPoint) && normal.Equals(previousNormal) && style.color.Equals(previousColor) && style.radius == previousRadius && style.width == previousWidth && style.surfaceOffset == previousOffset)
                return;
            previousPoint = point;
            previousNormal = normal;
            previousColor = style.color;
            previousRadius = style.radius;
            previousWidth = style.width;
            previousOffset = style.surfaceOffset;
            dirty = false;
            normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up;
            var tangent = Vector3.Cross(normal, Mathf.Abs(normal.y) < .9f ? Vector3.up : Vector3.right).normalized;
            var bitangent = Vector3.Cross(normal, tangent);
            var center = point + normal * style.surfaceOffset;
            for (int i = 0; i < 48; i++)
                points[i] = center + (tangent * Circle[i].x + bitangent * Circle[i].y) * style.radius;
            line.startWidth = line.endWidth = style.width;
            line.startColor = line.endColor = style.color;
            line.SetPositions(points);
        }

        /// <summary>Releases owned temporary resources; caller data remains untouched.</summary>
        public void Dispose()
        {
            if (line != null)
                Destroy(line.gameObject);
            if (material != null)
                Destroy(material);
            line = null;
            material = null;
        }

        static void Destroy(UnityEngine.Object obj)
        {
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(obj);
            else
                UnityEngine.Object.DestroyImmediate(obj);
        }
    }
}
