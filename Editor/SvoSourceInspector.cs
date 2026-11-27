using System;
using System.IO;
using UnityEditor;
using UnityEditor.AssetImporters;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace SplatCollision.Editor
{
    [CustomEditor(typeof(SvoCollisionImporter))]
    internal sealed class SvoCollisionImporterEditor : ScriptedImporterEditor
    {
        const string Guidance = "GUIDs are authoritative; missing sources keep their GUID until explicitly rebound. Apply saves the manifest; Revert discards edits. The Player asset contains its own complete payload.";
        HelpBox status;
        Action refreshFields;

        internal string LastError { get; private set; }

        // A missing/failed imported asset must still use staged Apply/Revert, never instant apply.
        protected override bool needsApplyRevert => true;

        protected override Type extraDataType => typeof(SvoSourceSettings);

        protected override void InitializeExtraDataInstance(UnityEngine.Object extraTarget, int targetIndex)
        {
            var source = SvoCollisionImporter.ReadSource(((AssetImporter)targets[targetIndex]).assetPath);
            var state = (SvoSourceSettings)extraTarget;
            state.metadataGuid = source.metadataGuid;
            state.binaryGuid = source.binaryGuid;
        }

        public override void SaveChanges()
        {
            extraDataSerializedObject.ApplyModifiedProperties();
            var paths = new string[targets.Length];
            var contents = new string[targets.Length];
            var originals = new byte[targets.Length][];
            int attempted = 0;
            try
            {
                // Prepare every target before touching any file or Unity's saved-data snapshot.
                for (int i = 0; i < targets.Length; i++)
                {
                    paths[i] = ((AssetImporter)targets[i]).assetPath;
                    var state = (SvoSourceSettings)extraDataTargets[i];
                    contents[i] = SvoCollisionImporter.PrepareSource(paths[i], state.metadataGuid, state.binaryGuid);
                    originals[i] = File.ReadAllBytes(SvoCollisionImporter.PhysicalPath(paths[i]));
                }
                for (int i = 0; i < paths.Length; i++)
                {
                    attempted = i + 1;
                    File.WriteAllText(SvoCollisionImporter.PhysicalPath(paths[i]), contents[i]);
                }
            }
            catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                string error = e.Message;
                for (int i = 0; i < attempted; i++)
                {
                    try
                    {
                        string path = SvoCollisionImporter.PhysicalPath(paths[i]);
                        if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(originals[i]))
                            File.WriteAllBytes(path, originals[i]);
                    }
                    catch (Exception rollback) when (rollback is IOException || rollback is UnauthorizedAccessException)
                    {
                        error += " Rollback failed for " + paths[i] + ": " + rollback.Message;
                    }
                }
                SetError(error);
                return;
            }
            SetError(null);
            base.SaveChanges();
            // Unity's default import loop tests File.Exists on the logical asset path.
            // Local packages can live outside the project; those paths need an explicit import.
            foreach (string path in paths)
                if (!File.Exists(path))
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }

        public override void DiscardChanges()
        {
            base.DiscardChanges();
            refreshFields?.Invoke();
            SetError(null);
        }

        void SetError(string error)
        {
            LastError = error;
            if (status != null)
            {
                status.text = error ?? Guidance;
                status.messageType = error == null ? HelpBoxMessageType.Info : HelpBoxMessageType.Error;
            }
        }

        public override VisualElement CreateInspectorGUI()
        {
            var panel = new VisualElement();
            refreshFields = null;
            status = new HelpBox(LastError ?? Guidance, LastError == null ? HelpBoxMessageType.Info : HelpBoxMessageType.Error);

            void Field(string label, string property)
            {
                var field = new ObjectField(label) { objectType = property == "metadataGuid" ? typeof(TextAsset) : typeof(UnityEngine.Object), allowSceneObjects = false };
                void Refresh()
                {
                    extraDataSerializedObject.Update();
                    var guid = extraDataSerializedObject.FindProperty(property).stringValue;
                    field.SetValueWithoutNotify(AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid)));
                    field.tooltip = guid;
                }
                Refresh();
                refreshFields += Refresh;
                field.RegisterValueChangedCallback(e =>
                {
                    if (!SvoCollisionImporter.AcceptsSource(e.newValue, property == "metadataGuid", out string error))
                    {
                        field.SetValueWithoutNotify(e.previousValue);
                        SetError(error);
                        return;
                    }
                    SetError(null);
                    extraDataSerializedObject.Update();
                    extraDataSerializedObject.FindProperty(property).stringValue = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(e.newValue));
                    extraDataSerializedObject.ApplyModifiedProperties();
                });
                panel.Add(field);
                field.TrackSerializedObjectValue(extraDataSerializedObject, _ => Refresh());
            }

            Field("Voxel JSON", "metadataGuid");
            Field("Voxel BIN", "binaryGuid");
            panel.Add(status);
            // Unity's importer lifecycle requires this even when the rest of the inspector is UITK.
            panel.Add(new IMGUIContainer(ApplyRevertGUI));
            return panel;
        }
    }
}
