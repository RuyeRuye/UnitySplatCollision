using System;
using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace SplatCollision
{
    /// <summary>Synchronous packed-tree cursor caching the last terminal region's bounds, kind and mixed occupancy mask.</summary>
    /// <remarks>In-region probes reuse that classification; leaving the region traverses from the root and replaces it.
    /// Pass by ref to retain cache updates. The spans borrow existing storage; neither payload nor cache is shared mutable scratch.</remarks>
    internal ref struct SvoTreeReader
    {
        readonly SvoMetadata metadata;
        readonly ReadOnlySpan<byte> bytes;
        readonly ReadOnlySpan<uint> words;
        uint low, high;
        int kind;
        internal int MinX, MinY, MinZ, MaxX, MaxY, MaxZ;

        internal int Kind => kind; // 0 empty, 1 solid, 2 periodic mixed mask

        internal SvoTreeReader(SvoMetadata metadata, ReadOnlySpan<byte> bytes)
        {
            this.metadata = metadata;
            this.bytes = bytes;
            words = MemoryMarshal.Cast<byte, uint>(bytes);
            low = high = 0;
            kind = 0;
            MinX = MinY = MinZ = MaxX = MaxY = MaxZ = 0;
        }

        uint Word(int i) => BitConverter.IsLittleEndian ? words[i] : BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice(i * 4, 4));

        internal bool IsSolid(int x, int y, int z)
        {
            // Matches the pinned Viewer: out-of-grid occupancy is empty, not a solid world boundary.
            if ((uint)x >= (uint)metadata.SizeX || (uint)y >= (uint)metadata.SizeY || (uint)z >= (uint)metadata.SizeZ || metadata.NodeCount == 0)
                return false;
            if (x < MinX || x >= MaxX || y < MinY || y >= MaxY || z < MinZ || z >= MaxZ)
                Classify(x, y, z);
            if (kind != 2)
                return kind == 1;
            int bit = ((z & 3) << 4) | ((y & 3) << 2) | (x & 3);
            return (((bit < 32 ? low : high) >> (bit & 31)) & 1) != 0;
        }

        void Classify(int x, int y, int z)
        {
            int index = 0, extent = 4 << metadata.TreeDepth;
            uint word = Word(index);
            for (int level = metadata.TreeDepth - 1; level >= 0; level--)
            {
                if (word == SvoCollisionData.SolidLeaf || (word >> 24) == 0)
                    break;
                uint mask = word >> 24;
                int octant = ((x >> (level + 2)) & 1) | (((y >> (level + 2)) & 1) << 1) | (((z >> (level + 2)) & 1) << 2);
                extent >>= 1;
                if ((mask & (1u << octant)) == 0)
                {
                    SetRegion(x, y, z, extent);
                    kind = 0;
                    return;
                }
                index = (int)(word & 0xffffff) + SvoMath.PopCount(mask & ((1u << octant) - 1));
                word = Word(index);
            }

            SetRegion(x, y, z, extent);
            if (word == SvoCollisionData.SolidLeaf)
            {
                kind = 1;
                return;
            }
            int leaf = metadata.NodeCount + (int)(word & 0xffffff) * 2;
            low = Word(leaf);
            high = Word(leaf + 1);
            // Early mixed leaves repeat low-two-bit occupancy over the entire represented region.
            kind = (low | high) == 0 ? 0 : (low & high) == uint.MaxValue ? 1 : 2;
        }

        void SetRegion(int x, int y, int z, int extent)
        {
            MinX = (x / extent) * extent;
            MinY = (y / extent) * extent;
            MinZ = (z / extent) * extent;
            MaxX = Math.Min(MinX + extent, metadata.SizeX);
            MaxY = Math.Min(MinY + extent, metadata.SizeY);
            MaxZ = Math.Min(MinZ + extent, metadata.SizeZ);
        }
    }
}
