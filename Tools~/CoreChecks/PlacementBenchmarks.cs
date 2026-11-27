using System;
using System.Collections.Generic;
using System.Diagnostics;
using SplatCollision;

internal static class PlacementBenchmarks
{
    static readonly List<uint> nodes = new List<uint>(), leaves = new List<uint>();

    static void Build(int index, int x, int y, int z, int extent, bool floor)
    {
        if (extent > 4)
        {
            int first = nodes.Count;
            nodes[index] = 0xff000000u | (uint)first;
            for (int i = 0; i < 8; i++) nodes.Add(0);
            int h = extent / 2;
            for (int i = 0; i < 8; i++) Build(first + i, x + ((i & 1) == 0 ? 0 : h), y + ((i & 2) == 0 ? 0 : h), z + ((i & 4) == 0 ? 0 : h), h, floor);
            return;
        }
        nodes[index] = (uint)(leaves.Count / 2);
        uint low = 0, high = 0;
        for (int zz = 0; zz < 4; zz++) for (int yy = 0; yy < 4; yy++) for (int xx = 0; xx < 4; xx++)
        {
            bool solid = floor ? y + yy == 0 : ((x + xx) * 7 + (y + yy) * 11 + (z + zz) * 13) % 23 == 0;
            if (!solid) continue;
            int bit = zz * 16 + yy * 4 + xx;
            if (bit < 32) low |= 1u << bit; else high |= 1u << (bit - 32);
        }
        leaves.Add(low); leaves.Add(high);
    }

    static SvoVoxelCollision Grid(bool floor)
    {
        nodes.Clear(); leaves.Clear(); nodes.Add(0); Build(0, 0, 0, 0, 32, floor);
        var bytes = new byte[(nodes.Count + leaves.Count) * 4];
        for (int i = 0; i < nodes.Count + leaves.Count; i++)
        {
            uint w = i < nodes.Count ? nodes[i] : leaves[i - nodes.Count];
            for (int j = 0; j < 4; j++) bytes[i * 4 + j] = (byte)(w >> (8 * j));
        }
        return new SvoVoxelCollision(SvoCollisionData.TakeOwnership(new SvoMetadata("1.1", default, new SvoVector3(32, 32, 32), 1, 4, 3, nodes.Count, leaves.Count), bytes));
    }

    internal static void Run()
    {
        var floor = Grid(true); var sparse = Grid(false);
        foreach (var kind in new[] { SvoPlacementKind.Surface, SvoPlacementKind.Standable, SvoPlacementKind.LocallyReachable })
            Measure("floor " + kind, floor, new SvoPlacementRequest(new SvoVector3(16.5, 1, 16.5), 8, 1, 8, kind, new SvoVector3(16.5, 1.2, 16.5)));
        Measure("sparse Surface", sparse, new SvoPlacementRequest(new SvoVector3(16.5, 16.5, 16.5), 8, 8, 8, SvoPlacementKind.Surface));
    }

    static void Measure(string label, SvoVoxelCollision q, SvoPlacementRequest request)
    {
        var context = new SvoPlacementContext();
        for (int i = 0; i < 12; i++) context.Search(q, request);
        var samples = new double[21];
        long alloc = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int k = 0; k < 4; k++) context.Search(q, request);
            samples[i] = (Stopwatch.GetTimestamp() - start) * 1e6 / Stopwatch.Frequency / 4;
        }
        alloc = GC.GetAllocatedBytesForCurrentThread() - alloc;
        var result = context.Result; Array.Sort(samples);
        Console.WriteLine($"PLACEMENT {label} median_us={samples[10]:F4} p95_us={samples[19]:F4} allocated={alloc}");
        Console.WriteLine($"PLACETRACE {label} {result.Status} {result.HasCandidate} {result.VisitedVoxels} {result.CandidateCount} {result.TestedEdges} {result.Candidate.SurfacePoint.X:R},{result.Candidate.SurfacePoint.Y:R},{result.Candidate.SurfacePoint.Z:R}");
    }
}
