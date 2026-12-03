using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace SplatCollision.Editor
{
    [CustomEditor(typeof(SvoCollider))]
    public sealed class SvoColliderEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            var sheet = Resources.Load<StyleSheet>("SplatCollision/SvoInspector");
            if (sheet != null)
                panel.styleSheets.Add(sheet);

            void Field(string name)
            {
                panel.Add(new PropertyField(serializedObject.FindProperty(name)));
            }

            Field("asset");
            Field("root");
            var m = serializedObject.FindProperty("mapping");
            var calibration = new Foldout { text = "Coordinate mapping", value = true };
            panel.Add(calibration);

            foreach (string name in new[] { "preset", "offset", "rotation", "unitsPerSourceUnit" })
                calibration.Add(new PropertyField(m.FindPropertyRelative(name)));
            var custom = new VisualElement();
            calibration.Add(custom);

            foreach (string name in new[] { "sourceX", "sourceY", "sourceZ" })
                custom.Add(new PropertyField(m.FindPropertyRelative(name)));
            var preset = m.FindPropertyRelative("preset");

            void RefreshAxes()
            {
                custom.EnableInClassList("svo-hidden", preset.enumValueIndex != (int)SvoAxisPreset.Custom);
            }

            RefreshAxes();
            panel.TrackPropertyValue(preset, _ => RefreshAxes());
            Field("loadOnEnable");
            Field("showCollision");
            Field("showWhenUnselected");
            var actions = new VisualElement();
            actions.AddToClassList("svo-actions");
            panel.Add(actions);
            actions.Add(new Button(() => { var c = (SvoCollider)target; if (!c.LoadAsset(c.Asset)) Debug.LogError(c.LastError, c); SceneView.RepaintAll(); }) { text = "Load / reload collision" });
            actions.Add(new Button(() => { Undo.RecordObject(target, "Use world coordinates"); ((SvoCollider)target).ConfigureRoot(null); EditorUtility.SetDirty(target); serializedObject.Update(); SceneView.RepaintAll(); }) { text = "Use world space Root" });
            actions.Add(new Button(() => { ((SvoCollider)target).Unload(); SceneView.RepaintAll(); }) { text = "Unload preview / data" });
            panel.Add(new HelpBox("This is SVO collision, not a PhysX Collider. Physics.Raycast does not query it. Choose a common scene Root, not the Gaussian's rotated child.", HelpBoxMessageType.Info));
            var status = new Label();
            status.AddToClassList("svo-status");
            panel.Add(status);
            panel.schedule.Execute(() =>
            {
                if (target == null)
                    return;
                var c = (SvoCollider)target;
                if (c.TryGetInstance(out var i))
                {
                    var meta = i.Data.Metadata;
                    status.text = $"{c.LoadState} | v{meta.Version} | {i.Data.ByteCount / 1048576.0:F2} MiB\n{meta.NodeCount:N0} nodes | voxel {meta.VoxelResolution:G4} | world scale {i.Mapping.Scale:G5}";
                }
                else
                    status.text = $"{c.LoadState}: {c.LastError ?? "No loaded collision data"}";
            }).Every(250);
            return panel;
        }
    }

    [CustomEditor(typeof(SvoCharacterController))]
    public sealed class SvoCharacterControllerEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            InspectorElement.FillDefaultInspector(panel, serializedObject, this);
            panel.Add(new HelpBox("Driven Transform moves the whole target; leave it empty to drive this GameObject. Its origin is the motor eye, not the feet. Walk uses overlap resolution, not CCD. Held means synthetic-floor fallback, not engaged collision.", HelpBoxMessageType.Info));
            var status = new Label();
            panel.Add(status);
            panel.schedule.Execute(() => { if (target == null) return; var c = (SvoCharacterController)target; status.text = c.IsInitialized ? $"{c.Motor.Engagement} | grounded {c.Motor.Grounded}\n{c.LastError}" : c.LastError ?? "Waiting for Play mode / collision data"; }).Every(250);
            return panel;
        }
    }

    [CustomEditor(typeof(SvoCapsuleShape))]
    public sealed class SvoCapsuleShapeEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            var sheet = Resources.Load<StyleSheet>("SplatCollision/SvoInspector");
            if (sheet != null)
                panel.styleSheets.Add(sheet);

            InspectorElement.FillDefaultInspector(panel, serializedObject, this);
            panel.Add(new HelpBox("Dimensions are world lengths, independent of Transform scale. Height is the total height including both hemispherical caps.", HelpBoxMessageType.Info));
            var error = new HelpBox("Radius must be positive and finite. Height must be finite and at least twice the radius. Invalid dimensions are rejected at runtime; values are not changed automatically.", HelpBoxMessageType.Error) { name = "capsuleDimensionsError" };
            panel.Add(error);
            var radius = serializedObject.FindProperty("radius");
            var height = serializedObject.FindProperty("height");

            void Refresh()
            {
                float r = radius.floatValue, h = height.floatValue;
                bool valid = !float.IsNaN(r) && !float.IsInfinity(r) && r > 0 &&
                    !float.IsNaN(h) && !float.IsInfinity(h) && h >= 2 * (double)r;
                error.EnableInClassList("svo-hidden", valid);
            }

            Refresh();
            panel.TrackPropertyValue(radius, _ => Refresh());
            panel.TrackPropertyValue(height, _ => Refresh());
            return panel;
        }
    }

    [CustomEditor(typeof(SvoCollisionAsset))]
    public sealed class SvoCollisionAssetEditor : UnityEditor.Editor
    {
        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            try
            {
                var d = ((SvoCollisionAsset)target).GetData();
                panel.Add(new Label($"SVO {d.Metadata.Version}\n{d.Metadata.NodeCount:N0} nodes\n{d.ByteCount / 1048576.0:F2} MiB\nvoxel {d.Metadata.VoxelResolution:G5}"));
            }

            catch (System.Exception e) { panel.Add(new HelpBox(e.Message, HelpBoxMessageType.Error)); }
            return panel;
        }
    }
}
