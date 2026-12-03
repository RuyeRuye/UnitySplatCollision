using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Upright motion-query capsule. Height is total world height; axis comes from the Motion Frame.</summary>
    [DisallowMultipleComponent]
    public sealed class SvoCapsuleShape : SvoMotionShape
    {
        [SerializeField] float radius = .2f;
        [SerializeField] float height = 1.5f;

        public float Radius => radius;

        public float Height => height;

        public override CollisionShape Capture(SvoVector3 center, SvoVector3 up) => new CollisionShape(center, radius, up, height * .5 - radius);

        protected internal override void DrawWire(in CollisionShape geometry)
        {
            var center = SvoMappingSnapshot.F(geometry.Center);
            var axis = SvoMappingSnapshot.F(geometry.Axis).normalized;
            var offset = axis * (float)geometry.HalfSegment;
            float radius = (float)geometry.Radius;
            Gizmos.DrawWireSphere(center + offset, radius);
            if (geometry.HalfSegment <= 0)
                return;

            Gizmos.DrawWireSphere(center - offset, radius);
            var right = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized * radius;
            var forward = Vector3.Cross(axis, right).normalized * radius;
            Gizmos.DrawLine(center + offset + right, center - offset + right);
            Gizmos.DrawLine(center + offset - right, center - offset - right);
            Gizmos.DrawLine(center + offset + forward, center - offset + forward);
            Gizmos.DrawLine(center + offset - forward, center - offset - forward);
        }

        public void Configure(float totalHeight, float capsuleRadius)
        {
            if (!SvoCoordinateMapping.Finite(totalHeight) || !SvoCoordinateMapping.Finite(capsuleRadius) || capsuleRadius <= 0 || totalHeight < 2 * capsuleRadius)
                throw new ArgumentException("Invalid capsule dimensions.");
            height = totalHeight;
            radius = capsuleRadius;
        }
    }
}
