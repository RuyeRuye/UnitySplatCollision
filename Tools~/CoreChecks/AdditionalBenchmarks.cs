using System;
using System.Diagnostics;
using SplatCollision;

// Extra optimized-only workloads; not represented as an old-release speed comparison.
internal static class AdditionalBenchmarks
{
    static bool sink;

    internal static void Run()
    {
        foreach (string label in new[] { "empty", "solid", "periodic", "deep-sparse" })
        {
            uint[] nodes = label == "solid" ? new uint[] { 0xff000000 } : label == "deep-sparse" ?
                new uint[] { 0x85000001, 0xff000000, 0, 0xa8000004, 1, 0x11000007, 2, 0, 0xff000000 } : new uint[] { 0 };
            uint[] leaves = label == "solid" ? Array.Empty<uint>() : label == "deep-sparse" ?
                new uint[] { 0x8214000f, 0x5ca31008, 0xffff0000, 0x11008811, 0, 0x00800000 } :
                label == "empty" ? new uint[] { 0, 0 } : new uint[] { 0xaaaaaaaa, 0x55555555 };
            var bytes = new byte[4 * (nodes.Length + leaves.Length)];
            for (int i = 0; i < nodes.Length + leaves.Length; i++)
            {
                uint word = i < nodes.Length ? nodes[i] : leaves[i - nodes.Length];
                for (int k = 0; k < 4; k++) bytes[i * 4 + k] = (byte)(word >> (8 * k));
            }
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(32, 20, 28), 1, 4, 3, nodes.Length, leaves.Length);
            var q = new SvoVoxelCollision(SvoCollisionData.TakeOwnership(metadata, bytes));
            var mover = new SvoSphereMover { Collision = q };
            var random = new Random(13821);
            var points = new SvoVector3[128];
            var directions = new SvoVector3[128];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new SvoVector3(random.NextDouble() * 32, random.NextDouble() * 20, random.NextDouble() * 28);
                directions[i] = new SvoVector3(random.NextDouble() - .5, random.NextDouble() - .5, random.NextDouble() - .5).Normalized;
            }
            Sample(label + " ray", () => { for (int i = 0; i < 128; i++) sink ^= q.QueryRay(points[i], directions[i], 100, out _, (i & 1) == 0); }, 128);
            Sample(label + " capsule", () => { for (int i = 0; i < 128; i++) sink ^= q.QueryCapsule(points[i], .55, .2, out _); }, 128);
            Sample(label + " normal", () => { for (int i = 0; i < 8; i++) sink ^= q.QuerySurfaceNormal(points[i], directions[i]).IsFinite; }, 8);
            Sample(label + " sweep", () => { for (int i = 0; i < 4; i++) { mover.Reset(points[i]); sink ^= mover.Move(points[i], directions[i]).IsFinite; } }, 4);
        }
    }

    static void Sample(string label, Action batch, int count)
    {
        for (int i = 0; i < 3; i++) batch();
        var samples = new double[11];
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int k = 0; k < 4; k++) batch();
            samples[i] = (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / (4 * count);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Array.Sort(samples);
        Console.WriteLine($"EXTRA {label} median_us={samples[5]:F4} p95_us={samples[10]:F4} allocated={allocated}");
    }
}
