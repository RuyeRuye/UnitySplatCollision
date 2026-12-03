using UnityEditor;

namespace SplatCollision.Editor
{
    [InitializeOnLoad]
    static class SplatCollisionRuntimeCleanup
    {
        static SplatCollisionRuntimeCleanup()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingPlayMode) SplatCollisionManager.Shutdown();
            };
            AssemblyReloadEvents.beforeAssemblyReload += SplatCollisionManager.Shutdown;
        }
    }
}
