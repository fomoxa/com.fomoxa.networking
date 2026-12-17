using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fomoxa.Networking;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Editor
{
    internal static class FomoxaSetup
    {
        public const string DefaultModelsFolder = "Assets/Network/Models";
        public const string DefaultGeneratedFolder = "Assets/Network/Generated";
        public const string SettingsPath = "Assets/FomoxaSettings.asset";
        public const string NetworkManagerName = "Network Manager";

        public static IReadOnlyList<string> SettingsPaths() =>
            AssetDatabase.FindAssets("t:" + nameof(FomoxaSettings)).Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path).ToList();

        public static string Setup(string modelsFolder, string generatedFolder)
        {
            if (SettingsPaths().Count > 0)
            {
                return "the project already has a FomoxaSettings asset";
            }

            string error = CreateSettings(modelsFolder, generatedFolder, SettingsPath);
            if (error != null)
            {
                return error;
            }

            FomoxaHook.GenerateFromMenu();
            return null;
        }

        public static string CreateSettings(string modelsFolder, string generatedFolder, string settingsPath)
        {
            modelsFolder = Normalize(modelsFolder);
            generatedFolder = Normalize(generatedFolder);
            string error = CheckFolder("models folder", modelsFolder) ?? CheckFolder("generated folder", generatedFolder);
            if (error != null)
            {
                return error;
            }

            if (modelsFolder == generatedFolder)
            {
                return "the models folder and the generated folder must differ";
            }

            CreateFolder(modelsFolder);
            CreateFolder(generatedFolder);
            string keep = Path.Combine(ProjectRoot(), modelsFolder, ".gitkeep");
            if (!File.Exists(keep))
            {
                File.WriteAllText(keep, string.Empty);
            }

            var settings = ScriptableObject.CreateInstance<FomoxaSettings>();
            var serialized = new SerializedObject(settings);
            serialized.FindProperty("modelsFolder").stringValue = modelsFolder;
            serialized.FindProperty("generatedFolder").stringValue = generatedFolder;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(settings, settingsPath);
            AssetDatabase.SaveAssets();
            return null;
        }

        public static bool HasNetworkManager(Scene scene) =>
            scene.GetRootGameObjects().Any(root => root.GetComponentInChildren<NetworkManager>(true) != null);

        public static NetworkManager AddNetworkManager(Scene scene)
        {
            var managerObject = new GameObject(NetworkManagerName);
            SceneManager.MoveGameObjectToScene(managerObject, scene);
            var transport = managerObject.AddComponent<UdpNetworkTransport>();
            var manager = managerObject.AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Undo.RegisterCreatedObjectUndo(managerObject, "Add NetworkManager");
            EditorSceneManager.MarkSceneDirty(scene);
            return manager;
        }

        public static int AssignLists(Scene scene, NetworkPrefabList prefabs, NetworkSceneList scenes)
        {
            List<NetworkManager> managers = scene.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<NetworkManager>(true))
                .ToList();
            if (managers.Count == 0)
            {
                return 0;
            }

            Undo.RecordObjects(managers.ToArray(), "Assign generated lists");
            FomoxaPrefabStep.AssignCollected(scene, prefabs);
            FomoxaSceneStep.AssignCollected(scene, scenes);
            foreach (NetworkManager manager in managers)
            {
                EditorUtility.SetDirty(manager);
            }

            EditorSceneManager.MarkSceneDirty(scene);
            return managers.Count;
        }

        private static string Normalize(string folder) => (folder ?? string.Empty).Trim().Replace('\\', '/').TrimEnd('/');

        private static string CheckFolder(string label, string folder)
        {
            if (folder != "Assets" && !folder.StartsWith("Assets/"))
            {
                return $"the {label} must be inside Assets, got \"{folder}\"";
            }

            return folder == "Assets" ? $"the {label} must be a folder inside Assets, not Assets itself" : null;
        }

        private static void CreateFolder(string folder)
        {
            string parent = "Assets";
            foreach (string part in folder.Split('/').Skip(1))
            {
                string path = parent + "/" + part;
                if (!AssetDatabase.IsValidFolder(path))
                {
                    AssetDatabase.CreateFolder(parent, part);
                }

                parent = path;
            }
        }

        private static string ProjectRoot() => Directory.GetParent(Application.dataPath).FullName;
    }
}
