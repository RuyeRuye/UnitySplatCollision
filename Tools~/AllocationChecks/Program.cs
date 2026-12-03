using System;
using SplatCollision;

static class Program
{
    sealed class Source : ICollisionProvider
    {
        readonly CollisionProviderSnapshot snapshot;

        internal Source(CollisionProviderSnapshot snapshot) { this.snapshot = snapshot; }

        public CollisionProviderSnapshot Capture() => snapshot;
    }

    static void Main()
    {
        long start = GC.GetAllocatedBytesForCurrentThread();
        var probe = new byte[1024 * 1024];
        long probeBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        GC.KeepAlive(probe);
        if (probeBytes < 1024 * 1024) throw new Exception("Allocation counter is not valid.");
        var data = SvoCollisionData.FromBytes(new SvoMetadata("1.1", default, new SvoVector3(4, 4, 4), 1, 4, 0, 1, 2), new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
        foreach (int mode in new[] { 1, 33, 8 })
        {
            using var context = new CollisionContext();
            for (int i = 0; i < mode; i++)
            {
                var frame = new MotionFrameSnapshot(new SvoVector3(mode == 33 ? 100 * i : 0, 0, 0), new SvoVector3(1, 0, 0), new SvoVector3(0, 1, 0), new SvoVector3(0, 0, -1), 1);
                context.Register(new Source(new SvoProviderSnapshot(data, frame)));
            }
            var ray = new CollisionRayRequest(new SvoVector3(1.5, 3, -1.5), new SvoVector3(0, -1, 0), 10);
            var shape = new CollisionShape(new SvoVector3(1.5, 1.7, -1.5), .2, new SvoVector3(0, 1, 0), .55);
            Action operation = () =>
            {
                using var scope = context.BeginQuery();
                for (int i = 0; i < 5; i++)
                    if (scope.Raycast(ray, out _, out bool hit) != CollisionQueryStatus.Complete || !hit) throw new Exception("Ray failed.");
                if (!scope.Resolve(shape).Converged) throw new Exception("Correction failed.");
            };
            for (int i = 0; i < 2000; i++) operation();
            start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 10000; i++) operation();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - start;
            Console.WriteLine("providers=" + mode + " operations=10000 warmed managedBytes=" + allocated);
            if (allocated != 0) throw new Exception("Warmed engine-free query loop allocated.");
        }
        Console.WriteLine("PASS: calibrated .NET allocation counter; engine-free SVO scope/ray/resolve loops only, not Unity wrappers or native backend.");
    }
}
