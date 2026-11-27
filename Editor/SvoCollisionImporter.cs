using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using UnityEngine;

namespace SplatCollision.Editor
{
    [ScriptedImporter(1, "svocollision")]
    public sealed class SvoCollisionImporter : ScriptedImporter
    {
        [Serializable]
        internal sealed class Source
        {
            public string metadataGuid, binaryGuid;
            public string metadataHint, binaryHint;
        }

        public override void OnImportAsset(AssetImportContext context)
        {
            try
            {
                var source = ReadSource(context.assetPath);
                // Register GUID dependencies even when a source is missing, so restoration can invalidate the import.
                var jsonGuid = ParseGuid(source.metadataGuid);
                var binGuid = ParseGuid(source.binaryGuid);
                context.DependsOnSourceAsset(jsonGuid);
                context.DependsOnSourceAsset(binGuid);
                string json = Resolve(jsonGuid, "metadata"), bin = Resolve(binGuid, "binary");
                var asset = ScriptableObject.CreateInstance<SvoCollisionAsset>();
                try
                {
                    asset.InitializeOwned(File.ReadAllText(PhysicalPath(json)), File.ReadAllBytes(PhysicalPath(bin)));
                }
                catch { UnityEngine.Object.DestroyImmediate(asset); throw; }
                asset.name = Path.GetFileNameWithoutExtension(context.assetPath);
                context.AddObjectToAsset("collision", asset);
                context.SetMainObject(asset);
            }

            catch (Exception e) { context.LogImportError(e.Message); }
        }

        internal static Source ReadSource(string path)
        {
            var source = JsonUtility.FromJson<Source>(File.ReadAllText(PhysicalPath(path)));
            return source ?? throw new InvalidDataException("Missing GUID source manifest.");
        }

        static GUID ParseGuid(string value)
        {
            if (value == null || value.Length != 32)
                throw new InvalidDataException("Source manifest requires JSON and BIN asset GUIDs. Rebind both source assets.");
            for (int i = 0; i < value.Length; i++)
                if (!Uri.IsHexDigit(value[i]))
                    throw new InvalidDataException("Invalid source asset GUID.");
            var guid = new GUID(value);
            if (guid.Empty())
                throw new InvalidDataException("Source asset GUID cannot be empty.");
            return guid;
        }

        static string Resolve(GUID guid, string label)
        {
            string path = AssetDatabase.GUIDToAssetPath(guid.ToString());
            if (string.IsNullOrEmpty(path) || !File.Exists(PhysicalPath(path)))
                throw new InvalidDataException($"Missing {label} asset GUID {guid}. Rebind the source; path hints are never fallback references.");
            return path;
        }

        internal static void WriteSource(string path, string json, string bin)
        {
            SaveSource(path, AssetDatabase.AssetPathToGUID(json), AssetDatabase.AssetPathToGUID(bin));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }

        internal static string PhysicalPath(string assetPath)
        {
            if (string.IsNullOrEmpty(assetPath))
                throw new InvalidDataException("Missing asset path.");
            if (!assetPath.StartsWith("Packages/", StringComparison.Ordinal))
                return Path.GetFullPath(assetPath);
            var package = PackageInfo.FindForAssetPath(assetPath);
            if (package == null || !assetPath.StartsWith(package.assetPath + "/", StringComparison.Ordinal))
                throw new InvalidDataException("Cannot resolve package asset path: " + assetPath);
            return Path.GetFullPath(Path.Combine(package.resolvedPath, assetPath.Substring(package.assetPath.Length + 1)));
        }

        internal static void RequireWritableSource(string path)
        {
            var package = PackageInfo.FindForAssetPath(path);
            if (package != null && package.source != PackageSource.Embedded && package.source != PackageSource.Local)
                throw new InvalidDataException("This package is read-only. Create an SVO source manifest under Assets to edit its bindings.");
            string physical = PhysicalPath(path);
            if (File.Exists(physical) && (File.GetAttributes(physical) & FileAttributes.ReadOnly) != 0)
                throw new InvalidDataException("The source manifest is read-only: " + path);
        }

        internal static bool AcceptsSource(UnityEngine.Object asset, bool metadata, out string error)
        {
            error = null;
            if (asset == null)
                return true; // Clearing a draft is allowed; Apply validates both GUIDs.
            string path = AssetDatabase.GetAssetPath(asset), extension = Path.GetExtension(path);
            bool type = metadata ? asset is TextAsset : asset is TextAsset || asset is DefaultAsset;
            bool suffix = metadata ? extension.Equals(".json", StringComparison.OrdinalIgnoreCase) :
                extension.Equals(".bin", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bytes", StringComparison.OrdinalIgnoreCase);
            if (type && suffix && !AssetDatabase.IsValidFolder(path) && File.Exists(PhysicalPath(path)))
                return true;
            error = metadata ? "Select a JSON file asset." : "Select a BIN or bytes file asset.";
            return false;
        }

        internal static string PrepareSource(string path, string metadataGuid, string binaryGuid)
        {
            RequireWritableSource(path);
            ParseGuid(metadataGuid);
            ParseGuid(binaryGuid);
            foreach (var binding in new[] { (metadataGuid, true), (binaryGuid, false) })
            {
                var asset = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(binding.Item1));
                if (!AcceptsSource(asset, binding.Item2, out string error))
                    throw new InvalidDataException(error);
            }
            // Hints are descriptive only. A temporarily missing asset keeps its valid GUID.
            var source = new Source
            {
                metadataGuid = metadataGuid,
                binaryGuid = binaryGuid,
                metadataHint = AssetDatabase.GUIDToAssetPath(metadataGuid),
                binaryHint = AssetDatabase.GUIDToAssetPath(binaryGuid)
            };
            return JsonUtility.ToJson(source, true);
        }

        internal static void SaveSource(string path, string metadataGuid, string binaryGuid)
        {
            string content = PrepareSource(path, metadataGuid, binaryGuid);
            File.WriteAllText(PhysicalPath(path), content);
        }

        [MenuItem("Assets/Splat Collision/Create Source From Voxel JSON", true)]
        static bool CanCreate() => AssetDatabase.GetAssetPath(Selection.activeObject).EndsWith(".voxel.json", StringComparison.OrdinalIgnoreCase);

        [MenuItem("Assets/Splat Collision/Create Source From Voxel JSON")]
        static void CreateSource()
        {
            string json = AssetDatabase.GetAssetPath(Selection.activeObject), bin = SvoCollisionLoader.InferBinaryLocation(json);
            string path = json.Substring(0, json.Length - 11) + ".svocollision";
            var package = PackageInfo.FindForAssetPath(json);
            if (package != null && package.source != PackageSource.Embedded && package.source != PackageSource.Local)
                path = AssetDatabase.GenerateUniqueAssetPath("Assets/" + Path.GetFileName(path));
            if (File.Exists(PhysicalPath(path)) && !EditorUtility.DisplayDialog("Replace SVO source?", path, "Replace", "Cancel"))
                return;
            try
            {
                WriteSource(path, json, bin);
                Selection.activeObject = AssetDatabase.LoadMainAssetAtPath(path);
            }

            catch (Exception e) { Debug.LogError(e.Message); }
        }
    }
}
