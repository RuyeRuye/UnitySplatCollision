using System;
using UnityEngine;

namespace SplatCollision
{
    /// <summary>Imported by the .svocollision importer. Raw JSON/bin files remain unchanged.</summary>
    [PreferBinarySerialization]
    public sealed class SvoCollisionAsset : ScriptableObject
    {
        [SerializeField, HideInInspector] string metadataJson;
        [SerializeField, HideInInspector] byte[] packedBytes;
        [NonSerialized] SvoCollisionData cached;

        /// <summary>Returns cached validated shared data; no source-file IO is required in Player.</summary>
        public SvoCollisionData GetData()
        {
            return cached ?? (cached = SvoCollisionData.FromOwnedBytes(SvoJson.ParseMetadata(metadataJson), packedBytes));
        }

        /// <summary>Copies caller data; safe for runtime generated ScriptableObject assets.</summary>
        public void Initialize(string json, byte[] bytes)
        {
            var data = SvoCollisionData.FromBytes(SvoJson.ParseMetadata(json), bytes);
            metadataJson = json;
            packedBytes = data.OwnedBytes;
            cached = data;
        }

        // Importer owns this freshly read array, so a second full payload copy provides no isolation benefit.
        internal void InitializeOwned(string json, byte[] owned)
        {
            var data = SvoCollisionData.TakeOwnership(SvoJson.ParseMetadata(json), owned);
            metadataJson = json;
            packedBytes = data.OwnedBytes;
            cached = data;
        }

        void OnValidate()
        {
            cached = null;
        }
    }
}
