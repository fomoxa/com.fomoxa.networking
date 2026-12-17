using System.IO;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaSetupTest
    {
        private const string Root = "Assets/FomoxaSetupTest";
        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(Root);
        }

        [Test]
        public void CreateSettingsMakesBothFoldersAKeepFileAndTheAsset()
        {
            string error = FomoxaSetup.CreateSettings(Root + "/Network/Models/", Root + "/Network/Generated", Root + "/FomoxaSettings.asset");

            Assert.IsNull(error);
            Assert.IsTrue(AssetDatabase.IsValidFolder(Root + "/Network/Models"));
            Assert.IsTrue(AssetDatabase.IsValidFolder(Root + "/Network/Generated"));
            Assert.IsTrue(File.Exists(Path.Combine(Directory.GetParent(Application.dataPath).FullName, Root, "Network/Models/.gitkeep")));
            var settings = AssetDatabase.LoadAssetAtPath<FomoxaSettings>(Root + "/FomoxaSettings.asset");
            Assert.AreEqual(Root + "/Network/Models", settings.ModelsFolder);
            Assert.AreEqual(Root + "/Network/Generated", settings.GeneratedFolder);
        }

        [Test]
        public void CreateSettingsRejectsFoldersOutsideAssets()
        {
            StringAssert.Contains("inside Assets", FomoxaSetup.CreateSettings("Packages/Models", Root + "/Generated", Root + "/FomoxaSettings.asset"));
            StringAssert.Contains("inside Assets", FomoxaSetup.CreateSettings("Assets", Root + "/Generated", Root + "/FomoxaSettings.asset"));
            StringAssert.Contains("must differ", FomoxaSetup.CreateSettings(Root + "/Same", Root + "/Same", Root + "/FomoxaSettings.asset"));
        }

        [Test]
        public void SetupRefusesWhenTheProjectHasSettings()
        {
            Assert.That(FomoxaSetup.SettingsPaths().Count, Is.GreaterThan(0));

            Assert.AreEqual("the project already has a FomoxaSettings asset", FomoxaSetup.Setup(Root + "/Models", Root + "/Generated"));
            Assert.IsFalse(AssetDatabase.IsValidFolder(Root));
        }

        [Test]
        public void AddNetworkManagerWiresTheUdpTransport()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Assert.IsFalse(FomoxaSetup.HasNetworkManager(scene));

            NetworkManager manager = FomoxaSetup.AddNetworkManager(scene);

            Assert.AreEqual(scene, manager.gameObject.scene);
            Assert.AreEqual(FomoxaSetup.NetworkManagerName, manager.gameObject.name);
            var transport = manager.GetComponent<UdpNetworkTransport>();
            Assert.IsNotNull(transport);
            Assert.AreEqual(transport, new SerializedObject(manager).FindProperty("transport").objectReferenceValue);
            Assert.IsTrue(FomoxaSetup.HasNetworkManager(scene));
        }

        [Test]
        public void AssignListsSetsEveryManagerOfTheScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            NetworkManager first = FomoxaSetup.AddNetworkManager(scene);
            NetworkManager second = FomoxaSetup.AddNetworkManager(scene);
            var prefabs = ScriptableObject.CreateInstance<NetworkPrefabList>();
            var scenes = ScriptableObject.CreateInstance<NetworkSceneList>();
            try
            {
                Assert.AreEqual(2, FomoxaSetup.AssignLists(scene, prefabs, scenes));

                foreach (NetworkManager manager in new[] { first, second })
                {
                    Assert.AreEqual(prefabs, manager.CollectedPrefabs);
                    Assert.AreEqual(scenes, manager.CollectedScenes);
                }
            }
            finally
            {
                Object.DestroyImmediate(prefabs);
                Object.DestroyImmediate(scenes);
            }
        }
    }
}
