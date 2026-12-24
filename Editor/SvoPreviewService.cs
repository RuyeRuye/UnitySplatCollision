using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace SplatCollision.Editor
{
    [InitializeOnLoad]
    internal static class SvoPreviewService
    {
        static volatile bool bindingsDirty;

        static SvoPreviewService()
        {
            SvoCollisionLoader.EditorUpdate = NextUpdate;
            // OnValidate may be raised by a loading thread. Coalesce changes and inspect objects on the main thread.
            SvoCollider.ActiveSourcesChanged += MarkDirty;
            Undo.undoRedoPerformed += MarkDirty;
            EditorApplication.update += ApplyChanges;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode || state == PlayModeStateChange.ExitingPlayMode)
                    EndSession();
            };
            AssemblyReloadEvents.beforeAssemblyReload += EndSession;
        }

        static Task NextUpdate()
        {
            var next = new TaskCompletionSource<bool>();
            EditorApplication.update += Resume;
            return next.Task;

            void Resume()
            {
                EditorApplication.update -= Resume;
                next.TrySetResult(true);
            }
        }

        static void MarkDirty() => bindingsDirty = true;

        static void ApplyChanges()
        {
            if (!bindingsDirty || EditorApplication.isCompiling)
                return;
            bindingsDirty = false;
            foreach (var source in Object.FindObjectsByType<SvoCollider>(FindObjectsSortMode.None))
                source.ApplyInspectorChanges();
        }

        static void EndSession()
        {
            foreach (var source in Resources.FindObjectsOfTypeAll<SvoCollider>())
                if (!EditorUtility.IsPersistent(source) && (source.IsLoading || source.HasData))
                    source.Unload();
        }
    }
}
