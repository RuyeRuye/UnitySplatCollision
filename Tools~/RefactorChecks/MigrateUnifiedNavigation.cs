using System;
using System.IO;
using System.Linq;
using SplatCollision;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SplatNavigationSceneMigration
{
    static void Reference(UnityEngine.Object target, string field, UnityEngine.Object value)
    {
        var serialized = new SerializedObject(target);
        var property = serialized.FindProperty(field);
        if (property == null) throw new InvalidOperationException("Missing field: " + field);
        property.objectReferenceValue = value;
        serialized.ApplyModifiedProperties();
    }

    public static string Audit()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/MainScene.unity" || scene.isDirty || SceneManager.sceneCount != 1)
            throw new InvalidOperationException("Requires saved single MainScene in Edit Mode.");

        var navigators = UnityEngine.Object.FindObjectsByType<SvoClickNavigation>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (navigators.Length != 1) throw new InvalidOperationException("Expected exactly one navigator.");
        int missing = scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Transform>(true))
            .Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject));
        var navigation = navigators[0];
        var rig = navigation.gameObject;
        var walk = rig.GetComponent<SvoCharacterController>();
        var fly = rig.GetComponent<SvoFlyController>();
        var modes = rig.GetComponent<SvoRoamingController>();
        var input = rig.GetComponent<SvoPlayerInput>();
        if (missing != 0 || walk == null || fly == null || modes == null || input == null ||
            walk.MotionShape == null || fly.MotionShape == null)
            throw new InvalidOperationException("Missing scripts/components/shape bindings: " + missing);

        foreach (var target in new UnityEngine.Object[] { modes, input })
            if (new SerializedObject(target).FindProperty("clickNavigation").objectReferenceValue != navigation)
                throw new InvalidOperationException("Shared navigation binding differs on " + target.GetType().Name);
        var expected = modes.Mode == SvoRoamingMode.Fly ? (MonoBehaviour)fly : walk;
        var inputTarget = new SerializedObject(input).FindProperty("controller");
        if (inputTarget != null && inputTarget.objectReferenceValue != null && inputTarget.objectReferenceValue != expected)
            throw new InvalidOperationException("Standalone input target differs from the selected mode fixture.");
        if (new SerializedObject(navigation).FindProperty("controller").objectReferenceValue != expected)
            throw new InvalidOperationException("Navigator is not bound to selected controller.");
        var script = MonoScript.FromMonoBehaviour(navigation);
        if (script == null || script.GetClass() != typeof(SvoClickNavigation))
            throw new InvalidOperationException("Navigator MonoScript type differs.");
        return "PASS single navigator; MonoScript=SvoClickNavigation; shared bindings and shapes valid; missingScripts=0; dirty=false";
    }

    public static string BindGenericInput()
    {
        Audit();
        var scene = SceneManager.GetActiveScene();
        var navigation = UnityEngine.Object.FindFirstObjectByType<SvoClickNavigation>();
        var rig = navigation.gameObject;
        var input = rig.GetComponent<SvoPlayerInput>();
        var modes = rig.GetComponent<SvoRoamingController>();
        var target = modes.Mode == SvoRoamingMode.Fly ? (MonoBehaviour)rig.GetComponent<SvoFlyController>() : rig.GetComponent<SvoCharacterController>();
        string backup = Path.Combine(Path.GetTempPath(), "SplatUsability-MainScene-" + Guid.NewGuid().ToString("N") + ".unity");
        File.Copy(scene.path, backup);
        Undo.RecordObject(input, "Bind generic Splat input target");
        Reference(input, "controller", target);
        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Scene save failed.");
        return Audit() + "; generic input target=" + target.GetType().Name + "; backup=" + backup;
    }

    public static string RefreshSerialization()
    {
        Audit();
        var path = SceneManager.GetActiveScene().path;
        string backup = Path.Combine(Path.GetTempPath(), "SplatNavigation-Serialization-" + Guid.NewGuid().ToString("N") + ".unity");
        File.Copy(path, backup);
        AssetDatabase.ForceReserializeAssets(new[] { path }, ForceReserializeAssetsOptions.ReserializeAssets);
        return Audit() + "; serialization refreshed; backup=" + backup;
    }

    public static string Run()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlaying || scene.path != "Assets/Scenes/MainScene.unity" || scene.isDirty || SceneManager.sceneCount != 1)
            throw new InvalidOperationException("Requires the saved, unmodified, single MainScene in Edit Mode.");

        var navigators = UnityEngine.Object.FindObjectsByType<SvoClickNavigation>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        if (navigators.Length != 1) throw new InvalidOperationException("Expected one former walking navigator.");
        var navigation = navigators[0];
        var rig = navigation.gameObject;
        var walk = rig.GetComponent<SvoCharacterController>();
        var fly = rig.GetComponent<SvoFlyController>();
        var modes = rig.GetComponent<SvoRoamingController>();
        var input = rig.GetComponent<SvoPlayerInput>();
        var text = File.ReadAllText(scene.path);
        if (walk == null || fly == null || modes == null || input == null ||
            GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(rig) != 1 ||
            !text.Contains("guid: f9007256499d06c4b960348c4e79d220"))
            throw new InvalidOperationException("The scene no longer matches the inspected old Fly navigator fixture.");

        string backup = Path.Combine(Path.GetTempPath(), "SplatNavigation-MainScene-" + Guid.NewGuid().ToString("N") + ".unity");
        File.Copy(scene.path, backup);
        Undo.IncrementCurrentGroup();
        int group = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Unify Splat click navigation");
        try
        {
            Undo.RegisterCompleteObjectUndo(rig, "Remove inspected obsolete Fly navigator");
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(rig);
            var capsule = rig.GetComponent<SvoCapsuleShape>() ?? Undo.AddComponent<SvoCapsuleShape>(rig);
            var sphere = rig.GetComponent<SvoSphereShape>() ?? Undo.AddComponent<SvoSphereShape>(rig);
            Reference(walk, "shape", capsule);
            Reference(fly, "shape", sphere);
            Reference(navigation, "controller", modes.Mode == SvoRoamingMode.Fly ? (MonoBehaviour)fly : walk);
            Reference(navigation, "viewCamera", walk.DrivenTransform?.GetComponent<Camera>());
            Reference(modes, "clickNavigation", navigation);
            Reference(input, "clickNavigation", navigation);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Scene save failed.");
            Undo.CollapseUndoOperations(group);
            return "PASS one navigator, old Fly missing script removed, required shape bindings explicit; scene saved. Backup=" + backup;
        }
        catch
        {
            Undo.RevertAllDownToGroup(group);
            throw;
        }
    }
}
