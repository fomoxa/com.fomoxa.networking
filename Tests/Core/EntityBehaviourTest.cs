using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class EntityBehaviourTest
    {
        [Test]
        public void RegisterRunsEachHookOnceInOrder()
        {
            var behaviour = new RecordingBehaviour();

            Register(behaviour);
            Register(behaviour);

            CollectionAssert.AreEqual(new[] { "generated", "rpcs", "state", "input" }, behaviour.Calls);
        }

        [Test]
        public void ARegisteredServerRpcIsFoundByItsMessageId()
        {
            var behaviour = new RecordingBehaviour { ServerRpc = true };

            Register(behaviour);

            Assert.IsTrue(behaviour.TryGetServerRpc(TickPingNetAdapter.Instance.MessageId, out ServerRpc rpc));
            Assert.IsTrue(rpc.RequireOwnership);
            CollectionAssert.AreEqual(new[] { TickPingNetAdapter.Instance.MessageId }, behaviour.ServerRpcIds);
        }

        [Test]
        public void TheSameServerRpcTwiceThrowsWithTheDeclaringType()
        {
            var behaviour = new RecordingBehaviour { ServerRpc = true, ServerRpcTwice = true };

            var error = Assert.Throws<HandlerRegistrationException>(() => Register(behaviour));

            StringAssert.Contains(typeof(RecordingBehaviour).FullName, error.Message);
            StringAssert.Contains("as a server RPC twice", error.Message);
        }

        [Test]
        public void StateOnTheUnreliableChannelIsRejected()
        {
            var behaviour = new RecordingBehaviour { StateCodec = TickPingNetAdapter.Instance };

            var error = Assert.Throws<HandlerRegistrationException>(() => Register(behaviour));

            StringAssert.Contains("not on the reliable-ordered channel", error.Message);
        }

        [Test]
        public void StateOnTheReliableChannelGetsASlot()
        {
            var behaviour = new RecordingBehaviour { StateCodec = AnimatorStateNetAdapter.Instance };

            Register(behaviour);

            Assert.IsNotNull(behaviour.StateSlot);
            Assert.AreEqual(AnimatorStateNetAdapter.Instance.MessageId, behaviour.StateSlot.MessageId);
        }

        [Test]
        public void SendingBeforeAttachThrowsNotSpawned()
        {
            var behaviour = new RecordingBehaviour();

            var error = Assert.Throws<InvalidOperationException>(() => behaviour.SendPing());

            Assert.AreEqual("RecordingBehaviour is not spawned on the client", error.Message);
        }

        [Test]
        public void AServerRpcGoesToTheLinkWithTheBehaviourIndex()
        {
            var behaviour = new RecordingBehaviour();
            var link = new FakeLink { Client = true };
            behaviour.Attach(link, 3);

            SendResult result = behaviour.SendPing();

            Assert.AreEqual(SendResult.Queued, result);
            Assert.AreEqual(1, link.Sent.Count);
            Assert.AreEqual((TickPingNetAdapter.Instance.MessageId, (byte)3, 0UL), link.Sent[0]);
        }

        [Test]
        public void AnObserversRpcOnTheClientOnlyThrowsNotSpawnedOnTheServer()
        {
            var behaviour = new RecordingBehaviour();
            behaviour.Attach(new FakeLink { Client = true }, 0);

            var error = Assert.Throws<InvalidOperationException>(() => behaviour.BroadcastPing());

            Assert.AreEqual("RecordingBehaviour is not spawned on the server", error.Message);
        }

        [Test]
        public void AParameterlessRpcWithoutAGeneratedModelThrows()
        {
            var behaviour = new RecordingBehaviour();
            behaviour.Attach(new FakeLink { Client = true }, 0);

            var error = Assert.Throws<InvalidOperationException>(() => behaviour.SendNamed("Jump"));

            StringAssert.Contains(typeof(RecordingBehaviour).FullName + ".Jump has no generated parameterless RPC model", error.Message);
        }

        [Test]
        public void AParameterlessRpcUsesTheIdOfTheDeclaringType()
        {
            var behaviour = new RecordingBehaviour();
            var link = new FakeLink { Client = true };
            link.Ids.Set(typeof(RecordingBehaviour).FullName, "Jump", 0x0A0B0C0D);
            behaviour.Attach(link, 1);

            behaviour.SendNamed("Jump");

            Assert.AreEqual((0x0A0B0C0Du, (byte)1, 0UL), link.Sent[0]);
        }

        [Test]
        public void ValuesGoThroughTheirPackerWithTheIdOfItsCodec()
        {
            var behaviour = new RecordingBehaviour { Packs = true };
            Register(behaviour);
            var link = new FakeLink { Client = true, Server = true };
            behaviour.Attach(link, 2);

            Assert.AreEqual(SendResult.Queued, behaviour.ServerRpcFrom("Aim", 7u));
            Assert.AreEqual(1, behaviour.ObserversRpcFrom("Sum", (3u, 4u)));
            Assert.AreEqual(SendResult.Queued, behaviour.TargetRpcFrom(5, "Aim", 9u));

            uint id = U32ValueNetAdapter.Instance.MessageId;
            CollectionAssert.AreEqual(new[] { (id, (byte)2, 0UL), (id, (byte)2, 0UL), (id, (byte)2, 5UL) }, link.Sent);
            CollectionAssert.AreEqual(new byte[] { 7, 0, 0, 0 }, link.Bodies[0]);
            CollectionAssert.AreEqual(new byte[] { 7, 0, 0, 0 }, link.Bodies[1]);
            CollectionAssert.AreEqual(new byte[] { 9, 0, 0, 0 }, link.Bodies[2]);
        }

        [Test]
        public void ValuesOfAnotherTypeThrowAtTheCall()
        {
            var behaviour = new RecordingBehaviour { Packs = true };
            Register(behaviour);
            var link = new FakeLink { Client = true };
            behaviour.Attach(link, 0);

            var error = Assert.Throws<ArgumentException>(() => behaviour.ServerRpcFrom("Aim", 7));

            Assert.AreEqual("values", error.ParamName);
            StringAssert.Contains(typeof(RecordingBehaviour).FullName + ".Aim takes System.UInt32, not System.Int32", error.Message);
            Assert.IsEmpty(link.Sent);
        }

        [Test]
        public void AnRpcWithoutAPackerThrowsNotGenerated()
        {
            var behaviour = new RecordingBehaviour();
            Register(behaviour);
            behaviour.Attach(new FakeLink { Client = true }, 0);

            var error = Assert.Throws<InvalidOperationException>(() => behaviour.ServerRpcFrom("Aim", 7u));

            Assert.AreEqual(typeof(RecordingBehaviour).FullName + ".Aim has no generated RPC model for its parameters; run Tools > Fomoxa > Generate", error.Message);
        }

        [Test]
        public void SendingValuesBeforeAttachThrowsNotSpawned()
        {
            var behaviour = new RecordingBehaviour { Packs = true };
            Register(behaviour);

            var error = Assert.Throws<InvalidOperationException>(() => behaviour.ServerRpcFrom("Aim", 7u));

            Assert.AreEqual("RecordingBehaviour is not spawned on the client", error.Message);
        }

        [Test]
        public void TheSamePackerTwiceThrowsWithTheDeclaringType()
        {
            var behaviour = new RecordingBehaviour { Packs = true, PackTwice = true };

            var error = Assert.Throws<HandlerRegistrationException>(() => Register(behaviour));

            StringAssert.Contains(typeof(RecordingBehaviour).FullName + " registers the parameters of RPC Aim twice", error.Message);
        }

        [TestCase(RpcOptions.ExcludeOwner)]
        [TestCase(RpcOptions.BufferLast)]
        public void AServerRpcTakesOnlyRunLocally(RpcOptions options)
        {
            var behaviour = new RecordingBehaviour { ServerOptions = options };

            var error = Assert.Catch<ArgumentException>(() => Register(behaviour));

            StringAssert.Contains("a server RPC takes only RpcOptions.RunLocally", error.Message);
        }

        [Test]
        public void AClientRpcRefusesAnUnknownOption()
        {
            var behaviour = new RecordingBehaviour { ClientOptions = (RpcOptions)8 };

            var error = Assert.Catch<ArgumentException>(() => Register(behaviour));

            StringAssert.Contains("unknown RpcOptions 8", error.Message);
        }

        [Test]
        public void AnObserversRpcHandsItsOptionsToTheLinkAndRunsLocallyAfterQueuing()
        {
            var behaviour = new RecordingBehaviour { ClientOptions = RpcOptions.RunLocally | RpcOptions.BufferLast };
            Register(behaviour);
            var link = new FakeLink { Server = true };
            behaviour.Attach(link, 1);

            Assert.AreEqual(1, behaviour.BroadcastPing());

            CollectionAssert.AreEqual(new[] { RpcOptions.RunLocally | RpcOptions.BufferLast }, link.ObserverOptions);
            CollectionAssert.AreEqual(new[] { "generated", "rpcs", "state", "input", "observed" }, behaviour.Calls);
        }

        [Test]
        public void AServerRpcWithRunLocallyRunsOnTheClientWithItsPeerIdButNotOnTheHost()
        {
            var onClient = new RecordingBehaviour { ServerOptions = RpcOptions.RunLocally };
            Register(onClient);
            onClient.Attach(new FakeLink { Client = true, LocalClientPeerId = 9 }, 0);
            var onHost = new RecordingBehaviour { ServerOptions = RpcOptions.RunLocally };
            Register(onHost);
            onHost.Attach(new FakeLink { Client = true, Server = true, LocalClientPeerId = 4 }, 0);

            onClient.SendPing();
            onHost.SendPing();

            Assert.AreEqual("ping 9", onClient.Calls[onClient.Calls.Count - 1]);
            CollectionAssert.DoesNotContain(onHost.Calls, "ping 4");
        }

        private static void Register(EntityBehaviour behaviour) =>
            behaviour.Register(new RpcMessageIds(), TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), new InputRules { Allowed = true });

        private sealed class RecordingBehaviour : EntityBehaviour
        {
            public readonly List<string> Calls = new List<string>();

            public bool ServerRpc { get; set; }

            public bool ServerRpcTwice { get; set; }

            public bool Packs { get; set; }

            public bool PackTwice { get; set; }

            public object StateCodec { get; set; }

            public RpcOptions? ServerOptions { get; set; }

            public RpcOptions? ClientOptions { get; set; }

            public SendResult SendPing() => SendServerRpc(TickPingNetAdapter.Instance, new TickPing());

            public int BroadcastPing() => SendObserversRpc(TickPingNetAdapter.Instance, new TickPing());

            public SendResult SendNamed(string rpc) => SendServerRpc(rpc);

            protected override void OnRegisterGeneratedRpcs(NetworkRpcs rpc) => Calls.Add("generated");

            protected override void OnRegisterRpcs(NetworkRpcs rpc)
            {
                Calls.Add("rpcs");
                if (ServerRpc)
                {
                    rpc.OnServer(TickPingNetAdapter.Instance, (peerId, ping) => { });
                }

                if (ServerOptions is RpcOptions serverOptions)
                {
                    rpc.OnServer(TickPingNetAdapter.Instance, (peerId, ping) => Calls.Add($"ping {peerId}"), true, serverOptions);
                }

                if (ClientOptions is RpcOptions clientOptions)
                {
                    rpc.OnClient(TickPingNetAdapter.Instance, ping => Calls.Add("observed"), clientOptions);
                }

                if (ServerRpcTwice)
                {
                    rpc.OnServer(TickPingNetAdapter.Instance, (peerId, ping) => { });
                }

                if (Packs)
                {
                    rpc.Pack<uint, U32Value>("Aim", U32ValueNetAdapter.Instance, (values, model) => model.Value = values);
                    rpc.Pack<(uint, uint), U32Value>("Sum", U32ValueNetAdapter.Instance, (values, model) => model.Value = values.Item1 + values.Item2);
                }

                if (PackTwice)
                {
                    rpc.Pack<uint, U32Value>("Aim", U32ValueNetAdapter.Instance, (values, model) => model.Value = values);
                }
            }

            protected override void OnRegisterState(NetworkState state)
            {
                Calls.Add("state");
                if (StateCodec is IMessageCodec<AnimatorState> animator)
                {
                    state.Use(animator, new AnimatorState());
                }
                else if (StateCodec is IMessageCodec<TickPing> ping)
                {
                    state.Use(ping, new TickPing());
                }
            }

            protected override void OnRegisterInput(NetworkInput input) => Calls.Add("input");
        }

        private sealed class FakeLink : IBehaviourLink
        {
            public readonly List<(uint MessageId, byte BehaviourIndex, ulong PeerId)> Sent = new List<(uint, byte, ulong)>();

            public readonly List<byte[]> Bodies = new List<byte[]>();

            public readonly RpcMessageIds Ids = new RpcMessageIds();

            public bool Server { get; set; }

            public bool Client { get; set; }

            public INetworkEntity Entity => null;

            public bool SpawnedOnServer => Server;

            public bool SpawnedOnClient => Client;

            public bool IsReplaying => false;

            public RpcMessageIds RpcIds(bool server) => Ids;

            public SendResult SendToServer(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body)
            {
                Sent.Add((messageId, behaviourIndex, 0));
                Bodies.Add(body.ToArray());
                return SendResult.Queued;
            }

            public ulong LocalClientPeerId { get; set; }

            public readonly List<RpcOptions> ObserverOptions = new List<RpcOptions>();

            public int SendToObservers(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options)
            {
                ObserverOptions.Add(options);
                Sent.Add((messageId, behaviourIndex, 0));
                Bodies.Add(body.ToArray());
                return 1;
            }

            public SendResult SendToObserver(ulong peerId, uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body)
            {
                Sent.Add((messageId, behaviourIndex, peerId));
                Bodies.Add(body.ToArray());
                return SendResult.Queued;
            }
        }
    }
}
