using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using NumericsQuaternion = System.Numerics.Quaternion;
using NumericsVector3 = System.Numerics.Vector3;

namespace Fomoxa.Unity.Tests
{
    public sealed class ServerApiObjectTest
    {
        private const uint PrefabId = 0xA1;
        private const uint PooledPrefabId = 0xD4;
        private const uint FactoryPrefabId = 0xF7;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private NetworkManager server;
        private NetworkManager client;
        private NetworkObject prefab;
        private NetworkObject pooledPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateManagers()
        {
            RecordingBehaviour.Clear();
            now = TimeSpan.Zero;
            var network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            server = CreateManager(network);
            client = CreateManager(network);
            prefab = TestPrefabs.Create("Prefab", PrefabId);
            prefab.gameObject.AddComponent<NetworkTransform>();
            pooledPrefab = TestPrefabs.CreatePooled("Pooled", PooledPrefabId, 0);
            foreach (NetworkManager manager in new[] { server, client })
            {
                manager.Prefabs.Register(prefab);
                manager.Prefabs.Register(pooledPrefab);
            }
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in new[] { client, server })
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            created.Clear();
            TestPrefabs.DestroyAllInScene();
            RecordingBehaviour.Clear();
        }

        [Test]
        public void PoseMembersReadAndWriteTheTransformInNumericsTypes()
        {
            NetworkObject parent = UnityEngine.Object.Instantiate(prefab);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab, parent.transform);
            parent.transform.SetPositionAndRotation(new Vector3(10, 0, 0), Quaternion.Euler(0, 90, 0));
            parent.transform.localScale = new Vector3(2, 2, 2);

            child.Position = new NumericsVector3(10, 2, 0);
            child.Rotation = NumericsQuaternion.CreateFromAxisAngle(NumericsVector3.UnitZ, MathF.PI / 2);

            AssertNear(new Vector3(10, 2, 0), child.transform.position);
            AssertNear(new Vector3(0, 1, 0), child.transform.localPosition);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, 0, 90), child.transform.rotation), 1e-3f);
            AssertNear(child.transform.localPosition, child.LocalPosition.ToUnity());
            Assert.Less(Quaternion.Angle(child.transform.localRotation, child.LocalRotation.ToUnity()), 1e-3f);

            child.LocalPosition = new NumericsVector3(1, 0, 0);
            child.LocalRotation = NumericsQuaternion.Identity;
            child.LocalScale = new NumericsVector3(3, 3, 3);

            AssertNear(new Vector3(1, 0, 0), child.transform.localPosition);
            AssertNear(new Vector3(10, 0, -2), child.transform.position);
            AssertNear(new Vector3(3, 3, 3), child.transform.localScale);
            AssertNear(new Vector3(3, 3, 3), child.LocalScale.ToUnity());
            AssertNear(child.transform.position, child.Position.ToUnity());
            Assert.Less(Quaternion.Angle(child.transform.rotation, child.Rotation.ToUnity()), 1e-3f);

            child.SetLocalPose(new NumericsVector3(0, 0, 1), NumericsQuaternion.CreateFromAxisAngle(NumericsVector3.UnitY, MathF.PI));

            AssertNear(new Vector3(0, 0, 1), child.transform.localPosition);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, 180, 0), child.transform.localRotation), 1e-3f);
        }

        [Test]
        public void ParentIsTheNearestNetworkObjectAboveAndSetParentGoesThroughTheServer()
        {
            Connect();
            NetworkObject parent = Spawned(new Vector3(10, 0, 0));
            NetworkObject child = Spawned(new Vector3(12, 0, 0));
            Assert.IsNull(child.Parent);

            child.SetParent(parent);
            RunFrames(5);

            Assert.AreSame(parent, child.Parent);
            Assert.AreSame(parent.transform, child.transform.parent);
            AssertNear(new Vector3(12, 0, 0), child.transform.position);
            var remoteParent = (NetworkObject)client.ClientManager.Spawned[parent.ObjectId];
            var remoteChild = (NetworkObject)client.ClientManager.Spawned[child.ObjectId];
            Assert.AreSame(remoteParent, remoteChild.Parent);

            child.SetParent(null, false);
            RunFrames(5);

            Assert.IsNull(child.Parent);
            Assert.IsNull(remoteChild.Parent);

            var holder = new GameObject("Holder");
            created.Add(holder);
            holder.transform.SetParent(parent.transform, false);
            NetworkObject below = UnityEngine.Object.Instantiate(prefab, holder.transform);
            Assert.AreSame(parent, below.Parent);
            Assert.Throws<InvalidOperationException>(() => below.SetParent(parent));
            Assert.Throws<InvalidOperationException>(() => remoteChild.SetParent(remoteParent));
        }

        [Test]
        public void ActiveIsTheOwnFlagAndActiveInTreeNeedsEveryParentActive()
        {
            NetworkObject parent = UnityEngine.Object.Instantiate(prefab);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab, parent.transform);

            Assert.IsTrue(child.Active);
            Assert.IsTrue(child.ActiveInTree);

            parent.Active = false;

            Assert.IsFalse(parent.gameObject.activeSelf);
            Assert.IsTrue(child.Active);
            Assert.IsFalse(child.ActiveInTree);

            parent.Active = true;
            child.Active = false;

            Assert.IsFalse(child.gameObject.activeSelf);
            Assert.IsFalse(child.ActiveInTree);
        }

        [Test]
        public void SceneIsTheNetworkSceneOfTheSpawnedObjectOnBothSides()
        {
            Connect();
            NetworkObject spawned = Spawned(Vector3.zero);
            RunFrames(5);
            var remote = (NetworkObject)client.ClientManager.Spawned[spawned.ObjectId];

            Assert.AreEqual(default(NetworkScene), spawned.Scene);
            Assert.AreEqual(default(NetworkScene), remote.Scene);
            Assert.AreEqual(default(NetworkScene), UnityEngine.Object.Instantiate(prefab).Scene);
        }

        [Test]
        public void BehavioursAreFoundInBehaviourIndexOrderFromTheObjectAndFromABehaviour()
        {
            Connect();
            NetworkObject spawned = Spawned(Vector3.zero);
            var recording = spawned.GetComponent<RecordingBehaviour>();
            var transformSync = spawned.GetComponent<NetworkTransform>();
            var found = new List<NetworkBehaviour> { null };

            Assert.AreSame(recording, spawned.GetBehaviour<RecordingBehaviour>());
            Assert.AreSame(transformSync, spawned.GetBehaviour<NetworkTransform>());
            Assert.AreSame(spawned.Behaviours[0], spawned.GetBehaviour<NetworkBehaviour>());
            Assert.IsNull(spawned.GetBehaviour<NetworkAnimator>());
            Assert.IsTrue(spawned.TryGetBehaviour(out NetworkTransform byTry));
            Assert.AreSame(transformSync, byTry);
            Assert.IsFalse(spawned.TryGetBehaviour(out NetworkAnimator missing));
            Assert.IsNull(missing);
            spawned.GetBehaviours(found);
            CollectionAssert.AreEqual(spawned.Behaviours, found);
            Assert.Throws<ArgumentNullException>(() => spawned.GetBehaviours<NetworkBehaviour>(null));

            Assert.AreSame(transformSync, recording.GetBehaviour<NetworkTransform>());
            Assert.IsTrue(recording.TryGetBehaviour(out RecordingBehaviour self));
            Assert.AreSame(recording, self);
            recording.GetBehaviours(found);
            CollectionAssert.AreEqual(spawned.Behaviours, found);
            Assert.Throws<ArgumentNullException>(() => recording.GetBehaviours<NetworkBehaviour>(null));

            var loose = new GameObject("Loose").AddComponent<RecordingBehaviour>();
            created.Add(loose.gameObject);
            Assert.IsNull(loose.GetBehaviour<RecordingBehaviour>());
            Assert.IsFalse(loose.TryGetBehaviour(out RecordingBehaviour none));
            Assert.IsNull(none);
            loose.GetBehaviours(found);
            Assert.AreEqual(0, found.Count);
        }

        [Test]
        public void FindBehavioursListsTheServerObjectsInObjectIdOrder()
        {
            Connect();
            NetworkObject first = Spawned(Vector3.zero);
            NetworkObject second = Spawned(Vector3.one);
            NetworkObject pooled = server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(pooled);
            RunFrames(5);
            var found = new List<RecordingBehaviour> { null };

            server.FindBehaviours(found);

            CollectionAssert.AreEqual(new[] { first.GetComponent<RecordingBehaviour>(), second.GetComponent<RecordingBehaviour>(), pooled.GetComponent<RecordingBehaviour>() }, found);
            var transforms = new List<NetworkTransform>();
            server.FindBehaviours(transforms);
            CollectionAssert.AreEqual(new[] { first.GetComponent<NetworkTransform>(), second.GetComponent<NetworkTransform>() }, transforms);

            client.FindBehaviours(found);
            Assert.AreEqual(0, found.Count);
            Assert.Throws<ArgumentNullException>(() => server.FindBehaviours<NetworkBehaviour>(null));
        }

        [Test]
        public void LogIsTheUnityLogOfTheManagerAndOfItsBehaviours()
        {
            Connect();
            NetworkObject spawned = Spawned(Vector3.zero);

            Assert.IsNotNull(server.Log);
            Assert.AreSame(server.Log, ((NetworkBehaviour)spawned.GetComponent<RecordingBehaviour>()).Log);
            Assert.AreSame(server.Log, client.Log);
            Assert.IsNull(((NetworkBehaviour)UnityEngine.Object.Instantiate(prefab).GetComponent<RecordingBehaviour>()).Log);

            LogAssert.Expect(LogType.Log, "an info line");
            LogAssert.Expect(LogType.Warning, "a warning line");
            LogAssert.Expect(LogType.Error, "an error line");
            server.Log.Info("an info line");
            server.Log.Warning("a warning line");
            server.Log.Error("an error line");
        }

        [Test]
        public void TakeByIdGivesAnInactiveInstanceAtThePoseWithItsBehavioursFound()
        {
            Connect();

            NetworkObject taken = server.Prefabs.Take(PrefabId, new NumericsVector3(1, 2, 3), NumericsQuaternion.CreateFromAxisAngle(NumericsVector3.UnitY, MathF.PI / 2));

            Assert.AreNotSame(prefab, taken);
            Assert.AreEqual(PrefabId, taken.PrefabId);
            Assert.IsFalse(taken.gameObject.activeSelf);
            Assert.IsFalse(taken.IsSpawned);
            AssertNear(new Vector3(1, 2, 3), taken.transform.position);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0, 90, 0), taken.transform.rotation), 1e-3f);
            Assert.AreSame(taken.GetComponent<RecordingBehaviour>(), taken.GetBehaviour<RecordingBehaviour>());
            Assert.AreEqual(default(NetworkScene), taken.Scene);

            server.ServerManager.Spawn(taken);
            RunFrames(5);

            Assert.IsTrue(taken.gameObject.activeSelf);
            Assert.IsTrue(client.ClientManager.Spawned.ContainsKey(taken.ObjectId));

            NetworkObject pooled = server.Prefabs.Take(PooledPrefabId, NumericsVector3.Zero, NumericsQuaternion.Identity);
            server.ServerManager.Spawn(pooled);
            server.ServerManager.Despawn(pooled);
            Assert.AreSame(pooled, server.Prefabs.Take(PooledPrefabId, NumericsVector3.UnitX, NumericsQuaternion.Identity));

            server.ServerManager.Despawn(taken);
            Assert.IsTrue(taken == null);
        }

        [Test]
        public void TakeByIdRejectsAnUnknownIdAFactoryAndAMissingScene()
        {
            server.Prefabs.Register(FactoryPrefabId, 0x1234, (position, rotation) => UnityEngine.Object.Instantiate(prefab, position, rotation));
            server.ServerManager.StartConnection(1);

            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(0xBEEF, NumericsVector3.Zero, NumericsQuaternion.Identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(FactoryPrefabId, NumericsVector3.Zero, NumericsQuaternion.Identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(PrefabId, NumericsVector3.Zero, NumericsQuaternion.Identity, new NetworkScene(7)));
        }

        private static void AssertNear(Vector3 expected, Vector3 actual) =>
            Assert.Less(Vector3.Distance(expected, actual), 1e-4f, $"expected {expected}, got {actual}");

        private NetworkObject Spawned(Vector3 position)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity);
            server.ServerManager.Spawn(instance);
            return instance;
        }

        private NetworkManager CreateManager(NetworkTransport transport)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            created.Add(manager.gameObject);
            return manager;
        }

        private void Connect()
        {
            server.ServerManager.StartConnection(1);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        private void RunFrames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                foreach (NetworkManager manager in new[] { server, client })
                {
                    manager.RunFrameStart(FrameSeconds, now);
                }

                foreach (NetworkManager manager in new[] { server, client })
                {
                    manager.RunFrameEnd();
                }
            }
        }
    }
}
