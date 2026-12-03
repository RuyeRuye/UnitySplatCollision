using System;
using SplatCollision;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SplatSessionMatrix
{
    const string Key = "SplatCollision.RefactorSessionMatrix.";
    const string SourceName = "SplatCollision session matrix source";

    static SvoCollider Find()
    {
        foreach (var source in UnityEngine.Object.FindObjectsByType<SvoCollider>(FindObjectsSortMode.None))
            if (source.name == SourceName) return source;
        return null;
    }

    public static string Setup()
    {
        if (EditorApplication.isPlaying || SessionState.GetBool(Key + "active", false)) throw new InvalidOperationException("Session matrix setup already active or in Play Mode.");
        SessionState.SetBool(Key + "enabled", EditorSettings.enterPlayModeOptionsEnabled);
        SessionState.SetInt(Key + "flags", (int)EditorSettings.enterPlayModeOptions);
        SessionState.SetInt(Key + "activeScene", SceneManager.GetActiveScene().handle);
        SessionState.SetBool(Key + "active", true);
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        scene.name = "SplatCollision temporary session matrix";
        var go = new GameObject(SourceName); SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.position = new Vector3(1000, 100, 1000);
        var data = ScriptableObject.CreateInstance<SvoCollisionAsset>(); data.name = "SplatCollision session matrix asset";
        data.Initialize("{\"version\":\"1.1\",\"gridBounds\":{\"min\":[0,0,0],\"max\":[4,4,4]},\"voxelResolution\":1,\"leafSize\":4,\"treeDepth\":0,\"nodeCount\":1,\"leafDataCount\":2}", new byte[] { 0, 0, 0, 0, 15, 0, 15, 0, 15, 0, 15, 0 });
        var source = go.AddComponent<SvoCollider>(); source.Configure(data, go.transform);
        return "Temporary additive fixture created; original enter-play options captured.";
    }

    public static string Options(int flags)
    {
        if (EditorApplication.isPlaying || !SessionState.GetBool(Key + "active", false)) throw new InvalidOperationException("Expected an inactive prepared fixture.");
        EditorSettings.enterPlayModeOptionsEnabled = true;
        EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)flags;
        return "Options=" + EditorSettings.enterPlayModeOptions;
    }

    public static string Check()
    {
        if (!Application.isPlaying) throw new InvalidOperationException("Expected Play Mode.");
        var source = Find();
        if (source == null || !source.IsReady) throw new Exception("Persisted source did not recover: " + (source == null ? "missing source" : source.LastError));
        var manager = SplatCollisionManager.Default;
        if (!manager.IsReady) throw new Exception("Default service not ready.");
        var eye = new GameObject("temporary session matrix eye");
        try
        {
            eye.transform.position = new Vector3(1001.5f, 103, 998.5f);
            var frame = eye.AddComponent<SvoMotionFrame>(); frame.Configure(source.Root);
            var walk = eye.AddComponent<SvoCharacterController>(); walk.UpdateAutomatically = false; walk.Configure(frame);
            if (!walk.TryInitialize()) throw new Exception("Controller did not recover: " + walk.LastError);
            return "PASS flags=" + EditorSettings.enterPlayModeOptions + " providers=" + manager.Context.ProviderCount + " engagement=" + walk.Motor.Engagement;
        }
        finally { UnityEngine.Object.Destroy(eye); }
    }

    public static string CheckStopped()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Expected stopped Editor.");
        if (SplatCollisionManager.TryGetExisting(out _)) throw new Exception("Default service survived shutdown.");
        bool rejected = false;
        try { var ignored = SplatCollisionManager.Default; } catch (InvalidOperationException) { rejected = true; }
        if (!rejected) throw new Exception("Shutdown recreated the service.");
        return "PASS stopped service absent; Default access rejected.";
    }

    public static string Cleanup()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before cleanup.");
        if (!SessionState.GetBool(Key + "active", false)) return "No prepared fixture.";
        EditorSettings.enterPlayModeOptionsEnabled = SessionState.GetBool(Key + "enabled", false);
        EditorSettings.enterPlayModeOptions = (EnterPlayModeOptions)SessionState.GetInt(Key + "flags", 0);
        var source = Find();
        if (source != null)
        {
            var data = source.Asset; var scene = source.gameObject.scene;
            EditorSceneManager.CloseScene(scene, true);
            if (data != null && data.name == "SplatCollision session matrix asset") UnityEngine.Object.DestroyImmediate(data);
        }
        int active = SessionState.GetInt(Key + "activeScene", 0);
        for (int i = 0; i < SceneManager.sceneCount; i++)
            if (SceneManager.GetSceneAt(i).handle == active) SceneManager.SetActiveScene(SceneManager.GetSceneAt(i));
        SessionState.SetBool(Key + "active", false);
        return "Original enter-play options and active scene restored; temporary fixture removed.";
    }
}
