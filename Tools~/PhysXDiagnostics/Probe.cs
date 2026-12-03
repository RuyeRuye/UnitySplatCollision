using UnityEngine;
using UnityEngine.SceneManagement;
using System.Threading.Tasks;

public static class SplatPhysXProbe
{
    public static async Task<string> Run()
    {
        var a = SceneManager.CreateScene("temporary native target", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var b = SceneManager.CreateScene("temporary native proxy", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        try
        {
            var wallObject = new GameObject("wall"); SceneManager.MoveGameObjectToScene(wallObject, a);
            var wall = wallObject.AddComponent<BoxCollider>(); wall.size = new Vector3(1, 10, 10); wallObject.transform.position = new Vector3(-.5f, 0, 0);
            var proxyObject = new GameObject("proxy"); SceneManager.MoveGameObjectToScene(proxyObject, b);
            var sphere = proxyObject.AddComponent<SphereCollider>(); sphere.isTrigger = true; sphere.radius = .2f;
            var capsule = proxyObject.AddComponent<CapsuleCollider>(); capsule.isTrigger = true;
            Physics.SyncTransforms();
            var position = new Vector3(.15f, 0, 0);
            bool cross = Physics.ComputePenetration(sphere, position, Quaternion.identity, wall, wallObject.transform.position, wallObject.transform.rotation, out var normal, out float depth);
            sphere.radius = .25f;
            bool changed = Physics.ComputePenetration(sphere, position, Quaternion.identity, wall, wallObject.transform.position, wallObject.transform.rotation, out _, out float changedDepth);
            SceneManager.MoveGameObjectToScene(proxyObject, a); Physics.SyncTransforms();
            bool same = Physics.ComputePenetration(sphere, position, Quaternion.identity, wall, wallObject.transform.position, wallObject.transform.rotation, out _, out float sameDepth);
            return $"cross={cross} depth={depth} normal={normal}; changed={changed} depth={changedDepth}; same={same} depth={sameDepth}";
        }
        finally
        {
            await SceneManager.UnloadSceneAsync(a); await SceneManager.UnloadSceneAsync(b);
        }
    }
}
