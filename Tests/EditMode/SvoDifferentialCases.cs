using System;

namespace SplatCollision
{
    // Shared by NUnit and the engine-free checker; expectations come from the retained scalar port.
    internal static class SvoDifferentialCases
    {
        internal static void Run()
        {
            for (int legacy = 0; legacy < 2; legacy++)
                for (int fixture = 0; fixture < 3; fixture++)
                {
                    var min = new SvoVector3(-2, -1, -4);
                    double res = .25;
                    int depth = 3;
                    uint[] nodes = fixture == 0 ? new uint[] { 0x85000001, 0xff000000, 0, 0xa8000004, 1, 0x11000007, 2, 0, 0xff000000 } :
                        fixture == 1 ? new uint[] { 0 } : new uint[] { 0xff000000 };
                    uint[] leaves = fixture == 2 ? Array.Empty<uint>() : new uint[] { 0x8214000f, 0x5ca31008, 0xffff0000, 0x11008811, 0, 0x00800000 };
                    var bytes = new byte[(nodes.Length + leaves.Length) * 4];
                    for (int i = 0; i < nodes.Length + leaves.Length; i++)
                    {
                        uint word = i < nodes.Length ? nodes[i] : leaves[i - nodes.Length];
                        for (int k = 0; k < 4; k++)
                            bytes[i * 4 + k] = (byte)(word >> (k * 8));
                    }
                    var metadata = new SvoMetadata(legacy == 0 ? "1.1" : "1.0", min, min + new SvoVector3(32, 20, 28) * res, res, 4, depth, nodes.Length, leaves.Length);
                    var data = SvoCollisionData.FromBytes(metadata, bytes);
                    var q = new SvoVoxelCollision(data);
                    var reference = new ScalarReferenceQueries(data);
                    var rng = new Random(471 + fixture);
                    for (int i = 0; i < 1600; i++)
                    {
                        var o = min + new SvoVector3(rng.NextDouble() * 10 - 1, rng.NextDouble() * 7 - 1, rng.NextDouble() * 9 - 1);
                        var d = new SvoVector3(rng.NextDouble() - .5, rng.NextDouble() - .5, rng.NextDouble() - .5).Normalized;
                        if (i % 4 == 0)
                        {
                            o = min + new SvoVector3(i % 33, i % 21, i % 29) * res;
                            d = new SvoVector3(1, 1, 1);
                        }
                        if (i % 11 == 0)
                            d = new SvoVector3(0, -1, 0);
                        if (i % 17 == 0)
                            d = new SvoVector3(-1, -1, -1);
                        if (legacy != 0)
                        {
                            o = new SvoVector3(-o.X, -o.Y, o.Z);
                            d = new SvoVector3(-d.X, -d.Y, d.Z);
                        }
                        bool a = q.QueryRay(o, d, 20, out var h, (i & 1) == 0), b = reference.QueryRay(o, d, 20, out var expected, (i & 1) == 0);
                        if (a != b)
                            throw new Exception("Differential ray presence");
                        if (a)
                        {
                            Near(h.Parameter, expected.Parameter);
                            Vec(h.Point, expected.Point);
                            if (h.ExitSolid != expected.ExitSolid || h.VoxelX != expected.VoxelX || h.VoxelY != expected.VoxelY || h.VoxelZ != expected.VoxelZ)
                                throw new Exception("Differential ray identity");
                            if (i % 23 == 0)
                                Vec(q.QuerySurfaceNormal(h.Point, d), reference.QuerySurfaceNormal(h.Point, d));
                        }
                        if (i % 3 != 0)
                            continue;
                        double radius = .05 + rng.NextDouble() * .4, half = rng.NextDouble() * .7;
                        a = q.QueryCapsule(o, half, radius, out var push);
                        b = reference.QueryCapsule(o, half, radius, out var target);
                        if (a != b)
                            throw new Exception("Differential capsule presence");
                        Vec(push, target);
                    }
                    var sliced = new byte[bytes.Length + 5];
                    Array.Copy(bytes, 0, sliced, 3, bytes.Length);
                    var borrowed = SvoCollisionData.Borrow(metadata, new ReadOnlyMemory<byte>(sliced, 3, bytes.Length));
                    for (int i = 0; i < metadata.NodeCount; i++)
                        if (data.NodeWord(i) != borrowed.NodeWord(i))
                            throw new Exception("Borrowed unaligned slice");
                }
        }

        static void Near(double a, double b)
        {
            if (!SvoMath.Finite(a) || !SvoMath.Finite(b) || Math.Abs(a - b) > 1e-8)
                throw new Exception("Differential scalar");
        }

        static void Vec(SvoVector3 a, SvoVector3 b)
        {
            Near(a.X, b.X);
            Near(a.Y, b.Y);
            Near(a.Z, b.Z);
        }
    }
}
