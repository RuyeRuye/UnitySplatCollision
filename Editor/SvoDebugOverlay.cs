using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace SplatCollision.Editor
{
    [InitializeOnLoad]
    public static class SvoDebugOverlay
    {
        sealed class BufferCache : IDisposable
        {
            internal GraphicsBuffer Words;

            internal BufferCache(SvoCollisionData data)
            {
                int count = data.ByteCount / 4;
                Words = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Math.Max(1, count), 4);
                try
                {
                    var bytes = data.PackedBytes.Span;
                    if (count == 0)
                    {
                        Upload[0] = 0;
                        Words.SetData(Upload, 0, 0, 1);
                    }
                    for (int start = 0; start < count; start += Upload.Length)
                    {
                        int n = Math.Min(Upload.Length, count - start);
                        for (int i = 0; i < n; i++)
                            Upload[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.Slice((start + i) * 4, 4));
                        Words.SetData(Upload, 0, start, n);
                    }
                    UploadedBytes += data.ByteCount;
                }
                catch { Words.Dispose(); Words = null; throw; }
            }

            public void Dispose()
            {
                Words?.Dispose();
                Words = null;
            }
        }

        sealed class ImageCache : IDisposable
        {
            internal SvoCollider Source;
            internal SvoCollisionData Data;
            internal RenderTexture Image;
            internal Matrix4x4 RawFromWorld, InverseVP;
            internal Vector3 CameraPosition;
            internal float Far, Fov, OrthoSize;
            internal bool Orthographic, Valid;
            internal readonly int[] Size = new int[2], Grid = new int[3];

            internal void Resize(int width, int height)
            {
                if (Image != null && Image.width == width && Image.height == height && Image.IsCreated())
                    return;
                Dispose();
                Image = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { enableRandomWrite = true, hideFlags = HideFlags.HideAndDontSave, name = "SVO Collision Overlay" };
                Image.Create();
                Size[0] = width;
                Size[1] = height;
                Valid = false;
            }

            public void Dispose()
            {
                if (Image != null)
                {
                    Image.Release();
                    UnityEngine.Object.DestroyImmediate(Image);
                }
                Image = null;
                Valid = false;
            }
        }

        static readonly Dictionary<SvoCollisionData, BufferCache> buffers = new Dictionary<SvoCollisionData, BufferCache>();
        static readonly Dictionary<(int, int), ImageCache> images = new Dictionary<(int, int), ImageCache>();
        static readonly List<(int, int)> removedImages = new List<(int, int)>();
        static readonly List<SvoCollisionData> removedBuffers = new List<SvoCollisionData>();
        static readonly uint[] Upload = new uint[16384];
        static SvoCollider[] sources = Array.Empty<SvoCollider>();
        static bool refresh = true;
        static ComputeShader shader;
        static int kernel;

        /// <summary>Current shared GPU word buffers, not an estimate of total GPU memory.</summary>
        public static int BufferCount => buffers.Count;

        /// <summary>Current source/view-specific render targets.</summary>
        public static int ImageCount => images.Count;

        /// <summary>Cumulative packed bytes submitted since the last resource reset.</summary>
        public static long UploadedBytes { get; private set; }

        /// <summary>Compute submissions since reset, not GPU execution time.</summary>
        public static long DispatchCount { get; private set; }

        static SvoDebugOverlay()
        {
            SceneView.duringSceneGui += Draw;
            EditorApplication.update += Prune;
            EditorApplication.hierarchyChanged += MarkDirty;
            EditorApplication.projectChanged += MarkDirty;
            SvoCollider.ActiveSourcesChanged += MarkDirty;
            Undo.undoRedoPerformed += MarkDirty;
            EditorSceneManager.sceneOpened += (_, __) => MarkDirty();
            EditorSceneManager.sceneClosed += _ => MarkDirty();
            AssemblyReloadEvents.beforeAssemblyReload += ReleaseAll;
            EditorApplication.quitting += ReleaseAll;
            EditorApplication.playModeStateChanged += _ => { ReleaseAll(); MarkDirty(); };
            Selection.selectionChanged += () => { Prune(); SceneView.RepaintAll(); };
        }

        static void MarkDirty()
        {
            refresh = true;
        }

        /// <summary>Releases only preview resources; shared Core data remains owned by its callers/assets.</summary>
        public static void ReleaseAll()
        {
            foreach (var image in images.Values)
                image.Dispose();
            images.Clear();

            foreach (var buffer in buffers.Values)
                buffer.Dispose();
            buffers.Clear();
            UploadedBytes = DispatchCount = 0;
            shader = null;
        }

        static bool Visible(SvoCollider source) => source != null && source.isActiveAndEnabled && source.ShowCollision &&
            (source.ShowWhenUnselected || Selection.Contains(source.gameObject) || (source.Root != null && Selection.Contains(source.Root.gameObject)));

        static bool HasView(int id)
        {
            foreach (SceneView view in SceneView.sceneViews)
                if (view != null && view.GetInstanceID() == id)
                    return true;
            return false;
        }

        static void Prune()
        {
            removedImages.Clear();

            foreach (var pair in images)
            {
                var image = pair.Value;
                if (!HasView(pair.Key.Item2) || !Visible(image.Source) || !image.Source.TryGetInstance(out var i) || !ReferenceEquals(i.Data, image.Data))
                    removedImages.Add(pair.Key);
            }

            foreach (var key in removedImages)
            {
                images[key].Dispose();
                images.Remove(key);
            }
            removedBuffers.Clear();

            foreach (var pair in buffers)
            {
                bool used = false;
                foreach (var image in images.Values)
                    if (ReferenceEquals(image.Data, pair.Key))
                    {
                        used = true;
                        break;
                    }
                if (!used)
                    removedBuffers.Add(pair.Key);
            }

            foreach (var data in removedBuffers)
            {
                buffers[data].Dispose();
                buffers.Remove(data);
            }
        }

        static void Draw(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || view.camera == null)
                return;
            if (refresh)
            {
                sources = UnityEngine.Object.FindObjectsByType<SvoCollider>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                refresh = false;
            }

            foreach (var source in sources)
            {
                if (!Visible(source) || !source.TryGetInstance(out var instance))
                    continue;
                if (!SystemInfo.supportsComputeShaders)
                {
                    Fallback(view, instance);
                    continue;
                }
                if (shader == null)
                {
                    shader = Resources.Load<ComputeShader>("SplatCollision/SvoOverlay");
                    if (shader != null)
                        kernel = shader.FindKernel("RenderOverlay");
                }
                if (shader == null)
                {
                    Fallback(view, instance);
                    continue;
                }
                if (!buffers.TryGetValue(instance.Data, out var buffer))
                    buffers.Add(instance.Data, buffer = new BufferCache(instance.Data));
                var key = (source.GetInstanceID(), view.GetInstanceID());
                if (!images.TryGetValue(key, out var image))
                    images.Add(key, image = new ImageCache { Source = source });
                if (!ReferenceEquals(image.Data, instance.Data))
                {
                    image.Data = instance.Data;
                    image.Valid = false;
                }
                Render(view, instance, buffer, image);
            }
        }

        static class Id
        {
            internal static readonly int Words = Shader.PropertyToID("_Words"), Output = Shader.PropertyToID("_Output"), InverseRawVP = Shader.PropertyToID("_InverseRawVP"), RawCamera = Shader.PropertyToID("_RawCamera"),
                GridMin = Shader.PropertyToID("_GridMin"), GridSize = Shader.PropertyToID("_GridSize"), ImageSize = Shader.PropertyToID("_ImageSize"), NodeCount = Shader.PropertyToID("_NodeCount"), TreeDepth = Shader.PropertyToID("_TreeDepth"),
                Orthographic = Shader.PropertyToID("_Orthographic"), VoxelSize = Shader.PropertyToID("_VoxelSize"), MaxDistance = Shader.PropertyToID("_MaxDistance"), PixelSize = Shader.PropertyToID("_PixelSize"),
                OrthoPixelSize = Shader.PropertyToID("_OrthoPixelSize"), NearClipZ = Shader.PropertyToID("_NearClipZ"), FarClipZ = Shader.PropertyToID("_FarClipZ");
        }

        static void Render(SceneView view, SvoCollisionInstance instance, BufferCache buffer, ImageCache image)
        {
            var camera = view.camera;
            var m = instance.Data.Metadata;
            float downscale = Mathf.Min(1, 1920f / Mathf.Max(1, camera.pixelWidth), 1080f / Mathf.Max(1, camera.pixelHeight));
            int width = Mathf.Max(1, Mathf.RoundToInt(camera.pixelWidth * downscale)), height = Mathf.Max(1, Mathf.RoundToInt(camera.pixelHeight * downscale));
            image.Resize(width, height);
            var rawFromWorld = instance.RawFromWorld;
            var inverseVP = (GL.GetGPUProjectionMatrix(camera.projectionMatrix, false) * camera.worldToCameraMatrix).inverse;
            var position = camera.transform.position;
            if (!image.Valid || !image.RawFromWorld.Equals(rawFromWorld) || !image.InverseVP.Equals(inverseVP) || !image.CameraPosition.Equals(position) ||
                image.Far != camera.farClipPlane || image.Fov != camera.fieldOfView || image.OrthoSize != camera.orthographicSize || image.Orthographic != camera.orthographic)
            {
                image.RawFromWorld = rawFromWorld;
                image.InverseVP = inverseVP;
                image.CameraPosition = position;
                image.Far = camera.farClipPlane;
                image.Fov = camera.fieldOfView;
                image.OrthoSize = camera.orthographicSize;
                image.Orthographic = camera.orthographic;
                image.Grid[0] = m.SizeX;
                image.Grid[1] = m.SizeY;
                image.Grid[2] = m.SizeZ;
                shader.SetBuffer(kernel, Id.Words, buffer.Words);
                shader.SetTexture(kernel, Id.Output, image.Image);
                shader.SetMatrix(Id.InverseRawVP, rawFromWorld * inverseVP);
                shader.SetVector(Id.RawCamera, rawFromWorld.MultiplyPoint3x4(position));
                shader.SetVector(Id.GridMin, SvoMappingSnapshot.F(m.GridMin));
                shader.SetInts(Id.GridSize, image.Grid);
                shader.SetInts(Id.ImageSize, image.Size);
                shader.SetInt(Id.NodeCount, m.NodeCount);
                shader.SetInt(Id.TreeDepth, m.TreeDepth);
                shader.SetInt(Id.Orthographic, camera.orthographic ? 1 : 0);
                shader.SetFloat(Id.VoxelSize, (float)m.VoxelResolution);
                shader.SetFloat(Id.MaxDistance, camera.farClipPlane / instance.Mapping.Scale);
                shader.SetFloat(Id.PixelSize, 2 * Mathf.Tan(camera.fieldOfView * Mathf.Deg2Rad * .5f) / height);
                shader.SetFloat(Id.OrthoPixelSize, 2 * camera.orthographicSize / (height * instance.Mapping.Scale));
                bool gl = SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore || SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLES3;
                shader.SetFloat(Id.NearClipZ, SystemInfo.usesReversedZBuffer ? 1 : gl ? -1 : 0);
                shader.SetFloat(Id.FarClipZ, SystemInfo.usesReversedZBuffer ? 0 : 1);
                shader.Dispatch(kernel, (width + 7) / 8, (height + 7) / 8, 1);
                image.Valid = true;
                DispatchCount++;
            }
            Handles.BeginGUI();
            GUI.DrawTexture(new Rect(0, 0, camera.pixelWidth / EditorGUIUtility.pixelsPerPoint, camera.pixelHeight / EditorGUIUtility.pixelsPerPoint), image.Image, ScaleMode.StretchToFill, true);
            Handles.EndGUI();
        }

        static void Fallback(SceneView view, SvoCollisionInstance instance)
        {
            var m = instance.Data.Metadata;
            var matrix = instance.Mapping.WorldFromRaw(m);
            var p = matrix.inverse.MultiplyPoint3x4(view.pivot);
            int cx = (int)Math.Floor((p.x - m.GridMin.X) / m.VoxelResolution), cy = (int)Math.Floor((p.y - m.GridMin.Y) / m.VoxelResolution), cz = (int)Math.Floor((p.z - m.GridMin.Z) / m.VoxelResolution);
            var old = Handles.matrix;
            var oldColor = Handles.color;
            Handles.matrix = matrix;
            Handles.color = Color.cyan;
            int drawnCount = 0;
            for (int z = cz - 8; z <= cz + 8 && drawnCount < 256; z++)
                for (int y = cy - 8; y <= cy + 8 && drawnCount < 256; y++)
                    for (int x = cx - 8; x <= cx + 8 && drawnCount < 256; x++)
                    {
                        if (!instance.Data.IsRawVoxelSolid(x, y, z))
                            continue;
                        var center = SvoMappingSnapshot.F(m.GridMin + new SvoVector3(x + .5, y + .5, z + .5) * m.VoxelResolution);
                        Handles.DrawWireCube(center, Vector3.one * (float)m.VoxelResolution);
                        drawnCount++;
                    }
            Handles.matrix = old;
            Handles.color = oldColor;
            Handles.BeginGUI();
            GUI.Label(new Rect(12, 12, 500, 24), "SVO: GPU overlay unavailable; bounded local occupancy preview.");
            Handles.EndGUI();
        }
    }
}
