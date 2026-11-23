using System.Collections.Generic;
using System;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class FieldStateTest
    {
        private const uint FieldPrefabId = 0xD1;
        private const uint MarkedPrefabId = 0xD2;
        private const uint KnightPrefabId = 0xD3;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkObject fieldPrefab;
        private NetworkObject markedPrefab;
        private NetworkObject knightPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateServer()
        {
            RecordingBehaviour.Clear();
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            fieldPrefab = TestPrefabs.Create("Field", FieldPrefabId);
            fieldPrefab.gameObject.AddComponent<FieldStateBehaviour>();
            markedPrefab = TestPrefabs.Create("MarkedField", MarkedPrefabId);
            markedPrefab.gameObject.AddComponent<MarkedFieldStateBehaviour>();
            knightPrefab = TestPrefabs.Create("Knight", KnightPrefabId);
            knightPrefab.gameObject.AddComponent<FieldKnightBehaviour>();
            server = CreateManager(network);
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
        public void InitialFieldsAreInPlaceBeforeOnStartClientAndAreNotReportedAsChanges()
        {
            NetworkManager client = Connect();

            FieldStateBehaviour onServer = SpawnField(7, "ace", 2);
            FieldStateBehaviour onClient = Remote<FieldStateBehaviour>(client, onServer);

            Assert.AreEqual(7u, onClient.HealthAtStartClient);
            Assert.AreEqual(7u, onClient.Health);
            Assert.AreEqual("ace", onClient.Title);
            Assert.AreEqual(2u, onClient.Badge.Value);
            Assert.IsEmpty(onClient.Changes);
        }

        [Test]
        public void ChangedFieldsAreCopiedBeforeTheCallbacksOfTheFieldsThatDifferRun()
        {
            NetworkManager client = Connect();
            FieldStateBehaviour onServer = SpawnField(7, "ace", 2);
            FieldStateBehaviour onClient = Remote<FieldStateBehaviour>(client, onServer);

            onServer.Health = 8;
            onServer.Title = "rookie";
            RunFrames(5);

            Assert.AreEqual(8u, onClient.Health);
            Assert.AreEqual("rookie", onClient.Title);
            Assert.AreEqual(new[] { "health 7->8 field 8 title rookie" }, onClient.Changes);

            onServer.Badge = new GeneratedNotice { Value = 2 };
            onServer.Title = "veteran";
            RunFrames(5);

            Assert.AreEqual("veteran", onClient.Title);
            Assert.AreEqual(new[] { "health 7->8 field 8 title rookie" }, onClient.Changes);

            onServer.Badge.Value = 5;
            RunFrames(5);

            Assert.AreEqual(5u, onClient.Badge.Value);
            Assert.AreEqual(new[] { "health 7->8 field 8 title rookie", "badge 2->5" }, onClient.Changes);
            Assert.IsEmpty(onServer.Changes);
        }

        [Test]
        public void ChangeToAFieldOnTheClientIsOverwrittenByTheNextStateFromTheServer()
        {
            NetworkManager client = Connect();
            FieldStateBehaviour onServer = SpawnField(7, "ace", 2);
            FieldStateBehaviour onClient = Remote<FieldStateBehaviour>(client, onServer);

            onClient.Health = 100;
            onServer.Health = 9;
            RunFrames(5);

            Assert.AreEqual(9u, onClient.Health);
            Assert.AreEqual(new[] { "health 7->9 field 9 title ace" }, onClient.Changes);
        }

        [Test]
        public void HostClientIsToldOfChangesWithTheSharedFieldsAlreadyCurrent()
        {
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            NetworkObject instance = UnityEngine.Object.Instantiate(fieldPrefab);
            FieldStateBehaviour shared = instance.GetComponent<FieldStateBehaviour>();
            shared.Health = 1;
            host.ServerManager.Spawn(instance);
            RunFrames(3);

            shared.Health = 2;
            RunFrames(1);
            shared.Health = 3;
            RunFrames(5);

            Assert.AreEqual(1u, shared.HealthAtStartClient);
            Assert.AreEqual(3u, shared.Health);
            Assert.AreEqual(new[] { "health 1->3 field 3 title ", "health 2->3 field 3 title " }, shared.Changes);
        }

        [Test]
        public void StateModelAttributeTurnsOnMarking()
        {
            NetworkManager client = Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(markedPrefab);
            MarkedFieldStateBehaviour onServer = instance.GetComponent<MarkedFieldStateBehaviour>();
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            MarkedFieldStateBehaviour onClient = Remote<MarkedFieldStateBehaviour>(client, onServer);

            onServer.Level = 8;
            RunFrames(5);

            Assert.AreEqual(0u, onClient.Level);

            onServer.MarkChanged();
            RunFrames(5);

            Assert.AreEqual(8u, onClient.Level);
        }

        [Test]
        public void FieldsOfTheBaseTypeAreSynchronisedAndItsCallbackRuns()
        {
            NetworkManager client = Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(knightPrefab);
            FieldKnightBehaviour onServer = instance.GetComponent<FieldKnightBehaviour>();
            onServer.Health = 3;
            onServer.Armor = 4;
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            FieldKnightBehaviour onClient = Remote<FieldKnightBehaviour>(client, onServer);

            Assert.AreEqual(3u, onClient.Health);
            Assert.AreEqual(4u, onClient.Armor);

            onServer.Health = 5;
            onServer.Armor = 6;
            RunFrames(5);

            Assert.AreEqual(5u, onClient.Health);
            Assert.AreEqual(6u, onClient.Armor);
            Assert.AreEqual(new[] { "health 3->5" }, onClient.Changes);
        }

        private NetworkManager Connect()
        {
            NetworkManager client = CreateManager(network);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return client;
        }

        private FieldStateBehaviour SpawnField(uint health, string title, uint badge)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(fieldPrefab);
            FieldStateBehaviour onServer = instance.GetComponent<FieldStateBehaviour>();
            onServer.Health = health;
            onServer.Title = title;
            onServer.Badge = new GeneratedNotice { Value = badge };
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            return onServer;
        }

        private static T Remote<T>(NetworkManager client, T onServer)
            where T : NetworkBehaviour =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<T>();

        private NetworkManager CreateManager(NetworkTransport transport)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FomoxaRegistry registry = TestObjects.Registry(
                new MessageSchema(FieldStateBehaviourStateNetAdapter.Id, 0xF051, new ulong[] { 0xF051 }),
                new MessageSchema(FieldHeroNetAdapter.Id, 0xF052, new ulong[] { 0xF052 }),
                new MessageSchema(FieldKnightBehaviourStateNetAdapter.Id, 0xF053, new ulong[] { 0xF053 }));
            registry.Channels.Set(FieldStateBehaviourStateNetAdapter.Id, Channel.ReliableOrdered);
            registry.Channels.Set(FieldHeroNetAdapter.Id, Channel.ReliableOrdered);
            registry.Channels.Set(FieldKnightBehaviourStateNetAdapter.Id, Channel.ReliableOrdered);
            manager.Registry = registry;
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(fieldPrefab);
            manager.Prefabs.Register(markedPrefab);
            manager.Prefabs.Register(knightPrefab);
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
