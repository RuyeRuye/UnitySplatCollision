using System;
using System.IO;
using UnityEngine;

namespace SplatCollision
{
    // Only the request holds the real addresses. Diagnostics must not retain signed URLs or temporary assets.
    internal readonly struct SvoSourceInfo
    {
        internal readonly string Label, Json, Binary;
        internal readonly bool Configured;

        internal SvoSourceInfo(string label, bool configured, string json = null, string binary = null)
        {
            Label = label;
            Configured = configured;
            Json = SvoSourceResolver.Display(json);
            Binary = SvoSourceResolver.Display(binary);
        }
    }

    internal static class SvoSourceResolver
    {
        internal static string Resolve(SvoSourceKind kind, string location)
        {
            if (string.IsNullOrWhiteSpace(location))
                throw new ArgumentException("Select a voxel JSON file.");
            switch (kind)
            {
                case SvoSourceKind.Url:
                    if (!Uri.TryCreate(location, UriKind.Absolute, out var uri) ||
                        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                        throw new ArgumentException("Expected an absolute HTTP or HTTPS URL.");
                    RequireVoxelJson(uri.AbsolutePath);
                    return location;
                case SvoSourceKind.LocalPath:
#if UNITY_WEBGL && !UNITY_EDITOR
                    throw new ArgumentException("Local file paths are unavailable in Web players.");
#else
                    if (!Path.IsPathFullyQualified(location))
                        throw new ArgumentException("Expected an absolute local path.");
                    RequireVoxelJson(location);
                    return Path.GetFullPath(location);
#endif
                case SvoSourceKind.StreamingAssets:
                    return StreamingPath(Application.streamingAssetsPath, location);
                default:
                    throw new ArgumentException("Use the asset overload for an asset binding.", nameof(kind));
            }
        }

        static void RequireVoxelJson(string path)
        {
            if (!path.EndsWith(".voxel.json", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a .voxel.json file.");
        }

        internal static string StreamingPath(string root, string path)
        {
            RequireVoxelJson(path);
            var parts = path.Replace('\\', '/').Split('/');
            // Treat input as literal file names. Reject traversal before escaping each URI segment once.
            bool uri = root.Contains("://") || root.StartsWith("jar:", StringComparison.OrdinalIgnoreCase);
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (part.Length == 0 || part == "." || part == ".." || part.Contains(":") || part.Contains('\0'))
                    throw new ArgumentException("Use a relative path inside StreamingAssets.");
                if (uri)
                    parts[i] = Uri.EscapeDataString(part);
            }
            return uri ? root.TrimEnd('/') + "/" + string.Join("/", parts) : Path.Combine(root, Path.Combine(parts));
        }

        internal static string Display(string location)
        {
            if (string.IsNullOrEmpty(location) || !location.Contains("://"))
                return location;
            if (!Uri.TryCreate(location, UriKind.Absolute, out var uri))
                return "(invalid URL)";
            return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        }
    }
}
