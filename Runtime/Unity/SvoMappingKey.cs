using UnityEngine;

namespace SplatCollision
{
    // Compare actual values, not frameCount/Transform.hasChanged: callers may mutate a root twice in one frame.
    internal readonly struct SvoMappingKey
    {
        readonly Transform root;
        readonly SvoCoordinateMapping source;
        readonly Matrix4x4 matrix;
        readonly Vector3 offset, rotation;
        readonly float units;
        readonly SvoAxisPreset preset;
        readonly SvoSignedAxis x, y, z;

        internal SvoMappingKey(Transform root, SvoCoordinateMapping source)
        {
            this.root = root;
            this.source = source;
            matrix = root == null ? Matrix4x4.identity : root.localToWorldMatrix;
            offset = source.offset;
            rotation = source.rotation;
            units = source.unitsPerSourceUnit;
            preset = source.preset;
            x = source.sourceX;
            y = source.sourceY;
            z = source.sourceZ;
        }

        internal bool Same(in SvoMappingKey other) => ReferenceEquals(root, other.root) && ReferenceEquals(source, other.source) && matrix.Equals(other.matrix) && offset.Equals(other.offset) && rotation.Equals(other.rotation) && units.Equals(other.units) && preset == other.preset && x == other.x && y == other.y && z == other.z;
    }
}
