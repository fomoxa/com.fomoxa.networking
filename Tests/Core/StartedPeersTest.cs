using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class StartedPeersTest
    {
        private const uint GreetingId = 0x2000_0001;

        private static Schema TestSchema() =>
            new Schema(0xCAFE, new[] { new MessageSchema(GreetingId, 0xF00D, new ulong[] { 0xF00D }) });

        private sealed class Network
        {
            public readonly LoopbackListener Listener = new LoopbackListener(64);
            public readonly ServerSession Server;
            public readonly List<ClientSession> Clients = new List<ClientSession>();
            public readonly List<ulong> Started = new List<ulong>();
            public readonly List<(ConnectionState State, bool Listed)> Seen = new List<(ConnectionState, bool)>();
            public TimeSpan Now = TimeSpan.Zero;

            public Network()
            {
                Server = new ServerSession(TestSchema(), new SessionConfig(), new SessionLimits(), new MessageDispatcher(TestSchema()), TestBundles.Protocol()).SendingLocalPeer();
                Server.OnRemoteConnectionState += args =>
                {
                    Seen.Add((args.State, Server.StartedPeers.Contains(args.PeerId)));
                    if (args.State == ConnectionState.Started)
                    {
                        Started.Add(args.PeerId);
                    }
                };
                Server.Start(Listener);
            }

            public void Connect(int count)
            {
                for (int index = 0; index < count; index++)
                {
                    var client = new ClientSession(TestSchema(), new SessionConfig(), new SessionLimits(), new MessageDispatcher(TestSchema()), TestBundles.Protocol()).AcceptingLocalPeer();
                    client.Start(Listener.Connect(), Now);
                    Clients.Add(client);
                }

                Step(20);
            }

            public void Step(int count)
            {
                for (int step = 0; step < count; step++)
                {
                    Now += TimeSpan.FromMilliseconds(16);
                    Server.Tick(Now);
                    foreach (ClientSession client in Clients)
                    {
                        client.Tick(Now);
                    }

                    Server.Flush();
                    foreach (ClientSession client in Clients)
                    {
                        client.Flush();
                    }
                }
            }
        }

        [Test]
        public void EveryStartedPeerIsListedAndTheListMatchesBroadcast()
        {
            var network = new Network();
            network.Connect(2);

            Assert.AreEqual(2, network.Server.StartedPeers.Count);
            CollectionAssert.AreEquivalent(network.Started, new List<ulong>(network.Server.StartedPeers));
            Assert.AreEqual(network.Server.StartedPeers.Count, network.Server.Broadcast(GreetingId, new byte[] { 7 }));
        }

        [Test]
        public void AKickedPeerLeavesTheListAtTheCall()
        {
            var network = new Network();
            network.Connect(2);
            ulong kicked = network.Started[0];

            Assert.IsTrue(network.Server.Kick(kicked));

            Assert.IsFalse(network.Server.StartedPeers.Contains(kicked));
            Assert.AreEqual(1, network.Server.StartedPeers.Count);
            Assert.AreEqual(2, network.Server.PeerCount);
            Assert.AreEqual(1, network.Server.Broadcast(GreetingId, new byte[] { 7 }));
        }

        [Test]
        public void ThePeerStateEventsSeeTheListAlreadyUpdated()
        {
            var network = new Network();
            network.Connect(1);
            network.Server.Kick(network.Started[0]);
            network.Step(40);

            CollectionAssert.AreEqual(
                new[] { (ConnectionState.Starting, false), (ConnectionState.Authenticating, false), (ConnectionState.Started, true), (ConnectionState.Stopped, false) },
                network.Seen);
        }

        [Test]
        public void KickingInsideTheLoopThrows()
        {
            var network = new Network();
            network.Connect(2);

            Assert.Throws<InvalidOperationException>(() =>
            {
                foreach (ulong peerId in network.Server.StartedPeers)
                {
                    network.Server.Kick(peerId);
                }
            });
        }

        [Test]
        public void CopyingTheListFirstLetsTheLoopKickEveryPeer()
        {
            var network = new Network();
            network.Connect(3);

            foreach (ulong peerId in new List<ulong>(network.Server.StartedPeers))
            {
                Assert.IsTrue(network.Server.Kick(peerId));
            }

            Assert.AreEqual(0, network.Server.StartedPeers.Count);
        }

        [Test]
        public void StoppingTheServerEmptiesTheList()
        {
            var network = new Network();
            network.Connect(2);

            network.Server.Stop();

            Assert.AreEqual(0, network.Server.StartedPeers.Count);
        }
    }
}
