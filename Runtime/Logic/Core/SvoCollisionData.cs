using System;
using System.IO;
using System.Runtime.InteropServices;

namespace SplatCollision
{
    /// <summary>Validated packed storage. Borrowed data requires stable caller-owned contents.</summary>
    public sealed class SvoCollisionData
    {
        /// <summary>Full-solid sentinel; recognize it before interpreting child mask or offset.</summary>
        public const uint SolidLeaf = 0xff000000u;
        readonly ReadOnlyMemory<byte> bytes;

        /// <summary>Validated raw-file metadata, before legacy coordinate correction.</summary>
        public SvoMetadata Metadata { get; }

        /// <summary>Nonallocating read-only view of the exact payload, including any slice offset.</summary>
        public ReadOnlyMemory<byte> PackedBytes => bytes;

        /// <summary>Payload byte count, excluding metadata and temporary validation storage.</summary>
        public int ByteCount => bytes.Length;

        internal byte[] OwnedBytes
        {
            get
            {
                if (MemoryMarshal.TryGetArray(bytes, out var a) && a.Offset == 0 && a.Count == a.Array.Length)
                    return a.Array;
                throw new InvalidOperationException("A sliced borrowed payload is not an owned array.");
            }
        }

        SvoCollisionData(SvoMetadata metadata, ReadOnlyMemory<byte> memory, bool validate)
        {
            Metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
            bytes = memory;
            if (validate)
                using (var validation = new SvoValidation(metadata, memory))
                    while (!validation.Advance(int.MaxValue))
                    {
                    }
        }

        /// <summary>Copies and validates bytes; later caller mutations cannot affect queries.</summary>
        public static SvoCollisionData FromBytes(SvoMetadata metadata, byte[] source) => CopyFrom(metadata, source);

        /// <summary>Copies a managed array. Exact overload avoids span/memory conversion ambiguity.</summary>
        public static SvoCollisionData CopyFrom(SvoMetadata metadata, byte[] source)
        {
            if (source == null)
                throw new ArgumentNullException(nameof(source));
            return CopyFrom(metadata, source.AsSpan());
        }

        /// <summary>Copies the supplied slice once into final independently owned storage.</summary>
        public static SvoCollisionData CopyFrom(SvoMetadata metadata, ReadOnlyMemory<byte> source) => CopyFrom(metadata, source.Span);

        /// <summary>Copies synchronously; the supplied span need not survive this call.</summary>
        public static SvoCollisionData CopyFrom(SvoMetadata metadata, ReadOnlySpan<byte> source)
        {
            RequireLength(metadata, source.Length);
            var owned = new byte[source.Length];
            source.CopyTo(owned);
            return TakeOwnership(metadata, owned);
        }

        /// <summary>Validates without copying. Caller relinquishes all mutation and pooling rights.</summary>
        public static SvoCollisionData TakeOwnership(SvoMetadata metadata, byte[] owned)
        {
            if (owned == null)
                throw new ArgumentNullException(nameof(owned));
            return new SvoCollisionData(metadata, owned, true);
        }

        /// <summary>Borrows an array-backed slice without copying; every alias must remain unchanged while in use.</summary>
        /// <remarks>Readonly is not immutability. Do not return pooled arrays until every consumer is done.
        /// Disposable MemoryManager backing is rejected: this object cannot extend its lifetime.</remarks>
        public static SvoCollisionData Borrow(SvoMetadata metadata, ReadOnlyMemory<byte> source)
        {
            if (!MemoryMarshal.TryGetArray(source, out _))
                throw new ArgumentException("Borrow requires array-backed memory.", nameof(source));
            return new SvoCollisionData(metadata, source, true);
        }

        internal static SvoCollisionData FromOwnedBytes(SvoMetadata m, byte[] owned) => TakeOwnership(m, owned);

        internal static SvoCollisionData FromValidatedOwnedBytes(SvoMetadata m, byte[] owned) => new SvoCollisionData(m, owned, false);

        internal static void RequireLength(SvoMetadata metadata, int length)
        {
            if (metadata == null)
                throw new ArgumentNullException(nameof(metadata));
            if (length != metadata.ByteCount)
                throw new InvalidDataException($"SVO binary length {length}; expected {metadata.ByteCount}.");
        }

        /// <summary>Reads exactly one payload and verifies EOF. The caller retains the stream.</summary>
        public static SvoCollisionData Read(SvoMetadata metadata, Stream stream)
        {
            if (metadata == null || stream == null)
                throw new ArgumentNullException();
            var b = new byte[metadata.ByteCount];
            int read = 0;
            while (read < b.Length)
            {
                int n = stream.Read(b, read, b.Length - read);
                if (n == 0)
                    throw new EndOfStreamException("Truncated SVO binary.");
                read += n;
            }
            if (stream.ReadByte() != -1)
                throw new InvalidDataException("Trailing SVO binary data.");
            return TakeOwnership(metadata, b);
        }

        /// <summary>Returns a raw node word by index, with bounds checking.</summary>
        public uint NodeWord(int index)
        {
            if ((uint)index >= (uint)Metadata.NodeCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return Word(index);
        }

        /// <summary>Returns a raw leaf word; two words hold one 64-bit mixed leaf.</summary>
        public uint LeafWord(int index)
        {
            if ((uint)index >= (uint)Metadata.LeafDataCount)
                throw new ArgumentOutOfRangeException(nameof(index));
            return Word(Metadata.NodeCount + index);
        }

        internal uint Word(int index) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(bytes.Span.Slice(index * 4, 4));

        /// <summary>Creates a synchronous cursor over the retained memory; only its span views and region cache are temporary.</summary>
        internal SvoTreeReader CaptureReader() => new SvoTreeReader(Metadata, bytes.Span);

        /// <summary>Tests raw integer voxel occupancy without legacy or Unity coordinate mapping.</summary>
        public bool IsRawVoxelSolid(int x, int y, int z)
        {
            var reader = CaptureReader();
            return reader.IsSolid(x, y, z);
        }
    }
}
