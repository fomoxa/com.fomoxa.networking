using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using System.Linq;
using BundleFixture;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class FieldPredictionTest
    {
        private const uint MoverPrefabId = 0xD6;
        private const double FrameSeconds = 1.0 / 60;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkObject moverPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateNetwork()
        {
            now = TimeSpan.FromSeconds(1);
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            moverPrefab = TestPrefabs.Create("FieldMover", MoverPrefabId);
            moverPrefab.gameObject.AddComponent<FieldMoverBehaviour>();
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
        }

        [Test]
        public void InputFieldsDriveTheServerAndAnAccuratePredictionReconcilesOnlyToStart()
        {
            NetworkManager server = StartServer();
            (NetworkManager client, ulong clientId) = Connect(server);
            FieldMoverBehaviour onServer = Spawn(server, clientId);
            FieldMoverBehaviour onClient = Remote(client, onServer);
            RunFrames(60);

            Assert.IsTrue(onClient.IsPredicting);
            Assert.Greater(onServer.Position, 0);
            Assert.AreEqual(1, onClient.ReconcileCount);
            Assert.AreEqual(1, onClient.Restores.Count);
            Assert.Greater(onClient.Captures, 0);
            Assert.AreEqual(0, onServer.ReplayedApplies);
            AssertAgrees(onServer, onClient);
        }

        [Test]
        public void AMispredictionIsRestoredIntoTheFieldsAndReplayed()
        {
            NetworkManager server = StartServer();
            (NetworkManager client, ulong clientId) = Connect(server);
            FieldMoverBehaviour onServer = Spawn(server, clientId);
            FieldMoverBehaviour onClient = Remote(client, onServer);
            RunFrames(30);
            int replayedBefore = onClient.ReplayedApplies;

            onClient.Bias = 5;
            RunFrames(30);

            Assert.AreEqual(2, onClient.ReconcileCount);
            Assert.AreEqual(2, onClient.Restores.Count);
            Assert.Greater(onClient.ReplayedApplies, replayedBefore);
            AssertAgrees(onServer, onClient);
        }

        private static void AssertAgrees(FieldMoverBehaviour onServer, FieldMoverBehaviour onClient)
        {
            uint latest = onServer.PositionAt.Keys.Max();
            List<uint> common = onServer.PositionAt.Keys.Where(tick => tick > latest - 10 && onClient.PositionAt.ContainsKey(tick)).ToList();
            Assert.IsNotEmpty(common);
            foreach (uint tick in common)
            {
                Assert.AreEqual(onServer.PositionAt[tick], onClient.PositionAt[tick], $"position at tick {tick}");
            }
        }

        private NetworkManager StartServer()
        {
            NetworkManager server = CreateManager();
            server.ServerManager.StartConnection(1);
            return server;
        }

        private (NetworkManager Manager, ulong PeerId) Connect(NetworkManager server)
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            server.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager();
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(30);
            server.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private FieldMoverBehaviour Spawn(NetworkManager server, ulong ownerId)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(moverPrefab);
            server.ServerManager.Spawn(instance, ownerId);
            RunFrames(3);
            return instance.GetComponent<FieldMoverBehaviour>();
        }

        private static FieldMoverBehaviour Remote(NetworkManager client, NetworkBehaviour onServer) =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<FieldMoverBehaviour>();

        private NetworkManager CreateManager()
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.FindProperty("tickRate").intValue = 60;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(moverPrefab);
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
