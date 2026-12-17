using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Editor
{
    internal sealed class FomoxaSetupWindow : EditorWindow
    {
        private string modelsFolder = FomoxaSetup.DefaultModelsFolder;
        private string generatedFolder = FomoxaSetup.DefaultGeneratedFolder;
        private string lastMessage;

        [MenuItem("Tools/Fomoxa/Setup")]
        public static void Open()
        {
            GetWindow<FomoxaSetupWindow>("Fomoxa Setup");
        }

        private void OnGUI()
        {
            IReadOnlyList<string> settings = FomoxaSetup.SettingsPaths();
            DrawSettings(settings);
            EditorGUILayout.Space();
            DrawScene(settings.Count == 1);
            if (!string.IsNullOrEmpty(lastMessage))
            {
                EditorGUILayout.Space();
                EditorGUILayout.HelpBox(lastMessage, MessageType.Info);
            }
        }

        private void DrawSettings(IReadOnlyList<string> settings)
        {
            EditorGUILayout.LabelField("Project", EditorStyles.boldLabel);
            if (settings.Count == 0)
            {
                EditorGUILayout.HelpBox("The project has no FomoxaSettings asset.", MessageType.Warning);
            }
            else if (settings.Count == 1)
            {
                EditorGUILayout.HelpBox("FomoxaSettings: " + settings[0], MessageType.Info);
            }
            else
            {
                EditorGUILayout.HelpBox("The project has more than one FomoxaSettings asset; keep exactly one:\n" + string.Join("\n", settings), MessageType.Error);
            }

            using (new EditorGUI.DisabledScope(settings.Count > 0))
            {
                modelsFolder = EditorGUILayout.TextField("Models Folder", modelsFolder);
                generatedFolder = EditorGUILayout.TextField("Generated Folder", generatedFolder);
                if (GUILayout.Button("Setup"))
                {
                    string error = FomoxaSetup.Setup(modelsFolder, generatedFolder);
                    lastMessage = error ?? $"Created {FomoxaSetup.SettingsPath}, {modelsFolder} and {generatedFolder}, and ran Generate.";
                }
            }
        }

        private void DrawScene(bool hasSettings)
        {
            Scene scene = SceneManager.GetActiveScene();
            EditorGUILayout.LabelField("Open scene: " + (string.IsNullOrEmpty(scene.name) ? "Untitled" : scene.name), EditorStyles.boldLabel);
            bool hasManager = FomoxaSetup.HasNetworkManager(scene);
            if (hasManager)
            {
                EditorGUILayout.HelpBox("The open scene already has a NetworkManager.", MessageType.Info);
            }

            using (new EditorGUI.DisabledScope(hasManager))
            {
                if (GUILayout.Button("Add NetworkManager to the open scene"))
                {
                    Selection.activeGameObject = FomoxaSetup.AddNetworkManager(scene).gameObject;
                    lastMessage = $"Added {FomoxaSetup.NetworkManagerName} to {scene.name}.";
                }
            }

            using (new EditorGUI.DisabledScope(!hasSettings || !hasManager))
            {
                if (GUILayout.Button("Assign generated lists to the open scene"))
                {
                    NetworkPrefabList prefabs = FomoxaPrefabStep.FindList();
                    NetworkSceneList scenes = FomoxaSceneStep.FindList();
                    int assigned = FomoxaSetup.AssignLists(scene, prefabs, scenes);
                    lastMessage = $"Assigned {Describe(prefabs)} and {Describe(scenes)} to {assigned} NetworkManager(s).";
                }
            }
        }

        private static string Describe(Object list) => list != null ? AssetDatabase.GetAssetPath(list) : "no list (none generated yet)";
    }
}
