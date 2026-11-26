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
    public sealed class NetworkMessageBehaviourTest
    {
        private const double FrameSeconds = 1.0 / 30;
        private const string NoManager = "ChatMessageBehaviour has no NetworkManager; assign one in the Inspector or set NetworkManager";

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private TimeSpan now;

        [SetUp]
        public void CreateServer()
        {
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            server = CreateManager();
            server.ServerManager.StartConnection(1);
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in managers)
            {
                if (manager.ServerManager == null)
                {
                    continue;
                }

                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            managers.Clear();
            created.Clear();
        }

        [Test]
        public void MessagesReachTheServerOnePeerAndEveryPeerThroughTheGeneratedMethods()
        {
            (NetworkManager client, ulong peerId) = Connect();
            ChatMessageBehaviour onServer = Chat(server);
            ChatMessageBehaviour onClient = Chat(client);
            onServer.Enable();
            onClient.Enable();

            Assert.AreEqual(SendResult.Queued, onClient.Say(7));
            RunFrames(3);
            Assert.AreEqual(SendResult.Queued, onServer.Tell(peerId, 8));
            Assert.AreEqual(1, onServer.Announce(9));
            RunFrames(3);

            Assert.AreEqual(new[] { $"Post {peerId} 7" }, onServer.Calls);
            Assert.AreEqual(new[] { "Show 8", "Show 9" }, onClient.Calls);
        }

        [Test]
        public void AnEmptyManagerThrowsWhenEnablingAndWhenSending()
        {
            ChatMessageBehaviour chat = Chat(null);
            int handlers = server.ServerManager.Dispatcher.HandlerCount;

            Assert.AreEqual(NoManager, Assert.Throws<InvalidOperationException>(() => chat.Enable()).Message);
            Assert.AreEqual(NoManager, Assert.Throws<InvalidOperationException>(() => chat.Say(1)).Message);
            Assert.AreEqual(NoManager, Assert.Throws<InvalidOperationException>(() => chat.Announce(1)).Message);
            Assert.AreEqual(handlers, server.ServerManager.Dispatcher.HandlerCount);
        }

        [Test]
        public void EnablingBeforeTheManagerAwakesInitializesTheManagerFirst()
        {
            NetworkManager sleeping = CreateManager(initialize: false);
            Assert.IsNull(sleeping.ServerManager);
            ChatMessageBehaviour chat = Chat(sleeping);
            Assert.IsNull(sleeping.ServerManager);

            chat.Enable();

            Assert.IsNotNull(sleeping.ServerManager);
            Assert.IsTrue(Registered(sleeping.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(sleeping.ClientManager.Dispatcher, MessageCodecs.ShowId));
        }

        [Test]
        public void DisablingRemovesTheHandlersAndEnablingAgainRegistersThemAgain()
        {
            ChatMessageBehaviour chat = Chat(server);
            chat.Enable();
            Assert.IsTrue(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(server.ClientManager.Dispatcher, MessageCodecs.ShowId));

            chat.Disable();

            Assert.IsFalse(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsFalse(Registered(server.ClientManager.Dispatcher, MessageCodecs.ShowId));
            chat.Enable();
            Assert.IsTrue(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(server.ClientManager.Dispatcher, MessageCodecs.ShowId));
        }

        [Test]
        public void ASecondEnabledInstanceThrowsRegistersNothingAndLeavesTheFirstAlone()
        {
            ChatMessageBehaviour first = Chat(server);
            ChatMessageBehaviour second = Chat(server);
            first.Enable();

            Assert.Throws<HandlerRegistrationException>(() => second.Enable());
            second.Disable();

            Assert.IsTrue(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(server.ClientManager.Dispatcher, MessageCodecs.ShowId));
            first.Disable();
            Assert.DoesNotThrow(() => second.Enable());
        }

        [Test]
        public void SettingTheManagerWhileEnabledMovesTheHandlersAndWhileDisabledOnlyChangesTheField()
        {
            NetworkManager other = CreateManager();
            ChatMessageBehaviour chat = Chat(server);
            chat.Enable();

            chat.NetworkManager = other;

            Assert.AreSame(other, chat.NetworkManager);
            Assert.IsFalse(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(other.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(other.ClientManager.Dispatcher, MessageCodecs.ShowId));

            chat.Disable();
            chat.NetworkManager = server;

            Assert.AreSame(server, chat.NetworkManager);
            Assert.IsFalse(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsFalse(Registered(other.ServerManager.Dispatcher, MessageCodecs.PostId));
        }

        [Test]
        public void SettingTheManagerOfAnEnabledComponentThatHadNoneRegistersIt()
        {
            ChatMessageBehaviour chat = Chat(null);
            Assert.Throws<InvalidOperationException>(() => chat.Enable());

            chat.NetworkManager = server;

            Assert.IsTrue(Registered(server.ServerManager.Dispatcher, MessageCodecs.PostId));
            Assert.IsTrue(Registered(server.ClientManager.Dispatcher, MessageCodecs.ShowId));
        }

        [Test]
        public void SendingAMessageWithoutAGeneratedModelThrows()
        {
            var chat = new GameObject("Ungenerated").AddComponent<UngeneratedMessageBehaviour>();
            created.Add(chat.gameObject);
            chat.NetworkManager = server;

            var error = Assert.Throws<InvalidOperationException>(() => chat.Ask("hi"));
            Assert.AreEqual("Fomoxa.Unity.Tests.Support.UngeneratedMessageBehaviour.Ask has no generated message model for its parameters; run Tools > Fomoxa > Generate", error.Message);
        }

        private static bool Registered(MessageDispatcher dispatcher, uint messageId)
        {
            var payload = new byte[4];
            return dispatcher.Dispatch(1, messageId, payload);
        }

        private ChatMessageBehaviour Chat(NetworkManager manager)
        {
            var chat = new GameObject("Chat").AddComponent<ChatMessageBehaviour>();
            created.Add(chat.gameObject);
            chat.NetworkManager = manager;

            return chat;
        }

        private NetworkManager CreateManager(bool initialize = true)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FomoxaRegistry registry = TestObjects.Registry(
                new MessageSchema(MessageCodecs.PostId, 0xF041, new ulong[] { 0xF041 }),
                new MessageSchema(MessageCodecs.ShowId, 0xF042, new ulong[] { 0xF042 }));
            registry.Channels.Set(MessageCodecs.PostId, Channel.ReliableOrdered);
            registry.Channels.Set(MessageCodecs.ShowId, Channel.ReliableOrdered);
            manager.Registry = registry;
            if (initialize)
            {
                manager.Initialize();
                manager.FindServerSceneObjects = () => new List<NetworkObject>();
                manager.FindClientSceneObjects = () => new List<NetworkObject>();
            }

            created.Add(manager.gameObject);
            managers.Add(manager);
            return manager;
        }

        private (NetworkManager Manager, ulong PeerId) Connect()
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            server.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager();
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            server.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private void RunFrames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                foreach (NetworkManager manager in managers)
                {
                    if (manager.ServerManager != null)
                    {
                        manager.RunFrameStart(FrameSeconds, now);
                    }
                }

                foreach (NetworkManager manager in managers)
                {
                    if (manager.ServerManager != null)
                    {
                        manager.RunFrameEnd();
                    }
                }
            }
        }
    }
}
