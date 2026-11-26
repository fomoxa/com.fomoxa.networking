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
    public sealed class NetworkAuthenticatorMessageTest
    {
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkManager client;
        private TimeSpan now;

        [SetUp]
        public void CreateManagers()
        {
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            server = CreateManager();
            client = CreateManager();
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
        }

        [Test]
        public void TheRightCodeIsAcceptedThroughTheGeneratedMessages()
        {
            CodeAuthenticator onServer = Authenticator<CodeAuthenticator>();
            CodeAuthenticator onClient = Authenticator<CodeAuthenticator>();
            onServer.Expected = 7;
            onClient.Code = 7;
            server.ServerManager.Authenticator = onServer;
            client.ClientManager.Authenticator = onClient;

            ulong peerId = Connect();

            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            Assert.AreEqual(new[] { "RegisterServer after the generated registration", $"Join {peerId} 7" }, onServer.Calls);
            Assert.AreEqual(new[] { "Sent Queued" }, onClient.Calls);
        }

        [Test]
        public void AWrongCodeGetsTheServerMessageBeforeTheRejection()
        {
            CodeAuthenticator onServer = Authenticator<CodeAuthenticator>();
            CodeAuthenticator onClient = Authenticator<CodeAuthenticator>();
            onServer.Expected = 7;
            onClient.Code = 3;
            server.ServerManager.Authenticator = onServer;
            client.ClientManager.Authenticator = onClient;
            var states = new List<ConnectionStateArgs>();
            client.ClientManager.OnClientConnectionState += states.Add;

            ulong peerId = Connect();

            Assert.AreEqual(new[] { "RegisterServer after the generated registration", $"Join {peerId} 3" }, onServer.Calls);
            Assert.AreEqual(new[] { "Sent Queued", "Full 8" }, onClient.Calls);
            ConnectionStateArgs stop = states.Find(args => args.State == ConnectionState.Stopped);
            Assert.AreEqual(StopReason.ServerClosed, stop.Reason);
            Assert.AreEqual(SessionCloseReason.AuthenticationFailed, stop.CloseReason);
        }

        [Test]
        public void AssigningTheAuthenticatorAgainRegistersTheGeneratedMessagesAgain()
        {
            CodeAuthenticator onServer = Authenticator<CodeAuthenticator>();
            CodeAuthenticator onClient = Authenticator<CodeAuthenticator>();
            onServer.Expected = 7;
            onClient.Code = 7;
            server.ServerManager.Authenticator = onServer;
            server.ServerManager.Authenticator = null;
            server.ServerManager.Authenticator = onServer;
            client.ClientManager.Authenticator = onClient;

            Connect();

            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            Assert.AreEqual(2, onServer.Calls.FindAll(call => call == "RegisterServer after the generated registration").Count);
        }

        [Test]
        public void SendingWithoutAGeneratedModelThrows()
        {
            server.ServerManager.Authenticator = Authenticator<TestAuthenticator>();
            UngeneratedAuthenticator onClient = Authenticator<UngeneratedAuthenticator>();
            client.ClientManager.Authenticator = onClient;

            Connect();

            Assert.IsNotNull(onClient.Error);
            Assert.AreEqual("Fomoxa.Unity.Tests.Support.UngeneratedAuthenticator.Hello has no generated message model for its parameters; run Tools > Fomoxa > Generate", onClient.Error.Message);
        }

        [Test]
        public void ANullContextThrows()
        {
            CodeAuthenticator authenticator = Authenticator<CodeAuthenticator>();

            Assert.AreEqual("context", Assert.Throws<ArgumentNullException>(() => authenticator.Ask(null, 1)).ParamName);
        }

        private T Authenticator<T>()
            where T : NetworkAuthenticator
        {
            var authenticator = new GameObject(typeof(T).Name).AddComponent<T>();
            created.Add(authenticator.gameObject);
            return authenticator;
        }

        private ulong Connect()
        {
            ulong peerId = 0;
            server.ServerManager.OnRemoteConnectionState += args => peerId = args.PeerId;
            server.ServerManager.StartConnection(1);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            return peerId;
        }

        private NetworkManager CreateManager()
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            FomoxaRegistry registry = TestObjects.Registry(
                new MessageSchema(AuthenticationCodecs.JoinId, 0xF051, new ulong[] { 0xF051 }),
                new MessageSchema(AuthenticationCodecs.FullId, 0xF052, new ulong[] { 0xF052 }));
            registry.Channels.Set(AuthenticationCodecs.JoinId, Channel.ReliableOrdered);
            registry.Channels.Set(AuthenticationCodecs.FullId, Channel.ReliableOrdered);
            manager.Registry = registry;
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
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
