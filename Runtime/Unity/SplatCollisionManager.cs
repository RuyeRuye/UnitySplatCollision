using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Optional participants are discovered once when Scene Reload is disabled, never per frame.</summary>
    public interface ISplatCollisionParticipant
    {
        void RegisterCollisionService(SplatCollisionManager manager);
    }

    /// <summary>Stateful ordinary C# service. No hidden GameObject and no Inspector binding.</summary>
    public sealed class SplatCollisionManager : IDisposable
    {
        static SplatCollisionManager instance;
        static bool stopping, bootstrapped;
        static int mainThread;
        readonly int ownerThread = Environment.CurrentManagedThreadId;
        readonly CollisionContext context = new CollisionContext();

        public CollisionContext Context
        {
            get
            {
                if (Environment.CurrentManagedThreadId != ownerThread)
                    throw new InvalidOperationException("Unity collision services are main-thread only.");
                return context;
            }
        }

        public bool IsReady => !stopping && bootstrapped;

        public static SplatCollisionManager Default
        {
            get
            {
                if (mainThread != Environment.CurrentManagedThreadId)
                    throw new InvalidOperationException("The default collision service is main-thread only.");
                if (!Application.isPlaying || stopping)
                    throw new InvalidOperationException("The default collision service is only available in an active runtime session.");
                return instance ??= new SplatCollisionManager();
            }
        }

        public static bool TryGetExisting(out SplatCollisionManager manager)
        {
            manager = instance;
            return manager != null && !stopping && Environment.CurrentManagedThreadId == mainThread;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetSession()
        {
            mainThread = Environment.CurrentManagedThreadId;
            Shutdown();
            stopping = false;
            bootstrapped = false;

            Application.quitting -= Shutdown;
            Application.quitting += Shutdown;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void RestoreParticipants()
        {
            // Handles disabled Scene/Domain Reload as well as ordinary initial loading.
            var objects = UnityEngine.Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
            foreach (var item in objects)
                if (item != null && item.isActiveAndEnabled && Application.IsPlaying(item.gameObject) && item.gameObject.scene.IsValid() && item.gameObject.scene.isLoaded && item is ISplatCollisionParticipant participant)
                    participant.RegisterCollisionService(Default);
            bootstrapped = true;
        }

        internal static void Shutdown()
        {
            stopping = true;
            var old = instance;
            instance = null;
            old?.Dispose();
        }

        public void Dispose() => context.Dispose();
    }

    internal sealed class SvoUnitySourceProvider : ICollisionProvider
    {
        readonly SvoCollider source;
        SvoCollisionData previousData;
        Matrix4x4 previousMatrix;
        int previousLayer = -1;
        CollisionProviderSnapshot snapshot;
        UnavailableSourceSnapshot unavailable;

        internal SvoUnitySourceProvider(SvoCollider source)
        {
            this.source = source;
        }

        // A source can stay disabled indefinitely. Waiting for another Capture would pin the last BIN.
        internal void Invalidate()
        {
            previousData = null;
            snapshot = null;
        }

        public CollisionProviderSnapshot Capture()
        {
            if (source == null || !source.TryGetInstance(out var data))
            {
                // Keep layer and owner even before the first successful load. An excluded source
                // must not turn unrelated queries into Unavailable. Never mutate a leased snapshot.
                int layer = source == null ? -1 : source.gameObject.layer;
                if (unavailable == null || unavailable.Layer != layer)
                    unavailable = new UnavailableSourceSnapshot(source, layer);
                return unavailable;
            }
            var matrix = data.Mapping.WorldFromCanonical;
            if (snapshot == null || !ReferenceEquals(previousData, data.Data) || !previousMatrix.Equals(matrix) || previousLayer != source.gameObject.layer)
            {
                previousData = data.Data;
                previousMatrix = matrix;
                previousLayer = source.gameObject.layer;
                snapshot = new SvoProviderSnapshot(data.Data, SvoMotionFrame.Numeric(data.Mapping), previousLayer, source);
            }
            return snapshot;
        }
    }

    internal sealed class UnavailableSourceSnapshot : CollisionProviderSnapshot
    {
        internal UnavailableSourceSnapshot(SvoCollider owner, int layer)
        {
            Owner = owner;
            Layer = layer;
        }

        public override object Owner { get; }

        public override CollisionQueryStatus Status => CollisionQueryStatus.Unavailable;

        public override CollisionBounds Bounds => default;

        public override int Layer { get; }

        public override CollisionQueryStatus Raycast(in CollisionRayRequest ray, in CollisionFilter filter, out CollisionHit hit, out bool found)
        {
            hit = default;
            found = false;
            return Status;
        }

        public override CollisionQueryStatus GetNormal(in CollisionHit hit, out SvoVector3 normal)
        {
            normal = default;
            return Status;
        }

        public override CollisionQueryStatus QueryOverlap(in CollisionShape shape, in CollisionFilter filter, out bool overlap)
        {
            overlap = false;
            return Status;
        }

        public override CollisionQueryStatus ResolveCorrection(in CollisionShape shape, in CollisionFilter filter, out SvoVector3 correction)
        {
            correction = default;
            return Status;
        }

        public override CollisionQueryStatus EvaluateResidual(in CollisionShape shape, in CollisionFilter filter, out CollisionResidual residual)
        {
            residual = default;
            return Status;
        }
    }
}
