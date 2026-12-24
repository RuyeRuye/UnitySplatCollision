using System;
using System.Buffers;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine.Networking;

namespace SplatCollision
{
    /// <summary>Creates packed collision data from memory, files, or URI pairs. Unity async entry points require the main thread.</summary>
    public static class SvoCollisionLoader
    {
        // Checking elapsed time at batch boundaries avoids timing every node. This is a soft frame budget.
        const int ValidationBatchNodes = 4096;
        const int ValidationBudgetMs = 4;
        // Addresses are 24-bit. Web response buffering is outside this payload limit.
        const int MaxDownloadBytes = 256 * 1024 * 1024;
        const int MaxMetadataBytes = 1024 * 1024;

        /// <summary>Copies caller bytes once; no source-file access is required.</summary>
        public static SvoCollisionData Load(string metadataJson, byte[] binary) => SvoCollisionData.FromBytes(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Copies a synchronous read-only span into independently owned storage.</summary>
        public static SvoCollisionData Load(string metadataJson, ReadOnlySpan<byte> binary) => SvoCollisionData.CopyFrom(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Copies the exact memory slice, including its offset.</summary>
        public static SvoCollisionData Load(string metadataJson, ReadOnlyMemory<byte> binary) => SvoCollisionData.CopyFrom(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Copies native input synchronously without an intermediate managed array; caller may dispose it afterward.</summary>
        public static SvoCollisionData Load(string metadataJson, NativeArray<byte> binary) => Load(metadataJson, binary.Length == 0 ? ReadOnlySpan<byte>.Empty : binary.AsReadOnlySpan());

        /// <summary>Copies a native read-only view; never retains or disposes the caller's native allocation.</summary>
        public static SvoCollisionData Load(string metadataJson, NativeArray<byte>.ReadOnly binary) => Load(metadataJson, binary.Length == 0 ? ReadOnlySpan<byte>.Empty : binary.AsReadOnlySpan());

        /// <summary>Borrows array-backed bytes; every mutable alias must stay unchanged until all data consumers are finished.</summary>
        public static SvoCollisionData Borrow(string metadataJson, ReadOnlyMemory<byte> binary) => SvoCollisionData.Borrow(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Takes exclusive mutation ownership of an existing array, without copying it.</summary>
        public static SvoCollisionData TakeOwnership(string metadataJson, byte[] binary) => SvoCollisionData.TakeOwnership(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Reads exact bytes and EOF; the supplied stream remains caller-owned.</summary>
        public static SvoCollisionData Load(string metadataJson, Stream binary) => SvoCollisionData.Read(SvoJson.ParseMetadata(metadataJson), binary);

        /// <summary>Synchronous native-file convenience. Use URI loading for Web/Android StreamingAssets.</summary>
        public static SvoCollisionData LoadFile(string jsonPath, string binPath = null)
        {
            using (var f = File.OpenRead(binPath ?? InferBinaryLocation(jsonPath)))
                return Load(File.ReadAllText(jsonPath), f);
        }

        /// <summary>Loads into one final BIN buffer, then validates incrementally. Cancellation never publishes partial data.</summary>
        /// <remarks>Native URI loading uses reusable chunks. Web uses an engine response buffer plus one managed final array to avoid threaded callback deadlocks; progress limits cannot bound browser/engine buffering.</remarks>
        public static async Task<SvoCollisionData> LoadAsync(string jsonLocation, string binaryLocation = null, CancellationToken cancellationToken = default)
        {
            var jsonBytes = await ReadMetadataAsync(jsonLocation, cancellationToken);
            var metadata = SvoJson.ParseMetadata(Encoding.UTF8.GetString(jsonBytes).TrimStart('﻿'));
            if (metadata.ByteCount > MaxDownloadBytes)
                throw new InvalidDataException("SVO data exceeds the 256 MiB packed-payload safety limit.");
            var bytes = await ReadBinaryAsync(binaryLocation ?? InferBinaryLocation(jsonLocation), metadata.ByteCount, cancellationToken);
            using (var validation = new SvoValidation(metadata, bytes))
            {
                var timer = Stopwatch.StartNew();
                while (!validation.Advance(ValidationBatchNodes))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (timer.ElapsedMilliseconds >= ValidationBudgetMs)
                    {
                        // A real player-loop yield, including single-threaded Web builds without a task scheduler thread.
                        await NextUpdateAsync();
                        timer.Restart();
                    }
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return SvoCollisionData.FromValidatedOwnedBytes(metadata, bytes);
        }

        /// <summary>Pairs .voxel.json with .voxel.bin while preserving the URI query and fragment.</summary>
        public static string InferBinaryLocation(string json)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new ArgumentException("Missing metadata location.");
            // A literal '#' is legal in native file names. Only URI addresses carry fragments.
            if (Path.IsPathRooted(json) && !json.Contains("://") && json.EndsWith(".voxel.json", StringComparison.OrdinalIgnoreCase))
                return json.Substring(0, json.Length - 5) + ".bin";
            int cut = json.IndexOfAny(new[] { '?', '#' });
            if (cut < 0)
                cut = json.Length;
            var path = json.Substring(0, cut);
            if (!path.EndsWith(".voxel.json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Provide an explicit binary location for this metadata name.");
            return path.Substring(0, path.Length - 5) + ".bin" + json.Substring(cut);
        }

#if UNITY_EDITOR
        internal static Func<Task> EditorUpdate;
#endif

        static async UnityEngine.Awaitable NextUpdateAsync()
        {
#if UNITY_EDITOR
            // Edit mode has no continuously running player loop. The editor supplies a one-shot update.
            if (!UnityEngine.Application.isPlaying && EditorUpdate != null)
            {
                await EditorUpdate();
                return;
            }
#endif
            await UnityEngine.Awaitable.NextFrameAsync();
        }

        static bool TryFile(string location, out string path)
        {
            if (string.IsNullOrWhiteSpace(location))
                throw new ArgumentException("Missing SVO source location.");
            path = null;
#if !UNITY_WEBGL || UNITY_EDITOR
            if (!location.Contains("://") && !location.StartsWith("jar:", StringComparison.OrdinalIgnoreCase))
            {
                path = location;
                return true;
            }
            if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.IsFile)
            {
                path = uri.LocalPath;
                return true;
            }
#endif
            return false;
        }

        static async Task<byte[]> ReadMetadataAsync(string location, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (TryFile(location, out var path))
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, true))
                {
                    if (stream.Length > MaxMetadataBytes)
                        throw new InvalidDataException("SVO metadata exceeds 1 MiB.");
                    var bytes = new byte[(int)stream.Length];
                    int used = 0;
                    while (used < bytes.Length)
                    {
                        int n = await stream.ReadAsync(bytes, used, bytes.Length - used, token);
                        if (n == 0)
                            throw new EndOfStreamException("Truncated SVO metadata.");
                        used += n;
                    }
                    token.ThrowIfCancellationRequested();
                    if (stream.ReadByte() != -1)
                        throw new InvalidDataException("SVO metadata changed while reading.");
                    return bytes;
                }
            }
#if UNITY_WEBGL && !UNITY_EDITOR
            return await ReadBufferedWebAsync(location, MaxMetadataBytes, "SVO metadata exceeds 1 MiB.", token);
#else
            var chunk = RentCallbackBuffer();
            try
            {
                using (var request = new UnityWebRequest(location, UnityWebRequest.kHttpVerbGET))
                {
                    var handler = new MetadataReceiver(chunk);
                    request.downloadHandler = handler;
                    try
                    {
                        await SendAsync(request, token);
                    }
                    catch (IOException) { if (handler.Overflow) throw new InvalidDataException("SVO metadata exceeds 1 MiB."); throw; }
                    if (handler.Overflow)
                        throw new InvalidDataException("SVO metadata exceeds 1 MiB.");
                    return handler.Bytes();
                }
            }
            finally { if (chunk != null) ArrayPool<byte>.Shared.Return(chunk); }
#endif
        }

#if !UNITY_WEBGL || UNITY_EDITOR
        static byte[] RentCallbackBuffer() => ArrayPool<byte>.Shared.Rent(65536);

        sealed class MetadataReceiver : DownloadHandlerScript
        {
            readonly MemoryStream buffer = new MemoryStream();

            internal bool Overflow { get; private set; }

            internal MetadataReceiver(byte[] chunk)
                : base(chunk)
            { }

            internal byte[] Bytes() => buffer.ToArray(); // Small, bounded metadata only; never a whole BIN copy.

            protected override bool ReceiveData(byte[] data, int count)
            {
                if (count < 0 || count > MaxMetadataBytes - buffer.Length)
                {
                    Overflow = true;
                    return false;
                }
                if (count != 0)
                    buffer.Write(data, 0, count);
                return true;
            }
        }

#endif

        static async Task<byte[]> ReadBinaryAsync(string location, int length, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
#if UNITY_WEBGL && !UNITY_EDITOR
            var payload = await ReadBufferedWebAsync(location, length, "Trailing SVO binary data.", token);
            if (payload.Length != length) throw new EndOfStreamException("Truncated SVO binary.");
            return payload;
#else
            var bytes = new byte[length];
            if (TryFile(location, out var path))
            {
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, true))
                {
                    int used = 0;
                    while (used < length)
                    {
                        int n = await stream.ReadAsync(bytes, used, length - used, token);
                        if (n == 0)
                            throw new EndOfStreamException("Truncated SVO binary.");
                        used += n;
                    }
                    token.ThrowIfCancellationRequested();
                    if (stream.ReadByte() != -1)
                        throw new InvalidDataException("Trailing SVO binary data.");
                }
                return bytes;
            }
            var chunk = RentCallbackBuffer();
            try
            {
                using (var request = new UnityWebRequest(location, UnityWebRequest.kHttpVerbGET))
                {
                    var handler = new BinaryReceiver(bytes, chunk);
                    request.downloadHandler = handler;
                    try
                    {
                        await SendAsync(request, token);
                    }
                    catch (IOException) { if (handler.Overflow) throw new InvalidDataException("Trailing SVO binary data."); throw; }
                    if (handler.Overflow)
                        throw new InvalidDataException("Trailing SVO binary data.");
                    if (handler.Used != length)
                        throw new EndOfStreamException("Truncated SVO binary.");
                } // Destroy the handler before returning a callback buffer to the pool.
            }
            finally { if (chunk != null) ArrayPool<byte>.Shared.Return(chunk); }
            return bytes;
#endif
        }

        static async Task SendAsync(UnityWebRequest request, CancellationToken token, ulong limit = ulong.MaxValue, string limitError = null)
        {
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                if (token.IsCancellationRequested)
                {
                    request.Abort();
                    token.ThrowIfCancellationRequested();
                }
                CheckDownloadLimit(request, limit, limitError);
                // A real player-loop yield, including single-threaded Web builds without a task scheduler thread.
                await NextUpdateAsync();
            }
            token.ThrowIfCancellationRequested();
            CheckDownloadLimit(request, limit, limitError);
            if (request.result != UnityWebRequest.Result.Success)
                throw new IOException($"SVO download failed ({request.responseCode}): {request.error}");
        }

        static void CheckDownloadLimit(UnityWebRequest request, ulong limit, string error)
        {
            if (request.downloadedBytes <= limit && (!ulong.TryParse(request.GetResponseHeader("Content-Length"), out var declared) || declared <= limit)) return;
            request.Abort();
            throw new InvalidDataException(error ?? "SVO download limit exceeded.");
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        static async Task<byte[]> ReadBufferedWebAsync(string location, int limit, string error, CancellationToken token)
        {
            // Both cached and uncached DownloadHandlerScript block in native OnReceiveData in threaded Web 6000.3.
            // Buffer avoids managed progress callbacks. data is copied ONCE into the final owned managed array.
            // The engine's native response and browser network buffers may coexist until disposal/collection.
            using (var request = UnityWebRequest.Get(location))
            {
                await SendAsync(request, token, (ulong)limit, error);
                var bytes = request.downloadHandler.data;
                if (bytes.Length > limit) throw new InvalidDataException(error);
                return bytes;
            }
        }
#else
        sealed class BinaryReceiver : DownloadHandlerScript
        {
            readonly byte[] target;

            internal int Used { get; private set; }

            internal bool Overflow { get; private set; }

            internal BinaryReceiver(byte[] target, byte[] chunk)
                : base(chunk)
            { this.target = target; }

            protected override bool ReceiveData(byte[] data, int count)
            {
                if (count < 0 || count > target.Length - Used)
                {
                    Overflow = true;
                    return false;
                }
                if (count != 0)
                    Buffer.BlockCopy(data, 0, target, Used, count);
                Used += count;
                return true;
            }
        }
#endif
    }
}
