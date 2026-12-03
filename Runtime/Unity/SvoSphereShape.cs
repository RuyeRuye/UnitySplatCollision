using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Motion-query sphere in business/world meters. Not an environment collider or a compound child.</summary>
    [DisallowMultipleComponent]
    public sealed class SvoSphereShape : SvoMotionShape
    {
        [SerializeField, Min(.001f)] float radius = .2f;

        public float Radius => radius;

        public override CollisionShape Capture(SvoVector3 center, SvoVector3 up) => new CollisionShape(center, radius);

        protected internal override void DrawWire(in CollisionShape geometry)
        {
            Gizmos.DrawWireSphere(SvoMappingSnapshot.F(geometry.Center), (float)geometry.Radius);
        }

        public void Configure(float value)
        {
            if (!SvoCoordinateMapping.Finite(value) || value <= 0)
                throw new ArgumentException("Invalid sphere radius.");
            radius = value;
        }
    }
}
