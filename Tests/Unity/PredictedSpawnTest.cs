using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class PredictedSpawnTest
    {
        private const uint FieldPrefabId = 0xE1;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkObject fieldPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateServer()
        {
            RecordingBehaviour.Clear();
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            fieldPrefab = TestPrefabs.Create("PredictedField", FieldPrefabId);
            fieldPrefab.gameObject.AddComponent<FieldStateBehaviour>();
            var serialized = new SerializedObject(fieldPrefab);
            serialized.FindProperty("allowPredictedSpawn").boolValue = true;
            serialized.FindProperty("allowTakeOwnership").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            server = CreateManager(2);
            server.ServerManager.StartConnection(1);
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in managers)
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            managers.Clear();
            created.Clear();
            TestPrefabs.DestroyAllInScene();
            RecordingBehaviour.Clear();
        }

        [Test]
        public void AClientSpawnsAnInstanceAtOnceAndTheServerSpawnsItsOwnForThatClient()
        {
            NetworkManager client = Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(fieldPrefab, new Vector3(1, 2, 3), Quaternion.identity);
            instance.GetComponent<FieldStateBehaviour>().Health = 7;

            client.ClientManager.Spawn(instance);

            Assert.IsTrue(instance.IsSpawned);
            Assert.IsTrue(instance.IsOwner);
            Assert.AreEqual(1, client.ClientManager.PredictedSpawnIdsLeft);
            RunFrames(5);

            var onServer = (NetworkObject)server.ServerManager.Spawned[instance.ObjectId];
            Assert.AreNotSame(instance, onServer);
            Assert.AreEqual(client.ClientManager.LocalPeerId, onServer.OwnerId);
            Assert.AreEqual(7u, onServer.GetComponent<FieldStateBehaviour>().Health);
            Assert.AreEqual(new Vector3(1, 2, 3), onServer.transform.position);
            Assert.AreEqual(2, client.ClientManager.PredictedSpawnIdsLeft);
        }

        [Test]
        public void TheClientRefusesAnInstanceWhoseFlagIsOff()
        {
            NetworkManager client = Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(fieldPrefab);
            instance.AllowPredictedSpawn = false;

            Assert.Throws<InvalidOperationException>(() => client.ClientManager.Spawn(instance));
            Assert.IsFalse(instance.IsSpawned);
        }

        [Test]
        public void TakeOwnershipMakesTheClientTheOwnerAndTheServerAgrees()
        {
            NetworkManager client = Connect();
            NetworkObject onServer = UnityEngine.Object.Instantiate(fieldPrefab);
            server.ServerManager.Spawn(onServer);
            RunFrames(3);
            var onClient = (NetworkObject)client.ClientManager.Spawned[onServer.ObjectId];

            onClient.TakeOwnership();

            Assert.IsTrue(onClient.IsOwner);
            RunFrames(5);
            Assert.AreEqual(client.ClientManager.LocalPeerId, onServer.OwnerId);
            Assert.IsTrue(onClient.IsOwner);
            Assert.Throws<InvalidOperationException>(() => fieldPrefab.TakeOwnership());
        }

        private NetworkManager Connect()
        {
            NetworkManager client = CreateManager(0);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return client;
        }

        private NetworkManager CreateManager(int predictedSpawnIds)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.FindProperty("predictedSpawnIds").intValue = predictedSpawnIds;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FomoxaRegistry registry = TestObjects.Registry(
                new MessageSchema(FieldStateBehaviourStateNetAdapter.Id, 0xF051, new ulong[] { 0xF051 }));
            registry.Channels.Set(FieldStateBehaviourStateNetAdapter.Id, Channel.ReliableOrdered);
            manager.Registry = registry;
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(fieldPrefab);
            created.Add(manager.gameObject);
            managers.Add(manager);
            return manager;
        }

        private void RunFrames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                foreach (NetworkManager manager in managers)
                {
                    manager.RunFrameStart(FrameSeconds, now);
                }

                foreach (NetworkManager manager in managers)
                {
                    manager.RunFrameEnd();
                }
            }
        }
    }
}
