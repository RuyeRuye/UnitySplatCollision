using System;
using System.Diagnostics;
using UnityEngine;

namespace SplatCollision.Validation
{
    // Same binary, same seeded inputs and interface dispatch for both the retained scalar oracle and optimized path.
    internal static class SvoRuntimeBenchmark
    {
        static bool sink;
        internal static void Run(SvoCollisionData data)
        {
            var m=data.Metadata;var random=new System.Random(13821);var origins=new SvoVector3[256];var directions=new SvoVector3[256];
            for(int i=0;i<origins.Length;i++)
            {
                origins[i]=m.GridMin+new SvoVector3(random.NextDouble()*(m.GridMax.X-m.GridMin.X),random.NextDouble()*(m.GridMax.Y-m.GridMin.Y),random.NextDouble()*(m.GridMax.Z-m.GridMin.Z));
                directions[i]=new SvoVector3(random.NextDouble()-.5,random.NextDouble()-.5,random.NextDouble()-.5).Normalized;
            }
            Measure("scalar",new SvoSmokeScalarQueries(data),origins,directions);
            Measure("optimized",new SvoVoxelCollision(data),origins,directions);
        }

        static void Measure(string path,ISvoCollision q,SvoVector3[] origins,SvoVector3[] directions)
        {
            Sample(path+" ray",256,()=>{for(int j=0;j<256;j++)sink^=q.QueryRay(origins[j],directions[j],100,out _,(j&1)==0);});
            Sample(path+" capsule",256,()=>{for(int j=0;j<256;j++)sink^=q.QueryCapsule(origins[j],.55,.2,out _);});
            Sample(path+" normal",16,()=>{for(int j=0;j<16;j++)sink^=q.QuerySurfaceNormal(origins[j],directions[j]).Y>0;});
            var mover=new SvoSphereMover(){Collision=q};
            Sample(path+" sweep",8,()=>{for(int j=0;j<8;j++){mover.Reset(origins[j]);sink^=mover.Move(origins[j],directions[j]*.15).Y>0;}});
        }

        static void Sample(string label,int count,Action batch)
        {
            for(int i=0;i<3;i++)batch();var samples=new double[11];long before=GC.GetAllocatedBytesForCurrentThread();
            for(int i=0;i<samples.Length;i++){long start=Stopwatch.GetTimestamp();for(int k=0;k<4;k++)batch();samples[i]=(Stopwatch.GetTimestamp()-start)*1e6/Stopwatch.Frequency/(4*count);}
            long allocation=GC.GetAllocatedBytesForCurrentThread()-before;Array.Sort(samples);
            UnityEngine.Debug.Log($"SVO_BENCH {label} median_us={samples[5]:F4} p95_us={samples[10]:F4} allocated={allocation}");
        }
    }
}
