using System;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SplatCollision
{
    public sealed partial class SvoCollider
    {
        internal SvoSourceInfo ActiveSource { get; private set; }
        internal SvoSourceInfo PendingSource { get; private set; }
        internal SvoCollisionData CurrentData => instance?.Data;

        internal string Location => sourceKind switch
        {
            SvoSourceKind.Url => voxelJsonUrl,
            SvoSourceKind.LocalPath => localPath,
            SvoSourceKind.StreamingAssets => streamingAssetsPath,
            _ => null
        };

        /// <summary>Binds an asset or null for manual injection. A changed binding unloads old data without loading the new asset.</summary>
        public void ConfigureSource(SvoCollisionAsset source)
        {
            if (sourceKind == SvoSourceKind.Asset && asset == source)
                return;
            sourceKind = SvoSourceKind.Asset;
            asset = source;
            RememberConfiguration();
            Unload();
        }

        /// <summary>Binds a standard external voxel JSON without loading it. Invalid kinds or paths throw ArgumentException before mutation.</summary>
        public void ConfigureSource(SvoSourceKind kind, string location)
        {
            SvoSourceResolver.Resolve(kind, location);
            if (sourceKind == kind && Location == location && asset == null)
                return;
            switch (kind)
            {
                case SvoSourceKind.Url: voxelJsonUrl = location; break;
                case SvoSourceKind.StreamingAssets: streamingAssetsPath = location; break;
                case SvoSourceKind.LocalPath: localPath = location; break;
            }
            sourceKind = kind;
            asset = null;
            RememberConfiguration();
            Unload();
        }

#if UNITY_EDITOR
        SvoSourceKind observedKind;
        int observedAsset;
        string observedLocation;

        // Undo also runs with a closed Inspector. Compare on the editor thread, never start IO in OnValidate.
        internal void ApplyInspectorChanges()
        {
            if (!isActiveAndEnabled || (sourceKind == observedKind && observedLocation == Location &&
                observedAsset == AssetId))
                return;
            RememberConfiguration();
            Unload();
            LoadOnEnableIfConfigured();
        }

        int AssetId => sourceKind == SvoSourceKind.Asset && asset != null ? asset.GetInstanceID() : 0;
#endif

        void RememberConfiguration()
        {
#if UNITY_EDITOR
            observedKind = sourceKind;
            observedLocation = Location;
            observedAsset = AssetId;
#endif
        }

        void LoadOnEnableIfConfigured()
        {
            if (!loadOnEnable)
                return;
            if (sourceKind == SvoSourceKind.Asset)
            {
                if (asset != null)
                    LoadConfiguredAsset();
            }
            else if (Application.IsPlaying(gameObject) && !string.IsNullOrWhiteSpace(Location))
                ObserveLoad();
        }

        // UI and Unity lifecycle callbacks cannot await a Task. Only these entry points consume failures.
        internal async void ObserveLoad()
        {
            try { await LoadAsync(); }
            catch (OperationCanceledException) { }
            catch (Exception)
            {
                if (this != null && LastLoadError != null)
                    Debug.LogError(LastLoadError, this);
            }
        }

        /// <summary>Synchronously installs a non-null asset on the Unity thread without rebinding. Returns false on failure and retains old data.</summary>
        public bool Load(SvoCollisionAsset asset) => LoadNow(asset, null, new SvoSourceInfo("Asset", false)) == null;

        /// <summary>Shares non-null validated storage on the Unity thread without copying. Returns false on invalid data or mapping.</summary>
        public bool Load(SvoCollisionData data) => LoadNow(null, data, new SvoSourceInfo("Memory", false)) == null;

        Exception LoadConfiguredAsset() => LoadNow(asset, null, new SvoSourceInfo("Asset", true));

        Exception LoadNow(SvoCollisionAsset source, SvoCollisionData data, SvoSourceInfo info)
        {
            Supersede();
            var timer = Stopwatch.StartNew();
            try
            {
                if (source != null)
                {
                    data = source.GetData();
                    info = new SvoSourceInfo("Asset / " + source.name, info.Configured);
                }
                if (data == null)
                    throw new ArgumentException("Supply a valid collision asset or validated collision data.");
                Commit(data, info, timer);
                return null;
            }
            catch (Exception error)
            {
                Fail(error.Message, timer);
                return error;
            }
        }

        /// <summary>Loads the configured source on the Unity thread. Assets may finish synchronously. Await to observe configuration, IO, validation or cancellation errors.</summary>
        public Task LoadAsync(CancellationToken cancellationToken = default)
        {
            if (cancellationToken.IsCancellationRequested)
                return Task.FromCanceled(cancellationToken);
            if (sourceKind != SvoSourceKind.Asset)
                return LoadExternalAsync(sourceKind, Location, null, cancellationToken);
            var error = LoadConfiguredAsset();
            return error == null ? Task.CompletedTask : Task.FromException(error);
        }

        /// <summary>Loads a file or URI on an enabled component without rebinding. Omit the BIN only for .voxel.json pairs.
        /// Await on the Unity thread to observe argument, IO, validation or cancellation errors.</summary>
        public Task LoadAsync(string voxelJsonLocation, string voxelBinaryLocation = null, CancellationToken cancellationToken = default)
            => LoadExternalAsync(null, voxelJsonLocation, voxelBinaryLocation, cancellationToken);

        async Task LoadExternalAsync(SvoSourceKind? kind, string json, string binary, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            Supersede();
            int ticket = generation;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            var token = linked.Token;
            request = linked;
            var timer = Stopwatch.StartNew();
            try
            {
                if (!isActiveAndEnabled)
                    throw new OperationCanceledException(token);
                if (string.IsNullOrWhiteSpace(json))
                    throw new ArgumentException("A voxel JSON location is required.");
                if (kind.HasValue)
                    json = SvoSourceResolver.Resolve(kind.Value, json);
                binary ??= SvoCollisionLoader.InferBinaryLocation(json);
                string label = kind switch
                {
                    SvoSourceKind.StreamingAssets => "Streaming Assets",
                    SvoSourceKind.Url => "URL",
                    _ => json.Contains("://") ? "URL" : "Local Path"
                };
                PendingSource = new SvoSourceInfo(label, kind.HasValue, json, binary);
                LoadState = SvoLoadState.Loading;
                LastLoadError = null;
                NotifyChanged();
                token.ThrowIfCancellationRequested();
                var data = await SvoCollisionLoader.LoadAsync(json, binary, token);
                token.ThrowIfCancellationRequested();
                if (this == null || !isActiveAndEnabled || ticket != generation)
                    throw new OperationCanceledException(token);
                Commit(data, PendingSource, timer);
            }
            catch (OperationCanceledException)
            {
                if (this != null && ticket == generation)
                    RestoreAfterCancel();
                throw;
            }
            catch (Exception error)
            {
                // Some platforms report an IO error after abort. A superseded task still represents cancellation.
                if (this == null || ticket != generation || token.IsCancellationRequested)
                {
                    if (this != null && ticket == generation)
                        RestoreAfterCancel();
                    throw new OperationCanceledException("SVO load cancelled.", error, token);
                }
                bool remote = json?.Contains("://") == true || binary?.Contains("://") == true;
                // URI transport exceptions may embed authorization parameters. Keep validation errors actionable.
                string message = remote && !(error is System.IO.InvalidDataException || error is System.IO.EndOfStreamException)
                    ? $"Voxel request failed ({error.GetType().Name}). Check the URL and paired BIN."
                    : error.Message;
                Fail(message, timer);
                throw;
            }
        }

        void Commit(SvoCollisionData data, SvoSourceInfo info, Stopwatch timer)
        {
            if (!TryCaptureMapping(out var mapping, out var error))
                throw new ArgumentException(error);
            var next = new SvoCollisionInstance(data, mapping.WorldFromCanonical);
            provider?.Invalidate();
            instance = next;
            ActiveSource = info;
            DataVersion++;
            Finish(SvoLoadState.Ready, null, timer.Elapsed);
        }

        void Fail(string error, Stopwatch timer) => Finish(SvoLoadState.Failed, error, timer.Elapsed);

        void Finish(SvoLoadState state, string error, TimeSpan? duration)
        {
            request = null;
            PendingSource = default;
            LastLoadDuration = duration;
            LastLoadError = error;
            LoadState = state;
            NotifyChanged();
        }

        void NotifyChanged()
        {
            // A subscriber can start another load. Publish only after all writes and never roll back on listener errors.
            try { Changed?.Invoke(); }
            catch (Exception error) { Debug.LogException(error, this); }
        }

        void Supersede()
        {
            // Only the initiating async method disposes the linked source, after its last callback.
            generation++;
            var old = request;
            request = null;
            PendingSource = default;
            old?.Cancel();
        }

        /// <summary>Cancels the pending request and immediately restores any committed data. No effect when idle.</summary>
        public void CancelLoad()
        {
            if (request == null)
                return;
            Supersede();
            RestoreAfterCancel();
        }

        void RestoreAfterCancel() => Finish(HasData ? SvoLoadState.Ready : SvoLoadState.Unloaded, null, LastLoadDuration);

        void ResetBinding()
        {
            Supersede();
            provider?.Invalidate();
            instance = null;
            ActiveSource = default;
            LastLoadError = null;
            LastLoadDuration = null;
            LoadState = SvoLoadState.Unloaded;
            DataVersion++;
        }

        /// <summary>Invalidates pending work and releases this source's data. Keeps its binding and other consumers' shared storage.</summary>
        public void Unload()
        {
            ResetBinding();
            NotifyChanged();
        }
    }
}
