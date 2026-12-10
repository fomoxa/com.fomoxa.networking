using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class NetworkObjectParentTest
    {
        private const uint PrefabId = 0xA1;
        private const uint PooledPrefabId = 0xD4;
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
            pooledPrefab = TestPrefabs.CreatePooled("Pooled", PooledPrefabId, 1);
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
        public void SetParentParentsBothSidesKeepsTheWorldPoseAndStartsANewTransformGeneration()
        {
            Connect();
            NetworkObject parent = Spawned(new Vector3(10, 0, 0), Quaternion.Euler(0, 90, 0), new Vector3(2, 2, 2));
            NetworkObject child = Spawned(new Vector3(12, 1, 0), Quaternion.identity, Vector3.one);
            RunFrames(5);

            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
            RunFrames(5);

            var remoteParent = (NetworkObject)client.ClientManager.Spawned[parent.ObjectId];
            var remoteChild = (NetworkObject)client.ClientManager.Spawned[child.ObjectId];
            Assert.AreSame(parent.transform, child.transform.parent);
            Assert.AreSame(remoteParent.transform, remoteChild.transform.parent);
            AssertNear(new Vector3(12, 1, 0), child.transform.position);
            AssertNear(new Vector3(12, 1, 0), remoteChild.transform.position);
            AssertNear(child.transform.localPosition, remoteChild.transform.localPosition);
            Assert.AreEqual(1, child.GetComponent<NetworkTransform>().Generation);
            Assert.AreEqual(0, parent.GetComponent<NetworkTransform>().Generation);

            parent.transform.position = new Vector3(20, 0, 0);
            RunFrames(5);

            AssertNear(child.transform.position, remoteChild.transform.position);

            Assert.IsTrue(server.ServerManager.SetParent(child, null, false));
            RunFrames(5);

            Assert.IsNull(child.transform.parent);
            Assert.IsNull(remoteChild.transform.parent);
            AssertNear(child.transform.position, remoteChild.transform.position);
            Assert.AreEqual(2, child.GetComponent<NetworkTransform>().Generation);
        }

        [Test]
        public void ALateClientGetsTheParentFirstAndTheChildWithItsLocalPoseAndScale()
        {
            server.ServerManager.StartConnection(1);
            NetworkObject child = Spawned(new Vector3(3, 0, 0), Quaternion.identity, Vector3.one);
            NetworkObject parent = Spawned(new Vector3(1, 0, 0), Quaternion.Euler(0, 0, 90), new Vector3(2, 2, 2));
            server.ServerManager.SetParent(child, parent);
            Vector3 localPosition = child.transform.localPosition;
            Vector3 localScale = child.transform.localScale;

            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);

            var remoteParent = (NetworkObject)client.ClientManager.Spawned[parent.ObjectId];
            var remoteChild = (NetworkObject)client.ClientManager.Spawned[child.ObjectId];
            Assert.AreSame(remoteParent.transform, remoteChild.transform.parent);
            AssertNear(localPosition, remoteChild.transform.localPosition);
            AssertNear(localScale, remoteChild.transform.localScale);
            AssertNear(new Vector3(3, 0, 0), remoteChild.transform.position);
            Assert.Less(RecordingBehaviour.Log.IndexOf($"{parent.ObjectId} StartClient"), RecordingBehaviour.Log.IndexOf($"{child.ObjectId} StartClient"));
        }

        [Test]
        public void DespawningAParentDespawnsItsChildFirstAndAPooledChildLeavesTheParent()
        {
            Connect();
            NetworkObject parent = Spawned(Vector3.zero, Quaternion.identity, Vector3.one);
            NetworkObject child = server.Prefabs.Take(pooledPrefab, new Vector3(1, 0, 0), Quaternion.identity);
            server.ServerManager.Spawn(child);
            server.ServerManager.SetParent(child, parent);
            RunFrames(5);
            var remoteChild = (NetworkObject)client.ClientManager.Spawned[child.ObjectId];
            uint parentId = parent.ObjectId;
            uint childId = child.ObjectId;
            RecordingBehaviour.Clear();

            Assert.IsTrue(server.ServerManager.Despawn(parent));
            RunFrames(5);

            CollectionAssert.AreEqual(new[] { $"{childId} StopServer", $"{parentId} StopServer", $"{childId} StopClient", $"{parentId} StopClient" }, RecordingBehaviour.Log);
            Assert.IsFalse(child.IsSpawned);
            Assert.IsFalse(child == null);
            Assert.AreSame(PoolRootOf(server), child.transform.parent);
            Assert.IsFalse(remoteChild == null);
            Assert.AreSame(PoolRootOf(client), remoteChild.transform.parent);
            Assert.AreEqual(0, client.ClientManager.Spawned.Count);
        }

        [Test]
        public void AChildWithADynamicBodyIsRefusedAndAKinematicOneIsParented()
        {
            Connect();
            NetworkObject parent = Spawned(Vector3.zero, Quaternion.identity, Vector3.one);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab);
            Rigidbody body = child.gameObject.AddComponent<Rigidbody>();
            body.useGravity = false;
            server.ServerManager.Spawn(child);

            Assert.Throws<InvalidOperationException>(() => server.ServerManager.SetParent(child, parent));
            Assert.IsNull(child.transform.parent);

            body.isKinematic = true;

            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
            Assert.AreSame(parent.transform, child.transform.parent);
            Assert.Throws<ArgumentException>(() => server.ServerManager.SetParent(parent, child));
            Assert.Throws<ArgumentException>(() => server.ServerManager.SetParent(parent, UnityEngine.Object.Instantiate(prefab)));
            Assert.IsFalse(server.ServerManager.SetParent(UnityEngine.Object.Instantiate(prefab), parent));
        }

        [Test]
        public void AParentKeepsOnlyItsOwnBehavioursAndBodies()
        {
            Connect();
            NetworkObject parent = Spawned(Vector3.zero, Quaternion.identity, Vector3.one);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab);
            child.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            server.ServerManager.Spawn(child);

            server.ServerManager.SetParent(child, parent);

            Assert.AreEqual(2, parent.OwnComponents<NetworkBehaviour>().Count);
            Assert.AreEqual(1, parent.OwnComponents<RecordingBehaviour>().Count);
            Assert.AreEqual(0, parent.OwnComponents<Rigidbody>().Count);
            Assert.AreEqual(1, child.OwnComponents<Rigidbody>().Count);
            Assert.IsTrue(parent.Owns(parent.GetComponent<NetworkTransform>()));
            Assert.IsFalse(parent.Owns(child.GetComponent<NetworkTransform>()));
        }

        private static Transform PoolRootOf(NetworkManager manager) => manager.transform.Find("Fomoxa Pool");

        private static void AssertNear(Vector3 expected, Vector3 actual) =>
            Assert.Less(Vector3.Distance(expected, actual), 1e-4f, $"expected {expected}, got {actual}");

        private NetworkObject Spawned(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab, position, rotation);
            instance.transform.localScale = scale;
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
