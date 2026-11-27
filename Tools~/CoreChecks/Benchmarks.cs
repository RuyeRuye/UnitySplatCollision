using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using SplatCollision;

internal static class Benchmarks
{
    static bool sink;
    internal static void Run(SvoVoxelCollision room,string jsonPath)
    {
        Measure("room",room);
        if(jsonPath==null)return;
        using var json=JsonDocument.Parse(File.ReadAllText(jsonPath));var m=json.RootElement;var b=m.GetProperty("gridBounds");
        SvoVector3 V(JsonElement a)=>new SvoVector3(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());
        var meta=new SvoMetadata(m.GetProperty("version").GetString(),V(b.GetProperty("min")),V(b.GetProperty("max")),m.GetProperty("voxelResolution").GetDouble(),m.GetProperty("leafSize").GetInt32(),m.GetProperty("treeDepth").GetInt32(),m.GetProperty("nodeCount").GetInt32(),m.GetProperty("leafDataCount").GetInt32());
        var bytes=File.ReadAllBytes(jsonPath.Substring(0,jsonPath.Length-5)+".bin");
        long before=GC.GetAllocatedBytesForCurrentThread();var watch=Stopwatch.StartNew();var data=SvoCollisionData.FromBytes(meta,bytes);watch.Stop();
        Console.WriteLine($"BENCH load copy+validate ms={watch.Elapsed.TotalMilliseconds:F3} allocated={GC.GetAllocatedBytesForCurrentThread()-before} bytes={bytes.Length}");
        Measure("real",new SvoVoxelCollision(data));
    }
    static void Measure(string label,SvoVoxelCollision q)
    {
        var m=q.Data.Metadata;var random=new Random(13821);var origins=new SvoVector3[256];var dirs=new SvoVector3[256];
        for(int i=0;i<origins.Length;i++)
        {
            origins[i]=m.GridMin+new SvoVector3(random.NextDouble()*(m.GridMax.X-m.GridMin.X),random.NextDouble()*(m.GridMax.Y-m.GridMin.Y),random.NextDouble()*(m.GridMax.Z-m.GridMin.Z));
            dirs[i]=new SvoVector3(random.NextDouble()-.5,random.NextDouble()-.5,random.NextDouble()-.5).Normalized;
        }

        void Rays(){for(int j=0;j<256;j++)sink^=q.QueryRay(origins[j],dirs[j],100,out _,(j&1)==0);}
        void Shapes(){for(int j=0;j<256;j++)sink^=q.QueryCapsule(origins[j],.55,.2,out _);}
        Sample(label+" ray",Rays);Sample(label+" capsule",Shapes);
    }
    static void Sample(string label,Action batch)
    {
        for(int i=0;i<3;i++)batch();var samples=new double[11];long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<samples.Length;i++){long start=Stopwatch.GetTimestamp();for(int k=0;k<4;k++)batch();samples[i]=(Stopwatch.GetTimestamp()-start)*1e6/Stopwatch.Frequency/1024;}
        long allocation=GC.GetAllocatedBytesForCurrentThread()-before;Array.Sort(samples);
        Console.WriteLine($"BENCH {label} median_us={samples[5]:F4} p95_us={samples[10]:F4} allocated={allocation}");
    }
}
