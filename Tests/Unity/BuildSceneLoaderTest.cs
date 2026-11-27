using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fomoxa.Unity.Tests
{
    public sealed class BuildSceneLoaderTest
    {
        private const string Folder = "Assets/FomoxaLoaderTest";
        private const string RoomPath = Folder + "/LoaderRoom.unity";
        private const int FrameLimit = 300;
        private const LocalPhysicsMode Own = LocalPhysicsMode.Physics3D | LocalPhysicsMode.Physics2D;

        [SetUp]
        public void CreateRoomScene()
        {
            if (Application.isPlaying)
            {
                return;
            }

            if (!AssetDatabase.IsValidFolder(Folder))
            {
                AssetDatabase.CreateFolder("Assets", "FomoxaLoaderTest");
            }

            System.IO.File.WriteAllText(RoomPath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            AssetDatabase.ImportAsset(RoomPath);
            Scene room = EditorSceneManager.OpenScene(RoomPath, OpenSceneMode.Additive);
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Floor";
            floor.transform.localScale = new Vector3(10f, 1f, 10f);
            SceneManager.MoveGameObjectToScene(floor, room);
            EditorSceneManager.SaveScene(room);
            EditorSceneManager.CloseScene(room, true);

            EditorBuildSettings.scenes = EditorBuildSettings.scenes.Append(new EditorBuildSettingsScene(RoomPath, true)).ToArray();
        }

        [UnityTearDown]
        public IEnumerator RemoveRoomScene()
        {
            if (Application.isPlaying)
            {
                yield return new ExitPlayMode();
            }

            EditorBuildSettings.scenes = EditorBuildSettings.scenes.Where(scene => scene.path != RoomPath).ToArray();
            AssetDatabase.DeleteAsset(Folder);
        }

        [UnityTest]
        public IEnumerator EachLoadOfOneBuildSceneReturnsItsOwnInstanceAndOwnGetsSeparateWorlds()
        {
            yield return new EnterPlayMode();
            yield return LoadThreeInstances();
        }

        private static IEnumerator LoadThreeInstances()
        {
            var scenes = new Scene[3];
            var progress = new List<float>();
            var failures = new List<Exception>();
            BuildSceneLoads.Start(RoomPath, Own, progress.Add, scene => scenes[0] = scene, failures.Add);
            BuildSceneLoads.Start(RoomPath, Own, value => { }, scene => scenes[1] = scene, failures.Add);
            BuildSceneLoads.Start(RoomPath, LocalPhysicsMode.None, value => { }, scene => scenes[2] = scene, failures.Add);
            for (int frame = 0; frame < FrameLimit && failures.Count == 0 && scenes.Any(scene => !scene.IsValid()); frame++)
            {
                yield return null;
            }

            CollectionAssert.IsEmpty(failures);
            Assert.AreEqual(0, BuildSceneLoads.Pending);
            Assert.IsTrue(scenes.All(scene => scene.IsValid() && scene.isLoaded && scene.path == RoomPath));
            Assert.AreEqual(3, scenes.Distinct().Count());
            Assert.AreEqual(1f, progress.Last());

            PhysicsScene first = scenes[0].GetPhysicsScene();
            PhysicsScene second = scenes[1].GetPhysicsScene();
            Assert.AreNotEqual(Physics.defaultPhysicsScene, first);
            Assert.AreNotEqual(Physics.defaultPhysicsScene, second);
            Assert.AreNotEqual(first, second);
            Assert.AreNotEqual(Physics2D.defaultPhysicsScene, scenes[0].GetPhysicsScene2D());
            Assert.AreEqual(Physics.defaultPhysicsScene, scenes[2].GetPhysicsScene());

            Assert.IsTrue(first.Raycast(new Vector3(0f, 5f, 0f), Vector3.down, out RaycastHit hit, 10f));
            Assert.AreEqual(scenes[0], hit.collider.gameObject.scene);
            Assert.IsTrue(Physics.defaultPhysicsScene.Raycast(new Vector3(0f, 5f, 0f), Vector3.down, out RaycastHit shared, 10f));
            Assert.AreEqual(scenes[2], shared.collider.gameObject.scene);

            Rigidbody stepped = Ball(scenes[0]);
            Rigidbody resting = Ball(scenes[1]);
            var worlds = new OwnSceneWorlds();
            worlds.Add(scenes[0]);
            for (int step = 0; step < 10; step++)
            {
                worlds.Step(Physics.simulationMode, Physics2D.simulationMode, 0.02f);
            }

            Assert.Less(stepped.position.y, 3f);
            Assert.AreEqual(3f, resting.position.y);

            var unloading = scenes.Select(scene => SceneManager.UnloadSceneAsync(scene)).ToList();
            for (int frame = 0; frame < FrameLimit && unloading.Any(operation => !operation.isDone); frame++)
            {
                yield return null;
            }
        }

        private static Rigidbody Ball(Scene scene)
        {
            var ball = new GameObject("Ball");
            ball.AddComponent<SphereCollider>().radius = 0.5f;
            var body = ball.AddComponent<Rigidbody>();
            SceneManager.MoveGameObjectToScene(ball, scene);
            body.position = new Vector3(0f, 3f, 0f);
            ball.transform.position = body.position;
            return body;
        }
    }
}
