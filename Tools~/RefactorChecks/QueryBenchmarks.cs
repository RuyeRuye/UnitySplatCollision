using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using SplatCollision;
using SplatCollision.UnityPhysics;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SplatQueryBenchmarks
{
    [Serializable]
    public sealed class Row
    {
        public string workload;
        public int providers, samples, operationsPerSample;
        public double medianUs, p95Us;
        public double? bytesPerOperation;
        public double rayCalls, normalCalls, correctionCalls, residualCalls;
    }

    [Serializable]
    public sealed class Report
    {
        public string environment = "Unity Editor Mono, warmed query microbenchmark, not Player or full-controller frame timing";
        public bool allocationCounterValid;
        public long allocationProbeBytes;
        public Row[] rows;
    }

    static bool allocationCounterValid;

    sealed class Meter : CollisionProviderSnapshot, ICollisionProvider
    {
        CollisionProviderSnapshot current;
        readonly ICollisionProvider live;
        internal long Rays, Normals, Corrections, Residuals;

        internal Meter(CollisionProviderSnapshot snapshot, ICollisionProvider live = null)
        {
            current = snapshot; this.live = live;
        }

        public CollisionProviderSnapshot Capture()
        {
            if (live != null) current = live.Capture();
            return this;
        }

        internal void ResetCounts() { Rays = Normals = Corrections = Residuals = 0; }

        public override CollisionQueryStatus Status => current.Status;

        public override CollisionBounds Bounds => current.Bounds;

        public override CollisionCapabilities Capabilities => current.Capabilities;

        public override long Revision => current.Revision;

        public override double ContactMargin => current.ContactMargin;

        public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
        {
            Rays++; return current.Raycast(ray, filter, out hit, out found);
        }

        public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            Normals++; return current.GetNormal(hit, out normal);
        }

        public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap) => current.QueryOverlap(shape, filter, out overlap);

        public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
        {
            Corrections++; return current.ResolveCorrection(shape, filter, out correction);
        }

        public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
        {
            Residuals++; return current.EvaluateResidual(shape, filter, out residual);
        }
    }

    static Row Measure(string name, Action operation, List<Meter> meters, int providers)
    {
        const int samples = 21, iterations = 150;
        for (int i = 0; i < 200; i++) operation();
        foreach (var meter in meters) meter.ResetCounts();
        var times = new double[samples];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int s = 0; s < samples; s++)
        {
            long start = Stopwatch.GetTimestamp();
            for (int i = 0; i < iterations; i++) operation();
            times[s] = (Stopwatch.GetTimestamp() - start) * 1000000d / Stopwatch.Frequency / iterations;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Array.Sort(times);
        var row = new Row { workload = name, providers = providers, samples = samples, operationsPerSample = iterations, medianUs = times[samples / 2], p95Us = times[19], bytesPerOperation = allocationCounterValid ? allocated / (double)(samples * iterations) : (double?)null };
        foreach (var meter in meters)
        {
            double divisor = samples * iterations;
            row.rayCalls += meter.Rays / divisor; row.normalCalls += meter.Normals / divisor;
            row.correctionCalls += meter.Corrections / divisor; row.residualCalls += meter.Residuals / divisor;
        }
        return row;
    }

    static MotionFrameSnapshot Frame(SvoVector3 origin) => new MotionFrameSnapshot(origin, new SvoVector3(1, 0, 0), new SvoVector3(0, 1, 0), new SvoVector3(0, 0, -1), 1);

    public static async Task<string> Run()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Run in Play Mode.");
        long beforeProbe = GC.GetAllocatedBytesForCurrentThread();
        var probe = new byte[1024 * 1024];
        long probeBytes = GC.GetAllocatedBytesForCurrentThread() - beforeProbe;
        GC.KeepAlive(probe);
        allocationCounterValid = probeBytes >= 1024 * 1024;
        var scene = SceneManager.CreateScene("temporary SplatCollision query benchmark", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        try
        {
            var floor = new GameObject("temporary native benchmark floor"); SceneManager.MoveGameObjectToScene(floor, scene);
            floor.transform.position = new Vector3(1002, 100.5f, 998);
            floor.AddComponent<BoxCollider>().size = new Vector3(4, 1, 4);
            var backendObject = new GameObject("temporary native benchmark backend"); backendObject.SetActive(false);
            SceneManager.MoveGameObjectToScene(backendObject, scene);
            var backend = backendObject.AddComponent<SplatUnityPhysicsBackend>(); backendObject.SetActive(true);
            if (backend.LastError != null) throw new Exception(backend.LastError);
            await Awaitable.NextFrameAsync();
            var data = SvoCollisionData.FromBytes(new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2), new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
            var core = new SvoVoxelCollision(data);
            var origin = new SvoVector3(1000, 100, 1000);
            var frame = Frame(origin);
            var ray = new CollisionRayRequest(frame.ToWorldPoint(new SvoVector3(1.5, 3, 1.5)), new SvoVector3(0, -1, 0), 10);
            var capsule = new CollisionShape(frame.ToWorldPoint(new SvoVector3(1.5, 1.7, 1.5)), .2, new SvoVector3(0, 1, 0), .55);
            var rows = new List<Row>(); var empty = new List<Meter>();
            rows.Add(Measure("unchanged Core baseline: five floor rays + capsule correction", () =>
            {
                for (int i = 0; i < 5; i++) if (!core.QueryRay(new SvoVector3(1.5, 3, 1.5), new SvoVector3(0, -1, 0), 10, out _)) throw new Exception("Baseline ray missed.");
                if (!core.QueryCapsule(new SvoVector3(1.5, 1.7, 1.5), .55, .2, out _)) throw new Exception("Baseline correction missing.");
            }, empty, 1));
            rows[0].rayCalls = 5; rows[0].correctionCalls = 1;
            foreach (string mode in new[] { "single", "32 distant sources", "8 local sources", "SVO + native" })
            {
                using var context = new CollisionContext(); var meters = new List<Meter>();
                int count = mode == "32 distant sources" ? 33 : mode == "8 local sources" ? 8 : 1;
                for (int i = 0; i < count; i++)
                {
                    var f = mode == "32 distant sources" && i > 0 ? Frame(origin + new SvoVector3(i * 100, 0, 0)) : frame;
                    var meter = new Meter(new SvoProviderSnapshot(data, f)); meters.Add(meter); context.Register(meter);
                }
                if (mode == "SVO + native")
                {
                    var meter = new Meter(backend.Capture(), backend); meters.Add(meter); context.Register(meter);
                }
                rows.Add(Measure(mode + ": scope + five rays + converged correction", () =>
                {
                    using var scope = context.BeginQuery();
                    for (int i = 0; i < 5; i++)
                        if (scope.Raycast(ray, out _, out bool hit) != CollisionQueryStatus.Complete || !hit) throw new Exception("Composed ray failed.");
                    var result = scope.Resolve(capsule);
                    if (!result.Converged) throw new Exception("Composed correction failed: " + result.Status);
                }, meters, meters.Count));
                rows.Add(Measure(mode + ": scope + final residual only", () =>
                {
                    using var scope = context.BeginQuery();
                    if (scope.EvaluateResidual(capsule.At(capsule.Center + new SvoVector3(0, .0501, 0)), out _, out var tolerance) != CollisionQueryStatus.Complete || tolerance != CollisionToleranceState.Within) throw new Exception("Residual failed.");
                }, meters, meters.Count));
                var withNormal = new CollisionRayRequest(ray.Origin, ray.Direction, ray.MaxDistance, false, true);
                rows.Add(Measure(mode + ": scope + winner normal", () =>
                {
                    using var scope = context.BeginQuery();
                    if (scope.Raycast(withNormal, out var hit, out bool found) != CollisionQueryStatus.Complete || !found || !hit.HasNormal) throw new Exception("Normal failed.");
                }, meters, meters.Count));
            }
            return Newtonsoft.Json.JsonConvert.SerializeObject(new Report { rows = rows.ToArray(), allocationCounterValid = allocationCounterValid, allocationProbeBytes = probeBytes }, Newtonsoft.Json.Formatting.Indented);
        }
        finally
        {
            if (scene.IsValid())
            {
                var unload = SceneManager.UnloadSceneAsync(scene);
                while (!unload.isDone) await Awaitable.NextFrameAsync();
            }
        }
    }
}
