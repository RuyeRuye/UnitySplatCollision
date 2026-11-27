using System;
using System.IO;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Unity metadata parser, independent of packed binary input.</summary>
    public static class SvoJson
    {
        [Serializable]
        sealed class BoundsDto
        {
            public double[] min, max;
        }

        [Serializable]
        sealed class MetadataDto
        {
            public string version; public BoundsDto gridBounds; public double voxelResolution; public int leafSize, treeDepth, nodeCount, leafDataCount;
        }

        /// <summary>Parses/validates metadata or throws; missing versions use legacy correction.</summary>
        public static SvoMetadata ParseMetadata(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("Empty SVO metadata.");
            var dto = JsonUtility.FromJson<MetadataDto>(json);
            if (dto?.gridBounds?.min?.Length != 3 || dto.gridBounds.max?.Length != 3)
                throw new InvalidDataException("Missing three-dimensional gridBounds.");
            var min = dto.gridBounds.min;
            var max = dto.gridBounds.max;
            return new SvoMetadata(dto.version, new SvoVector3(min[0], min[1], min[2]), new SvoVector3(max[0], max[1], max[2]), dto.voxelResolution, dto.leafSize, dto.treeDepth, dto.nodeCount, dto.leafDataCount);
        }
    }
}
