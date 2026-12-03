using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace SplatCollision
{
    // Same resumable structural check for synchronous factories and frame-budgeted async loading.
    internal sealed class SvoValidation : IDisposable
    {
        struct Frame
        {
            internal int Index, Depth; internal Frame(int index, int depth)
            {
                Index = index;
                Depth = depth;
            }
        }

        readonly SvoMetadata metadata;
        readonly ReadOnlyMemory<byte> bytes;
        byte[] visited;
        Frame[] stack;
        int top, count;
        bool complete;

        internal SvoValidation(SvoMetadata metadata, ReadOnlyMemory<byte> bytes)
        {
            SvoCollisionData.RequireLength(metadata, bytes.Length);
            this.metadata = metadata;
            this.bytes = bytes;
            if (metadata.NodeCount == 0)
            {
                if (metadata.LeafDataCount != 0)
                    throw new InvalidDataException("Empty tree contains leaves.");
                complete = true;
                return;
            }
            int size = (metadata.NodeCount + 7) / 8;
            visited = ArrayPool<byte>.Shared.Rent(size);
            Array.Clear(visited, 0, size);
            stack = ArrayPool<Frame>.Shared.Rent(8 * (metadata.TreeDepth + 1) + 1);
            visited[0] = 1;
            stack[top++] = new Frame(0, 0);
        }

        internal bool Advance(int nodeBudget)
        {
            if (complete)
                return true;
            if (visited == null)
                throw new ObjectDisposedException(nameof(SvoValidation));
            var span = bytes.Span;
            var words = MemoryMarshal.Cast<byte, uint>(span);
            while (top != 0 && nodeBudget-- > 0)
            {
                var f = stack[--top];
                count++;
                uint word = BitConverter.IsLittleEndian ? words[f.Index] : BinaryPrimitives.ReadUInt32LittleEndian(span.Slice(f.Index * 4, 4));
                if (word == SvoCollisionData.SolidLeaf)
                    continue;
                uint mask = word >> 24;
                int offset = (int)(word & 0xffffff);
                if (mask == 0)
                {
                    if ((long)offset * 2 + 1 >= metadata.LeafDataCount)
                        throw new InvalidDataException("Invalid mixed leaf reference.");
                    continue;
                }
                int children = SvoMath.PopCount(mask);
                if (f.Depth >= metadata.TreeDepth || offset <= f.Index || (long)offset + children > metadata.NodeCount)
                    throw new InvalidDataException("Invalid SVO child range/depth.");
                for (int c = children - 1; c >= 0; c--)
                {
                    int i = offset + c, bit = 1 << (i & 7);
                    if ((visited[i >> 3] & bit) != 0)
                        throw new InvalidDataException("SVO child has multiple parents.");
                    visited[i >> 3] |= (byte)bit;
                    stack[top++] = new Frame(i, f.Depth + 1);
                }
            }
            if (top != 0)
                return false;
            if (count != metadata.NodeCount)
                throw new InvalidDataException("Unreachable SVO nodes.");
            complete = true;
            return true;
        }

        public void Dispose()
        {
            if (visited != null)
            {
                ArrayPool<byte>.Shared.Return(visited);
                visited = null;
            }
            if (stack != null)
            {
                ArrayPool<Frame>.Shared.Return(stack);
                stack = null;
            }
        }
    }
}
