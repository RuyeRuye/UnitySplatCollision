using System;
using System.Runtime.InteropServices;

namespace SplatCollision
{
    /// <summary>Allocation-free, reentrant queries over immutable data; public space includes legacy correction.</summary>
    internal sealed partial class SvoSmokeScalarQueries : ISvoCollision
    {
        public SvoCollisionData Data
        {
            get;
        }
        readonly byte[] packed;
        readonly int packedOffset;
        public double VoxelResolution => Data.Metadata.VoxelResolution;
        SvoVector3 Flip(SvoVector3 v) => Data.Metadata.LegacyFlipXY ? new SvoVector3(-v.X, -v.Y, v.Z) : v;
        public SvoSmokeScalarQueries(SvoCollisionData data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
            if (!MemoryMarshal.TryGetArray(data.PackedBytes, out ArraySegment<byte> segment))
                throw new ArgumentException("The scalar baseline requires array-backed data.", nameof(data));
            packed = segment.Array;
            packedOffset = segment.Offset;
        }

        public bool QueryRay(SvoVector3 origin, SvoVector3 direction, double maxParameter, out SvoRayHit hit, bool exitSolid = false)
        {
            hit = default;
            if (!origin.IsFinite || !direction.IsFinite || direction.LengthSquared < 1e-30 || double.IsNaN(maxParameter) || maxParameter < 0)
                return false;
            if (!RayRaw(Flip(origin), Flip(direction), maxParameter, out var h, exitSolid))
                return false;
            hit = new SvoRayHit(Flip(h.Point), h.Parameter, h.ExitSolid, h.VoxelX, h.VoxelY, h.VoxelZ);
            return true;
        }

        bool RayRaw(SvoVector3 o, SvoVector3 d, double max, out SvoRayHit hit, bool exit)
        {
            hit = default;
            var m = Data.Metadata;
            if (m.NodeCount == 0)
                return false;
            double r = m.VoxelResolution, near = 0, far = max;
            if (!Slab(o.X, d.X, m.GridMin.X, m.GridMin.X + m.SizeX * r, ref near, ref far) ||
               !Slab(o.Y, d.Y, m.GridMin.Y, m.GridMin.Y + m.SizeY * r, ref near, ref far) ||
               !Slab(o.Z, d.Z, m.GridMin.Z, m.GridMin.Z + m.SizeZ * r, ref near, ref far))
                return false;
            int x = Index(o.X + d.X * near, m.GridMin.X, r, m.SizeX), y = Index(o.Y + d.Y * near, m.GridMin.Y, r, m.SizeY), z = Index(o.Z + d.Z * near, m.GridMin.Z, r, m.SizeZ);
            int sx = Math.Sign(d.X), sy = Math.Sign(d.Y), sz = Math.Sign(d.Z);
            double tx = Boundary(o.X, d.X, m.GridMin.X, x, r), ty = Boundary(o.Y, d.Y, m.GridMin.Y, y, r), tz = Boundary(o.Z, d.Z, m.GridMin.Z, z, r);
            double ax = Delta(d.X, r), ay = Delta(d.Y, r), az = Delta(d.Z, r), t = near;
            bool inside = exit && near == 0 && IsRawVoxelSolid(x, y, z);
            long steps = (long)m.SizeX + m.SizeY + m.SizeZ;
            for (long step = 0; step < steps; step++)
            {
                if (IsRawVoxelSolid(x, y, z) != inside)
                {
                    hit = new SvoRayHit(o + d * t, t, inside, x, y, z);
                    return true;
                }
                if (tx < ty)
                {
                    if (tx < tz)
                    {
                        t = tx;
                        x += sx;
                        tx += ax;
                    }
                    else
                    {
                        t = tz;
                        z += sz;
                        tz += az;
                    }
                }
                else if (ty < tz)
                {
                    t = ty;
                    y += sy;
                    ty += ay;
                }
                else
                {
                    t = tz;
                    z += sz;
                    tz += az;
                }
                bool outside = x < 0 || y < 0 || z < 0 || x >= m.SizeX || y >= m.SizeY || z >= m.SizeZ;
                if (outside && inside && t <= max)
                {
                    hit = new SvoRayHit(o + d * t, t, true, x, y, z);
                    return true;
                }
                if (outside || t > max)
                    return false;
            }
            return false;
        }

        static bool Slab(double o, double d, double min, double max, ref double near, ref double far)
        {
            if (Math.Abs(d) <= 1e-12)
                return o >= min && o < max;
            double a = (min - o) / d, b = (max - o) / d;
            if (a > b)
            {
                double tmp = a;
                a = b;
                b = tmp;
            }
            near = Math.Max(near, a);
            far = Math.Min(far, b);
            return near <= far;
        }

        static int Index(double p, double min, double r, int size) => (int)SvoSmokeMath.Clamp(Math.Floor((p - min) / r), 0, size - 1);
        static double Boundary(double o, double d, double min, int cell, double r) => Math.Abs(d) > 1e-12 ? (min + (cell + (d > 0 ? 1 : 0)) * r - o) / d : double.PositiveInfinity;
        static double Delta(double d, double r) => Math.Abs(d) > 1e-12 ? r * Math.Abs(1 / d) : double.PositiveInfinity;
        public bool QuerySphere(SvoVector3 center, double radius, out SvoVector3 push) => QueryCapsule(center, 0, radius, out push);
        public bool QueryCapsule(SvoVector3 center, double halfHeight, double radius, out SvoVector3 push)
        {
            push = default;
            if (!center.IsFinite || !SvoSmokeMath.Finite(radius) || !SvoSmokeMath.Finite(halfHeight) || radius <= 0 || halfHeight < 0)
                return false;
            SvoVector3 p = Flip(center), total = default, n0 = default, n1 = default, n2 = default;
            int normals = 0;
            for (int iteration = 0; iteration < 4; iteration++)
            {
                if (!Deepest(p, halfHeight, radius, out var raw))
                    break;
                var step = raw;
                for (int i = 0; i < normals; i++)
                {
                    var n = i == 0 ? n0 : i == 1 ? n1 : n2;
                    double dot = SvoVector3.Dot(step, n);
                    if (dot < 0)
                        step -= n * dot;
                }
                double length = raw.Length;
                if (length > 1e-4 && normals < 3)
                {
                    var n = raw / length;
                    if (normals == 0)
                        n0 = n;
                    else if (normals == 1)
                        n1 = n;
                    else
                        n2 = n;
                    normals++;
                }
                p += step;
                total += step;
            }
            if (total.LengthSquared <= 1e-8)
                return false;
            push = Flip(total);
            return true;
        }

        bool Deepest(SvoVector3 c, double half, double radius, out SvoVector3 push)
        {
            push = default;
            var m = Data.Metadata;
            double r = m.VoxelResolution, bottom = c.Y - half, top = c.Y + half;
            int x0 = Lower(c.X - radius, m.GridMin.X, r), y0 = Lower(bottom - radius, m.GridMin.Y, r), z0 = Lower(c.Z - radius, m.GridMin.Z, r);
            int x1 = Upper(c.X + radius, m.GridMin.X, r, m.SizeX), y1 = Upper(top + radius, m.GridMin.Y, r, m.SizeY), z1 = Upper(c.Z + radius, m.GridMin.Z, r, m.SizeZ);
            double best = 1e-4;
            bool found = false;
            for (int z = z0; z <= z1; z++)
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                if (!IsRawVoxelSolid(x, y, z))
                    continue;
                double vx = m.GridMin.X + x * r, vy = m.GridMin.Y + y * r, vz = m.GridMin.Z + z * r;
                double segY = top < vy ? top : bottom > vy + r ? bottom : SvoSmokeMath.Clamp(vy + r * .5, bottom, top);
                var delta = new SvoVector3(c.X - SvoSmokeMath.Clamp(c.X, vx, vx + r), segY - SvoSmokeMath.Clamp(segY, vy, vy + r), c.Z - SvoSmokeMath.Clamp(c.Z, vz, vz + r));
                double distSq = delta.LengthSquared;
                if (distSq >= radius * radius)
                    continue;
                double penetration;
                SvoVector3 candidate;
                if (distSq > 1e-12)
                {
                    double distance = Math.Sqrt(distSq);
                    penetration = radius - distance;
                    double inverse = 1 / distance;
                    candidate = new SvoVector3(delta.X * inverse * penetration, delta.Y * inverse * penetration, delta.Z * inverse * penetration);
                }
                else
                {
                    double ex = c.X - vx < vx + r - c.X ? -(c.X - vx + radius) : vx + r - c.X + radius;
                    double ey = segY - vy < vy + r - segY ? -(segY - vy + radius) : vy + r - segY + radius;
                    double ez = c.Z - vz < vz + r - c.Z ? -(c.Z - vz + radius) : vz + r - c.Z + radius;
                    double ax = Math.Abs(ex), ay = Math.Abs(ey), az = Math.Abs(ez);
                    if (ax <= ay && ax <= az)
                    {
                        penetration = ax;
                        candidate = new SvoVector3(ex, 0, 0);
                    }
                    else if (ay <= az)
                    {
                        penetration = ay;
                        candidate = new SvoVector3(0, ey, 0);
                    }
                    else
                    {
                        penetration = az;
                        candidate = new SvoVector3(0, 0, ez);
                    }
                }
                if (penetration > best)
                {
                    best = penetration;
                    push = candidate;
                    found = true;
                }
            }
            return found;
        }

        static int Lower(double p, double min, double r) => (int)SvoSmokeMath.Clamp(Math.Floor((p - min) / r), 0, int.MaxValue - 1);
        static int Upper(double p, double min, double r, int size) => (int)SvoSmokeMath.Clamp(Math.Floor((p - min) / r), -1, size - 1);
        public bool IsRawVoxelSolid(int x, int y, int z)
        {
            var m = Data.Metadata;
            if (m.NodeCount == 0 || x < 0 || y < 0 || z < 0 || x >= m.SizeX || y >= m.SizeY || z >= m.SizeZ)
                return false;
            int bx = x >> 2, by = y >> 2, bz = z >> 2, index = 0;
            for (int level = m.TreeDepth - 1; level >= 0; level--)
            {
                uint v = ReadWord(index);
                if (v == SvoCollisionData.SolidLeaf)
                    return true;
                uint mask = v >> 24;
                if (mask == 0)
                    return LeafSolid(v, x, y, z);
                int octant = ((bx >> level) & 1) | (((by >> level) & 1) << 1) | (((bz >> level) & 1) << 2);
                if ((mask & (1u << octant)) == 0)
                    return false;
                index = (int)(v & 0xffffff) + SvoSmokeMath.PopCount(mask & ((1u << octant) - 1));
            }
            uint leaf = ReadWord(index);
            return leaf == SvoCollisionData.SolidLeaf || LeafSolid(leaf, x, y, z);
        }

        bool LeafSolid(uint leaf, int x, int y, int z)
        {
            int bit = ((z & 3) << 4) | ((y & 3) << 2) | (x & 3);
            uint w = ReadWord(Data.Metadata.NodeCount + (int)(leaf & 0xffffff) * 2 + (bit >> 5));
            return ((w >> (bit & 31)) & 1) != 0;
        }
        // Preserve the original byte-array decoder too: the current public word accessors
        // otherwise add repeated Memory.Span/range checks and exaggerate baseline costs on IL2CPP.
        uint ReadWord(int word)
        {
            int i = packedOffset + word * 4;
            return (uint)(packed[i] | packed[i + 1] << 8 | packed[i + 2] << 16 | packed[i + 3] << 24);
        }
    }
}

namespace SplatCollision
{
    internal static class SvoSmokeMath
    {
        internal static bool Finite(double v)=>!double.IsNaN(v)&&!double.IsInfinity(v);
        internal static double Clamp(double v,double min,double max)=>System.Math.Max(min,System.Math.Min(max,v));
        internal static int PopCount(uint n){n-=(n>>1)&0x55555555u;n=(n&0x33333333u)+((n>>2)&0x33333333u);return (int)((((n+(n>>4))&0x0f0f0f0fu)*0x01010101u)>>24);}
    }
}
