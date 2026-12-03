using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Latest load attempt state; failed replacement may retain usable old data.</summary>
    public enum SvoLoadState
    {
        /// <summary>No committed source data.</summary>
        Unloaded,

        /// <summary>Replacement is loading; wrapper queries are suspended.</summary>
        Loading,

        /// <summary>Data committed successfully.</summary>
        Ready,

        /// <summary>Latest load failed; old valid data may remain usable.</summary>
        Failed,
    }

    /// <summary>Main-thread Unity source with transactional loading and explicit root/calibration.</summary>
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class SvoCollider : MonoBehaviour, ISplatCollisionParticipant
    {
        [SerializeField] SvoCollisionAsset asset;
        [SerializeField, Tooltip("Shared scene frame. Empty uses world space until explicitly configured.")] Transform root;
        [SerializeField] SvoCoordinateMapping mapping = new SvoCoordinateMapping();
        [SerializeField] bool loadOnEnable = true;
        [SerializeField] bool showCollision = true;
        [SerializeField] bool showWhenUnselected;
        [SerializeField, HideInInspector] bool hadRoot;
        SvoCollisionInstance instance;
        CancellationTokenSource request;
        int generation;
        bool hasMappingCache, mappingCacheValid, mappingFailed;
        SvoMappingKey mappingKey;
        SvoMappingSnapshot mappingSnapshot;
        string mappingError;
        SvoUnitySourceProvider provider;
        SplatCollisionManager registeredManager;

        public void RegisterCollisionService(SplatCollisionManager manager)
        {
            if (!isActiveAndEnabled) return;
            if (provider == null) provider = new SvoUnitySourceProvider(this);
            if (!ReferenceEquals(registeredManager, manager)) registeredManager?.Context.Unregister(provider);
            registeredManager = manager;
            manager.Context.Register(provider);
        }

        internal static event Action ActiveSourcesChanged;

        /// <summary>Assigned self-contained packed asset; dynamic data can be used without one.</summary>
        public SvoCollisionAsset Asset => asset;

        /// <summary>Configured scene frame; destruction does not silently revert to world coordinates.</summary>
        public Transform Root => root;

        /// <summary>Current coordinate calibration/snapshot; capture changes before using it.</summary>
        public SvoCoordinateMapping Mapping => mapping;

        /// <summary>Whether Editor collision visualization is enabled.</summary>
        public bool ShowCollision => showCollision;

        /// <summary>Whether Editor visualization persists when neither source nor Root is selected.</summary>
        public bool ShowWhenUnselected => showWhenUnselected;

        /// <summary>Latest load attempt, not the engagement state of a motor.</summary>
        public SvoLoadState LoadState { get; private set; }

        /// <summary>Latest load, mapping or readiness failure; null after successful recovery.</summary>
        public string LastError { get; private set; }

        /// <summary>Whether a data instance is retained, even while loading or mapping is invalid.</summary>
        public bool HasData => instance != null;

        /// <summary>Whether wrapper queries can use valid data now; Loading deliberately pauses them.</summary>
        public bool IsReady => isActiveAndEnabled && LoadState != SvoLoadState.Loading && TryGetInstance(out _);

        /// <summary>Revision incremented on committed data, explicit reconfiguration or unload.</summary>
        public int DataVersion { get; private set; }

        /// <summary>Main-thread notification for loading, committed data and lifecycle changes.</summary>
        public event Action Changed;

        void OnEnable()
        {
            // Unity can deserialize an unassigned Object as a fake-null wrapper; it is not a configured Root.
            hadRoot |= root != null;
            ActiveSourcesChanged?.Invoke();
            if (loadOnEnable && asset != null)
                LoadAsset(asset);
            if (Application.IsPlaying(gameObject)) RegisterCollisionService(SplatCollisionManager.Default);
        }

        void OnDisable()
        {
            if (provider != null) registeredManager?.Context.Unregister(provider);
            registeredManager = null;
            Unload();
            ActiveSourcesChanged?.Invoke();
        }

        void OnValidate()
        {
            // Unity can deserialize an unassigned Object as a fake-null wrapper; it is not a configured Root.
            hadRoot |= root != null;
            hasMappingCache = false;
            ActiveSourcesChanged?.Invoke();
        }

        /// <summary>Binds asset, Root and optional mapping, cancelling any in-flight load before replacing configuration.</summary>
        public void Configure(SvoCollisionAsset source, Transform sceneRoot, SvoCoordinateMapping coordinateMapping = null, bool loadImmediately = true)
        {
            hasMappingCache = false;

            CancelRequest();
            asset = source;
            root = sceneRoot;
            hadRoot = !ReferenceEquals(sceneRoot, null);
            if (coordinateMapping != null)
                mapping = coordinateMapping;
            if (loadImmediately && source != null)
                LoadAsset(source);
            else
            {
                instance = null;
                LoadState = SvoLoadState.Unloaded;
                DataVersion++;
                Changed?.Invoke();
            }
        }

        /// <summary>Explicitly rebinds Root; null intentionally selects world space.</summary>
        public void ConfigureRoot(Transform sceneRoot)
        {
            hasMappingCache = false;
            root = sceneRoot;
            hadRoot = !ReferenceEquals(sceneRoot, null);
            DataVersion++;
            Changed?.Invoke();
        }

        /// <summary>Captures current mapping, detecting same-frame matrix/field changes.</summary>
        public bool TryCaptureMapping(out SvoMappingSnapshot snapshot, out string error)
        {
            snapshot = default;
            if (hadRoot && root == null)
            {
                error = "Configured SVO Root was destroyed or cleared. Explicitly configure a new Root (or world space).";
                return false;
            }
            if (mapping == null)
            {
                error = "Missing coordinate mapping.";
                return false;
            }
            var key = new SvoMappingKey(root, mapping);
            if (!hasMappingCache || !mappingKey.Same(key))
            {
                mappingKey = key;
                hasMappingCache = true;
                mappingCacheValid = mapping.TryCapture(root, out mappingSnapshot, out mappingError);
            }
            snapshot = mappingSnapshot;
            error = mappingError;
            return mappingCacheValid;
        }

        /// <summary>Gets ready data after recapturing/validating mapping; failure returns false.</summary>
        public bool TryGetInstance(out SvoCollisionInstance result)
        {
            result = null;
            if (instance == null || !isActiveAndEnabled || LoadState == SvoLoadState.Loading)
                return false;
            if (!TryCaptureMapping(out var m, out var error))
            {
                instance.Invalidate(error);
                LastError = error;
                mappingFailed = true;
                return false;
            }
            if (mappingFailed)
            {
                LastError = null;
                mappingFailed = false;
            }
            instance.SetCapturedMapping(m);
            result = instance;
            return true;
        }

        /// <summary>Loads a self-contained asset synchronously; failure retains prior data and returns false.</summary>
        public bool LoadAsset(SvoCollisionAsset source)
        {
            CancelRequest();
            if (source == null)
            {
                LastError = "No SVO asset assigned.";
                LoadState = SvoLoadState.Failed;
                return false;
            }
            try
            {
                var data = source.GetData();
                Commit(data);
                asset = source;
                return true;
            }

            catch (Exception e) { LastError = e.Message; LoadState = SvoLoadState.Failed; return false; }
        }

        /// <summary>Atomically installs validated shared storage without copying the payload.</summary>
        public void SetData(SvoCollisionData data)
        {
            CancelRequest();
            Commit(data);
        }

        void Commit(SvoCollisionData data)
        {
            if (!TryCaptureMapping(out var m, out var error))
                throw new ArgumentException(error);
            var next = new SvoCollisionInstance(data, m.WorldFromCanonical);
            instance = next;
            LastError = null;
            LoadState = SvoLoadState.Ready;
            DataVersion++;
            Changed?.Invoke();
        }

        /// <summary>Loads/validates on the main-thread context. Cancellation/failure never publishes partial data; older requests cannot overwrite newer ones.</summary>
        public async Task LoadAsync(string jsonLocation, string binaryLocation = null, CancellationToken cancellationToken = default)
        {
            CancelRequest();
            int ticket = generation;
            var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var token = linked.Token;
            request = linked;
            LoadState = SvoLoadState.Loading;
            LastError = null;
            Changed?.Invoke();
            try
            {
                var data = await SvoCollisionLoader.LoadAsync(jsonLocation, binaryLocation, token);
                token.ThrowIfCancellationRequested();
                if (this == null || !isActiveAndEnabled || generation != ticket)
                    throw new OperationCanceledException(token);
                Commit(data);
            }

            catch (OperationCanceledException)
            {
                if (this != null && generation == ticket)
                {
                    LoadState = instance != null ? SvoLoadState.Ready : SvoLoadState.Unloaded;
                    Changed?.Invoke();
                }
                throw;
            }

            catch (Exception e)
            {
                if (this != null && generation == ticket)
                {
                    LastError = e.Message;
                    LoadState = SvoLoadState.Failed;
                    Changed?.Invoke();
                }
                throw;
            }
            finally { if (ReferenceEquals(request, linked)) request = null; linked.Dispose(); }
        }

        void CancelRequest()
        {
            generation++;
            var old = request;
            request = null;
            if (old != null)
            {
                old.Cancel();
                old.Dispose();
            }
        }

        /// <summary>Cancels pending work and drops this source reference, not other users of shared storage.</summary>
        public void Unload()
        {
            CancelRequest();
            instance = null;
            LoadState = SvoLoadState.Unloaded;
            LastError = null;
            DataVersion++;
            Changed?.Invoke();
        }

        /// <summary>World-unit ray query; direction is normalized. Inside-solid defaults to t=0 unless exitSolid is requested.</summary>
        public bool Raycast(Ray ray, out SvoRaycastHit hit, float maxDistance = float.PositiveInfinity, bool exitSolid = false)
        {
            hit = default;
            return TryGetInstance(out var i) && i.Raycast(ray, out hit, maxDistance, exitSolid);
        }

        /// <summary>Computes iterative sphere correction in the API space; false includes corrections below solver tolerance.</summary>
        public bool ResolveSphere(Vector3 center, float radius, out Vector3 push)
        {
            push = default;
            return TryGetInstance(out var i) && i.ResolveSphere(center, radius, out push);
        }

        /// <summary>Compatibility solver predicate, not strict geometric overlap. Use OverlapsSphere for any positive penetration.</summary>
        public bool CheckSphere(Vector3 center, float radius) => ResolveSphere(center, radius, out _);

        /// <summary>Strict geometric overlap, without computing a correction; tangency is clear.</summary>
        public bool OverlapsSphere(Vector3 center, float radius) => TryGetInstance(out var i) && i.OverlapsSphere(center, radius);

        /// <summary>World-space data-Up capsule correction; height is TOTAL height, not inner segment half-height.</summary>
        public bool ResolveCapsule(Vector3 center, float totalHeight, float radius, out Vector3 push)
        {
            push = default;
            return TryGetInstance(out var i) && i.ResolveCapsule(center, totalHeight, radius, out push);
        }

        /// <summary>Compatibility solver predicate; use OverlapsCapsule for strict geometric overlap.</summary>
        public bool CheckCapsule(Vector3 center, float totalHeight, float radius) => ResolveCapsule(center, totalHeight, radius, out _);

        /// <summary>Strict overlap for a data-Up capsule with TOTAL world height.</summary>
        public bool OverlapsCapsule(Vector3 center, float totalHeight, float radius) => TryGetInstance(out var i) && i.OverlapsCapsule(center, totalHeight, radius);

        /// <summary>Occupancy-based estimated normal, not a stored triangle normal; use a finite incoming direction.</summary>
        public Vector3 EstimateSurfaceNormal(Vector3 point, Vector3 incomingDirection) => TryGetInstance(out var i) ? i.EstimateSurfaceNormal(point, incomingDirection) : default;

        /// <summary>World AABB of the mapped grid, not a tight occupied-voxel hull.</summary>
        public Bounds WorldBounds => TryGetInstance(out var i) ? i.WorldBounds : default;

        void OnDrawGizmosSelected()
        {
            if (!showCollision || !TryGetInstance(out var i))
                return;
            Gizmos.color = new Color(.2f, .8f, 1, .7f);
            var b = i.WorldBounds;
            Gizmos.DrawWireCube(b.center, b.size);
            var p = i.Mapping.ToWorldPoint(default);
            float length = 2 * i.Mapping.Scale;
            Gizmos.color = Color.red;
            Gizmos.DrawRay(p, i.Mapping.ToWorldVector(new SvoVector3(1, 0, 0)).normalized * length);
            Gizmos.color = Color.green;
            Gizmos.DrawRay(p, i.Mapping.WorldUp * length);
            Gizmos.color = Color.blue;
            Gizmos.DrawRay(p, i.Mapping.ToWorldVector(new SvoVector3(0, 0, 1)).normalized * length);
        }
    }
}
