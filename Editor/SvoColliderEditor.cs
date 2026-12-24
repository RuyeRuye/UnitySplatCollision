using System.IO;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace SplatCollision.Editor
{
    [CustomEditor(typeof(SvoCollider))]
    public sealed class SvoColliderEditor : UnityEditor.Editor
    {
        /// <summary>Builds the serialized source controls and the live status panel for this collider.</summary>
        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            var sheet = Resources.Load<StyleSheet>("SplatCollision/SvoInspector");
            if (sheet != null)
                panel.styleSheets.Add(sheet);

            var source = (SvoCollider)target;
            AddSource(panel);
            panel.Add(new PropertyField(serializedObject.FindProperty("loadOnEnable")));
            panel.Add(new PropertyField(serializedObject.FindProperty("root")));
            var m = serializedObject.FindProperty("mapping");
            var calibration = new Foldout { text = "Coordinate Mapping", viewDataKey = "svo-mapping", value = false };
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
            calibration.Add(new Button(() =>
            {
                Undo.RecordObject(source, "Use world coordinates");
                source.ConfigureRoot(null);
                PrefabUtility.RecordPrefabInstancePropertyModifications(source);
                serializedObject.Update();
                SceneView.RepaintAll();
            }) { text = "Use world space Root" });

            var visualization = new Foldout { text = "Visualization", viewDataKey = "svo-visualization", value = false };
            visualization.Add(new PropertyField(serializedObject.FindProperty("showCollision")));
            visualization.Add(new PropertyField(serializedObject.FindProperty("showWhenUnselected")));
            panel.Add(visualization);
            AddStatus(panel, source);
            panel.Add(new HelpBox("Use SVO queries, not Physics.Raycast. Choose a common scene Root, not the Gaussian's rotated child.", HelpBoxMessageType.Info));
            return panel;
        }

        internal static void SelectSource(SerializedObject binding, SvoSourceKind next)
        {
            var kind = binding.FindProperty("sourceKind");
            // One serialized edit gives both fields the same Undo and prefab override boundary.
            // Never clear an asset in a binding refresh: that would also run during Undo.
            if (kind.intValue == (int)SvoSourceKind.Asset && next != SvoSourceKind.Asset)
                binding.FindProperty("asset").objectReferenceValue = null;
            kind.intValue = (int)next;
            binding.ApplyModifiedProperties();
            ((SvoCollider)binding.targetObject).ApplyInspectorChanges();
        }

        void AddSource(VisualElement panel)
        {
            var kind = serializedObject.FindProperty("sourceKind");
            var asset = serializedObject.FindProperty("asset");
            var selector = new DropdownField("Source", new System.Collections.Generic.List<string>
                { "Asset", "URL", "Streaming Assets", "Local Path" }, kind.intValue);
            selector.AddToClassList(BaseField<string>.alignedFieldUssClassName);
            panel.Add(selector);
            var assetField = new PropertyField(asset, "Collision Asset");
            panel.Add(assetField);
            var url = PathField(panel, "voxelJsonUrl", SvoSourceKind.Url, "HTTP(S) .voxel.json URL. Use code for expiring signed addresses.");
            var streaming = PathField(panel, "streamingAssetsPath", SvoSourceKind.StreamingAssets, "Relative .voxel.json path inside StreamingAssets.");
            var local = PathField(panel, "localPath", SvoSourceKind.LocalPath, "Absolute .voxel.json file path on the target device.");
            var unused = new HelpBox("An unused asset reference may include duplicate data in the build.", HelpBoxMessageType.Warning);
            unused.Add(new Button(() =>
            {
                asset.objectReferenceValue = null;
                serializedObject.ApplyModifiedProperties();
            }) { text = "Clear unused reference" });
            panel.Add(unused);

            void Refresh()
            {
                var selected = (SvoSourceKind)kind.intValue;
                selector.SetValueWithoutNotify(selector.choices[kind.intValue]);
                Show(assetField, selected == SvoSourceKind.Asset);
                Show(url, selected == SvoSourceKind.Url);
                Show(streaming, selected == SvoSourceKind.StreamingAssets);
                Show(local, selected == SvoSourceKind.LocalPath);
                Show(unused, selected != SvoSourceKind.Asset && asset.objectReferenceValue != null);
            }

            selector.RegisterValueChangedCallback(_ => { SelectSource(serializedObject, (SvoSourceKind)selector.index); Refresh(); });
            panel.TrackPropertyValue(kind, _ => Refresh());
            panel.TrackPropertyValue(asset, _ => Refresh());
            Refresh();
        }

        VisualElement PathField(VisualElement panel, string property, SvoSourceKind kind, string hint)
        {
            var row = new VisualElement();
            row.AddToClassList("svo-row");
            var field = new TextField(kind == SvoSourceKind.Url ? "Voxel JSON URL" : "Voxel JSON Path")
            {
                bindingPath = property, isDelayed = true, tooltip = hint + " The paired .voxel.bin is inferred."
            };
            field.AddToClassList(BaseField<string>.alignedFieldUssClassName);
            row.Add(field);
            if (kind != SvoSourceKind.Url)
                row.Add(new Button(() =>
                {
                    bool relative = kind == SvoSourceKind.StreamingAssets;
                    string root = Application.streamingAssetsPath;
                    string picked = EditorUtility.OpenFilePanel("Select voxel JSON", relative ? root : Application.dataPath, "json");
                    if (picked.Length == 0)
                        return;
                    var location = relative ? Path.GetRelativePath(root, picked).Replace('\\', '/') : picked;
                    try { SvoSourceResolver.Resolve(kind, location); }
                    catch (System.ArgumentException error)
                    {
                        EditorUtility.DisplayDialog("Invalid voxel JSON", error.Message, "OK");
                        return;
                    }
                    field.value = location;
                }) { text = "…" });
            panel.Add(row);
            return row;
        }

        static void Show(VisualElement element, bool visible) => element.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;

        static string ConfigurationError(SvoCollider source)
        {
            if (!source.isActiveAndEnabled)
                return "Enable this component to load collision data.";
            if (source.SourceKind == SvoSourceKind.Asset)
                return source.Asset == null ? "Select a collision asset or load data from code." : null;
            try { SvoSourceResolver.Resolve(source.SourceKind, source.Location); }
            catch (System.Exception error) { return error.Message; }
            return null;
        }

        static void AddStatus(VisualElement panel, SvoCollider source)
        {
            var status = new Foldout { value = false, viewDataKey = "svo-status" };
            var details = new Label();
            details.AddToClassList("svo-status");
            status.Add(details);
            panel.Add(status);
            var config = new HelpBox("", HelpBoxMessageType.Info);
            var error = new HelpBox("", HelpBoxMessageType.Error);
            panel.Add(config);
            panel.Add(error);
            var actions = new VisualElement();
            actions.AddToClassList("svo-actions");
            var load = new Button(() =>
            {
                if (source.IsLoading) source.CancelLoad();
                else source.ObserveLoad();
            });
            var unload = new Button(source.Unload) { text = "Unload" };
            actions.Add(load);
            actions.Add(unload);
            panel.Add(actions);

            string lastMappingError = null;
            float lastScale = 0;
            void Refresh()
            {
                if (source == null)
                    return;
                bool mapped = source.TryCaptureMapping(out var mapping, out lastMappingError);
                lastScale = mapped ? mapping.Scale : 0;
                string invalid = ConfigurationError(source);
                bool temporary = source.HasData && !source.ActiveSource.Configured;
                config.text = invalid ?? (temporary ? "Active data was supplied by code. Load Configured uses the Inspector selection." : "");
                Show(config, config.text.Length != 0);
                error.text = string.Join("\n", new[] { lastMappingError, source.LastLoadError,
                    source.LastLoadError != null && source.IsReady ? "Previous data remains available." : null }).Trim();
                Show(error, error.text.Length != 0);
                status.text = "Status    ● " + (mapped ? source.LoadState.ToString() : "Invalid mapping");
                status.Q<Toggle>().style.color = !mapped || source.LoadState == SvoLoadState.Failed ? new Color(1, .39f, .32f) :
                    source.IsLoading ? new Color(.29f, .64f, 1) : source.IsReady ? new Color(.24f, .75f, .41f) : Color.gray;
                load.text = source.IsLoading ? "Cancel" : temporary ? "Load Configured" :
                    source.LoadState == SvoLoadState.Failed ? "Retry" : source.HasData ? "Reload" : "Load";
                load.SetEnabled(source.IsLoading || (invalid == null && mapped));
                unload.SetEnabled(source.HasData || source.IsLoading);
                if (status.value)
                    details.text = Describe(source, lastScale);
                SceneView.RepaintAll();
            }

            panel.RegisterCallback<AttachToPanelEvent>(_ => { source.Changed += Refresh; Refresh(); });
            panel.RegisterCallback<DetachFromPanelEvent>(_ => source.Changed -= Refresh);
            status.RegisterValueChangedCallback(_ => Refresh());
            // Transform changes don't go through serialized source fields or the load state machine.
            panel.schedule.Execute(() =>
            {
                if (source == null)
                    return;
                bool valid = source.TryCaptureMapping(out var current, out var issue);
                if (issue != lastMappingError || (valid ? current.Scale : 0) != lastScale)
                    Refresh();
            }).Every(250);
            Refresh();
        }

        static string Describe(SvoCollider source, float scale)
        {
            var text = new System.Text.StringBuilder();
            void AppendSource(string title, SvoSourceInfo info)
            {
                text.AppendLine($"{title}    {info.Label ?? "—"}");
                if (info.Json != null)
                    text.AppendLine($"Voxel JSON    {info.Json}\nVoxel BIN    {info.Binary}");
            }
            AppendSource("Active Source", source.ActiveSource);
            if (source.IsLoading)
                AppendSource("Pending Source", source.PendingSource);
            var data = source.CurrentData;
            if (data != null)
            {
                var m = data.Metadata;
                text.AppendLine($"Data Size    {data.ByteCount / 1048576.0:F2} MiB\nNode Count    {m.NodeCount:N0}");
                text.AppendLine($"Tree Depth    {m.TreeDepth}\nVoxel Resolution    {m.VoxelResolution:G5}\nWorld Scale    {scale:G5}");
            }
            if (source.LastLoadDuration is System.TimeSpan duration)
                text.AppendLine($"Load Time    {duration.TotalMilliseconds:F2} ms");
            return text.Append($"Data Version    {source.DataVersion}").ToString();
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
