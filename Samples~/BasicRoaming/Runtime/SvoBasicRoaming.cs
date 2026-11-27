using UnityEngine;

namespace SplatCollision.Samples
{
    /// <summary>Add to an empty scene. Synthetic 8x8x8 room: no file, renderer or PhysX dependency.</summary>
    public sealed class SvoBasicRoaming : MonoBehaviour
    {
        /// <summary>Optional flight controller; initially disabled by the mode coordinator.</summary>
        public SvoFlyController Flight { get; private set; }

        /// <summary>Programmatic Walk/Fly switching, independent of mouse mode.</summary>
        public SvoRoamingController Roaming { get; private set; }

        Material material;
        Mesh cubeMesh;

        /// <summary>Walking controller created by this sample.</summary>
        public SvoCharacterController Character { get; private set; }

        /// <summary>Optional target walking source created by this sample.</summary>
        public SvoClickToMove ClickToMove { get; private set; }

        /// <summary>Sample eye camera.</summary>
        public Camera ViewCamera { get; private set; }

        void Awake()
        {
            var words = new uint[25];
            words[0] = 0xff000001;
            for (int b = 0; b < 8; b++)
                words[b + 1] = (uint)b;
            for (int z = 0; z < 8; z++)
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        if (y != 0 && x != 0 && x != 7 && z != 0 && z != 7)
                            continue;
                        int block = (x >> 2) | ((y >> 2) << 1) | ((z >> 2) << 2), bit = (z & 3) * 16 + (y & 3) * 4 + (x & 3);
                        words[9 + block * 2 + (bit >> 5)] |= 1u << (bit & 31);
                    }
            var bytes = new byte[words.Length * 4];
            for (int i = 0; i < words.Length; i++)
                for (int b = 0; b < 4; b++)
                    bytes[i * 4 + b] = (byte)(words[i] >> (b * 8));
            var metadata = new SvoMetadata("1.1", default, new SvoVector3(8, 8, 8), 1, 4, 1, 9, 16);
            var source = gameObject.AddComponent<SvoCollider>();
            source.ConfigureRoot(transform);
            source.SetData(SvoCollisionData.FromBytes(metadata, bytes));
            var eye = new GameObject("SVO sample eye");
            eye.transform.SetParent(transform, false);
            eye.transform.localPosition = new Vector3(4, 2.5f, -4);
            eye.transform.localRotation = Quaternion.Euler(12, 35, 0);
            eye.tag = "MainCamera";
            ViewCamera = eye.AddComponent<Camera>();
            ViewCamera.nearClipPlane = .05f;
            ViewCamera.farClipPlane = 100;
            Character = eye.AddComponent<SvoCharacterController>();
            Character.Configure(source);
            ClickToMove = eye.AddComponent<SvoClickToMove>();
            ClickToMove.Configure(Character);
            Flight = eye.AddComponent<SvoFlyController>();
            Flight.Configure(source);
            var flyTarget = eye.AddComponent<SvoClickToFly>();
            flyTarget.Configure(Flight, ViewCamera);
            Roaming = eye.AddComponent<SvoRoamingController>();
            Roaming.Configure(Character, Flight, ClickToMove, flyTarget);
            var shader = Resources.Load<Shader>("SplatCollision/SampleRoom");
            if (shader != null)
            {
                material = new Material(shader);
                material.SetColor(material.HasProperty("_BaseColor") ? "_BaseColor" : "_Color", new Color(.3f, .5f, .65f));
            }
            cubeMesh = new Mesh { name = "SVO sample visuals" };
            cubeMesh.vertices = new[] { new Vector3(-.5f, -.5f, -.5f), new Vector3(-.5f, .5f, -.5f), new Vector3(.5f, .5f, -.5f), new Vector3(.5f, -.5f, -.5f), new Vector3(-.5f, -.5f, .5f), new Vector3(-.5f, .5f, .5f), new Vector3(.5f, .5f, .5f), new Vector3(.5f, -.5f, .5f) };
            cubeMesh.triangles = new[] { 0, 1, 2, 0, 2, 3, 4, 6, 5, 4, 7, 6, 0, 4, 5, 0, 5, 1, 3, 2, 6, 3, 6, 7, 1, 5, 6, 1, 6, 2, 0, 3, 7, 0, 7, 4 };
            cubeMesh.RecalculateNormals();
            cubeMesh.RecalculateBounds();
            Cube("Floor", new Vector3(4, .5f, -4), new Vector3(8, 1, 8));
            Cube("Left wall", new Vector3(.5f, 4, -4), new Vector3(1, 8, 8));
            Cube("Right wall", new Vector3(7.5f, 4, -4), new Vector3(1, 8, 8));
            Cube("Back wall", new Vector3(4, 4, -.5f), new Vector3(8, 8, 1));
            Cube("Front wall", new Vector3(4, 4, -7.5f), new Vector3(8, 8, 1));
        }

        void Cube(string name, Vector3 center, Vector3 size)
        {
            var cube = new GameObject(name);
            cube.transform.SetParent(transform, false);
            cube.transform.localPosition = center;
            cube.transform.localScale = size;
            // Visual mesh only: no PhysX dependency, including during the first frame.
            cube.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            var renderer = cube.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (name == "Floor")
            {
                var properties = new MaterialPropertyBlock();
                properties.SetColor("_Color", new Color(.55f, .6f, .62f));
                renderer.SetPropertyBlock(properties);
            }
        }

        void OnDestroy()
        {
            if (material != null)
                Destroy(material);
            if (cubeMesh != null)
                Destroy(cubeMesh);
        }
    }
}
