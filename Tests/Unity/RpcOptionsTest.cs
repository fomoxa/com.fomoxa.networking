using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class RpcOptionsTest
    {
        private const uint PrefabId = 0xA6;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager host;
        private NetworkObject prefab;
        private TimeSpan now;

        [SetUp]
        public void CreateHost()
        {
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            prefab = TestPrefabs.Create("Prefab", PrefabId);
            prefab.gameObject.AddComponent<RpcOptionsBehaviour>();
            host = CreateManager();
            host.ServerManager.StartConnection(1);
            host.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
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
        public void AnObserversRpcOnTheHostRunsOnceOnTheSharedInstanceSkipsTheOwnerAndReachesALaterClient()
        {
            (NetworkManager owner, ulong ownerId) = Connect();
            (NetworkManager observer, _) = Connect();
            RpcOptionsBehaviour shared = Spawn(ownerId);

            Assert.AreEqual(1, shared.Rally(5));
            CollectionAssert.AreEqual(new[] { "Rally 5" }, shared.Calls);
            RunFrames(3);
            (NetworkManager late, _) = Connect();
            RunFrames(3);

            CollectionAssert.AreEqual(new[] { "Rally 5" }, shared.Calls);
            CollectionAssert.IsEmpty(Remote(owner, shared).Calls);
            CollectionAssert.AreEqual(new[] { "Rally 5" }, Remote(observer, shared).Calls);
            CollectionAssert.AreEqual(new[] { "Rally 5" }, Remote(late, shared).Calls);
        }

        [Test]
        public void AServerRpcRunsOnceOnTheHostAndAtOnceOnARemoteSender()
        {
            ulong localPeerId = host.ClientManager.LocalPeerId;
            RpcOptionsBehaviour shared = Spawn(localPeerId);
            (NetworkManager owner, ulong ownerId) = Connect();
            RpcOptionsBehaviour remoteShared = Spawn(ownerId);
            RpcOptionsBehaviour onOwner = Remote(owner, remoteShared);

            shared.Signal(3);
            Assert.AreEqual(SendResult.Queued, onOwner.Signal(4));
            CollectionAssert.AreEqual(new[] { $"Signal {ownerId} 4" }, onOwner.Calls);
            RunFrames(3);

            CollectionAssert.AreEqual(new[] { $"Signal {localPeerId} 3" }, shared.Calls);
            CollectionAssert.AreEqual(new[] { $"Signal {ownerId} 4" }, remoteShared.Calls);
            CollectionAssert.AreEqual(new[] { $"Signal {ownerId} 4" }, onOwner.Calls);
        }

        private (NetworkManager Manager, ulong PeerId) Connect()
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            host.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager();
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            host.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private RpcOptionsBehaviour Spawn(ulong ownerId)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            host.ServerManager.Spawn(instance, ownerId);
            RunFrames(3);
            return instance.GetComponent<RpcOptionsBehaviour>();
        }

        private static RpcOptionsBehaviour Remote(NetworkManager client, RpcOptionsBehaviour onServer) =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<RpcOptionsBehaviour>();

        private NetworkManager CreateManager()
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FomoxaRegistry registry = TestObjects.Registry(
                new MessageSchema(RpcOptionsBehaviour.RallyId, 0xF021, new ulong[] { 0xF021 }),
                new MessageSchema(RpcOptionsBehaviour.SignalId, 0xF022, new ulong[] { 0xF022 }));
            registry.Channels.Set(RpcOptionsBehaviour.RallyId, Channel.ReliableOrdered);
            registry.Channels.Set(RpcOptionsBehaviour.SignalId, Channel.ReliableOrdered);
            manager.Registry = registry;
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(prefab);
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
