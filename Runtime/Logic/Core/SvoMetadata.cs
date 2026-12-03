using System;
using System.IO;
using System.Globalization;

namespace SplatCollision
{
    /// <summary>Validated raw SVO header; integral voxel bounds precede legacy correction.</summary>
    public sealed class SvoMetadata
    {
        /// <summary>Source version; missing/1.0 uses legacy FlipXY, 1.1 does not.</summary>
        public string Version { get; }

        /// <summary>Raw grid minimum in source units.</summary>
        public SvoVector3 GridMin { get; }

        /// <summary>Exclusive raw grid maximum in source units.</summary>
        public SvoVector3 GridMax { get; }

        /// <summary>Edge length of one finest voxel in canonical/source units.</summary>
        public double VoxelResolution { get; }

        /// <summary>Voxels along a mixed-leaf edge; the packed format requires four.</summary>
        public int LeafSize { get; }

        /// <summary>Internal octree depth above 4x4x4 leaves.</summary>
        public int TreeDepth { get; }

        /// <summary>Packed node word count.</summary>
        public int NodeCount { get; }

        /// <summary>Packed leaf WORD count, not leaf-pair count.</summary>
        public int LeafDataCount { get; }

        /// <summary>Raw voxel count along X.</summary>
        public int SizeX { get; }

        /// <summary>Raw voxel count along Y.</summary>
        public int SizeY { get; }

        /// <summary>Raw voxel count along Z.</summary>
        public int SizeZ { get; }

        /// <summary>Whether Core negates raw X/Y to expose canonical Viewer coordinates.</summary>
        public bool LegacyFlipXY { get; }

        /// <summary>Exact packed node-plus-leaf payload length.</summary>
        public int ByteCount { get; }

        /// <summary>Validated raw SVO header; integral voxel bounds precede legacy correction.</summary>
        public SvoMetadata(string version, SvoVector3 min, SvoVector3 max, double res, int leafSize, int depth, int nodes, int leaves)
        {
            Version = version ?? "";
            if (Version.Length == 0)
                LegacyFlipXY = true;

            else if (double.TryParse(Version, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && (v == 1 || v == 1.1))
                LegacyFlipXY = v < 1.1;
            else
                throw new NotSupportedException($"Unsupported SVO version {Version}; expected 1.0 or 1.1.");
            if (!min.IsFinite || !max.IsFinite || !SvoMath.Finite(res) || res <= 0)
                throw new InvalidDataException("Bounds/resolution must be finite and resolution positive.");
            if (leafSize != 4 || depth < 0 || depth > 24)
                throw new InvalidDataException("SVO requires leafSize=4 and depth in [0,24].");
            if (nodes < 0 || nodes > 0x1000000 || leaves < 0 || (leaves & 1) != 0)
                throw new InvalidDataException("Invalid SVO word counts.");
            GridMin = min;
            GridMax = max;
            VoxelResolution = res;
            LeafSize = leafSize;
            TreeDepth = depth;
            NodeCount = nodes;
            LeafDataCount = leaves;
            SizeX = Dimension(max.X - min.X, res, depth);
            SizeY = Dimension(max.Y - min.Y, res, depth);
            SizeZ = Dimension(max.Z - min.Z, res, depth);
            try
            {
                ByteCount = checked((nodes + leaves) * 4);
            }

            catch (OverflowException e) { throw new InvalidDataException("SVO exceeds buffer capacity.", e); }
        }

        static int Dimension(double extent, double res, int depth)
        {
            double cells = extent / res, n = Math.Round(cells, MidpointRounding.AwayFromZero);
            if (n < 1 || n > 4L * (1L << depth) || n > int.MaxValue || Math.Abs(cells - n) > 1e-3)
                throw new InvalidDataException("Bounds must describe integral voxel dimensions within the tree.");
            return (int)n;
        }
    }
}
