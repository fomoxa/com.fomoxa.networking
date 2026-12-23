using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class StateSettingsTest
    {
        private const uint PrefabId = 0x0000_0701;
        private const uint Fingerprint = 0x0000_F1D0;
        private const double FrameSeconds = 1.0 / 30;

        private FomoxaRegistry registry;
        private StandaloneBackendTest.LoopbackFactory factory;
        private TimeSpan now;
        private NetworkRuntime server;
        private List<NetworkRuntime> clients;
        private StandalonePrefabs serverPrefabs;
        private StandalonePrefabs clientPrefabs;
        private StateReaders readers;
        private int interval;
        private bool onlyWhenDirty;
        private List<Exception> logged;
        private List<ObjectMismatchArgs> mismatches;

        [SetUp]
        public void SetUp()
        {
            registry = TestObjects.Registry(new MessageSchema(SecretCodec.Instance.MessageId, SecretCodec.Instance.MessageId, new ulong[] { SecretCodec.Instance.MessageId }));
            registry.Channels.Set(SecretCodec.Instance.MessageId, Channel.ReliableOrdered);
            factory = new StandaloneBackendTest.LoopbackFactory();
            serverPrefabs = new StandalonePrefabs();
            clientPrefabs = new StandalonePrefabs();
            clients = new List<NetworkRuntime>();
            readers = StateReaders.Owner;
            interval = 1;
            onlyWhenDirty = false;
            logged = new List<Exception>();
            mismatches = new List<ObjectMismatchArgs>();
            serverPrefabs.Register(PrefabId, Fingerprint, () => new StandaloneEntity(PrefabId, new EntityBehaviour[] { NewSecret() }));
            clientPrefabs.Register(PrefabId, Fingerprint, () => new StandaloneEntity(PrefabId, new EntityBehaviour[] { NewSecret() }));
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void AnOwnerOnlyStateAndItsCollectionsReachOnlyTheOwner()
        {
            Connect(2);
            Secret onServer = NewSecret();
            onServer.Value.Number = 5;
            onServer.Cards.Add(1);
            StandaloneEntity entity = Spawn(onServer, PeerOf(0));
            Run(5);

            onServer.Value.Number = 6;
            onServer.Cards.Add(2);
            Run(5);

            Secret owner = On(0, entity);
            Secret other = On(1, entity);
            Assert.AreEqual("5 [1]", owner.StartedWith);
            Assert.AreEqual("0 []", other.StartedWith);
            Assert.AreEqual("6 [1,2]", owner.Describe());
            Assert.AreEqual("0 []", other.Describe());
            CollectionAssert.AreEqual(new[] { "value 6", "card 2" }, owner.Changes);
            CollectionAssert.IsEmpty(other.Changes);
        }

        [Test]
        public void ANewOwnerGetsTheWholeStateAndTheOldOwnerKeepsItsLastValues()
        {
            Connect(2);
            Secret onServer = NewSecret();
            onServer.Value.Number = 5;
            onServer.Cards.Add(1);
            StandaloneEntity entity = Spawn(onServer, PeerOf(0));
            Run(5);

            Assert.IsTrue(server.ServerManager.ChangeOwner(entity, PeerOf(1)));
            Run(5);
            onServer.Value.Number = 7;
            onServer.Cards.Add(3);
            Run(5);

            Assert.AreEqual("5 [1]", On(0, entity).Describe());
            Assert.AreEqual("7 [1,3]", On(1, entity).Describe());
            CollectionAssert.AreEqual(new[] { "value 5", "reset", "value 7", "card 3" }, On(1, entity).Changes);
        }

        [Test]
        public void WithoutAnOwnerNobodyReadsTheStateUntilOneIsSet()
        {
            Connect(1);
            Secret onServer = NewSecret();
            StandaloneEntity entity = Spawn(onServer, 0);
            Run(5);
            onServer.Value.Number = 4;
            onServer.Cards.Add(9);
            Run(5);

            Assert.AreEqual("0 []", On(0, entity).Describe());

            Assert.IsTrue(server.ServerManager.ChangeOwner(entity, PeerOf(0)));
            Run(5);

            Assert.AreEqual("4 [9]", On(0, entity).Describe());
        }

        [Test]
        public void AnOwnerThatEntersThroughTheChangeGetsTheStateInItsSpawnOnly()
        {
            Connect(1);
            Secret onServer = NewSecret();
            onServer.Value.Number = 8;
            onServer.Cards.Add(2);
            var entity = new StandaloneEntity(PrefabId, new EntityBehaviour[] { onServer }) { ObserverRules = new IObserverRule[] { new ClosedRule() } };
            server.ServerManager.Spawn(entity);
            Run(5);
            Assert.AreEqual(0, clients[0].ClientManager.Spawned.Count);

            Assert.IsTrue(server.ServerManager.ChangeOwner(entity, PeerOf(0)));
            Run(5);

            Assert.AreEqual("8 [2]", On(0, entity).StartedWith);
            CollectionAssert.IsEmpty(On(0, entity).Changes);
        }

        [Test]
        public void ASendIntervalSendsTheStateEveryFewTicksAndEndsOnTheLastValue()
        {
            readers = StateReaders.Observers;
            interval = 3;
            Connect(1);
            Secret onServer = NewSecret();
            StandaloneEntity entity = Spawn(onServer, 0);
            Run(5);

            for (int frame = 1; frame <= 12; frame++)
            {
                onServer.Value.Number = frame;
                onServer.Cards.Add(frame);
                Run(1);
            }

            Run(5);

            Secret onClient = On(0, entity);
            int valueChanges = onClient.Changes.Count(change => change.StartsWith("value", StringComparison.Ordinal));
            Assert.That(valueChanges, Is.InRange(3, 5));
            Assert.AreEqual(12, onClient.Changes.Count(change => change.StartsWith("card", StringComparison.Ordinal)));
            Assert.AreEqual(onServer.Describe(), onClient.Describe());
        }

        [Test]
        public void AMarkMadeBetweenTwoSendTicksIsSentOnTheNextOne()
        {
            readers = StateReaders.Observers;
            interval = 5;
            onlyWhenDirty = true;
            Connect(1);
            Secret onServer = NewSecret();
            StandaloneEntity entity = Spawn(onServer, 0);
            Run(7);

            onServer.Value.Number = 3;
            onServer.MarkDirty();
            Run(6);

            Assert.AreEqual(3, On(0, entity).Value.Number);
        }

        [Test]
        public void SettingsAreCheckedWhenTheBehaviourRegisters()
        {
            Connect(1);
            interval = 0;
            Assert.Throws<ArgumentOutOfRangeException>(() => server.ServerManager.Spawn(new StandaloneEntity(PrefabId, new EntityBehaviour[] { NewSecret() })));

            interval = 1;
            Secret registered = NewSecret();
            server.ServerManager.Spawn(new StandaloneEntity(PrefabId, new EntityBehaviour[] { registered }));
            var error = Assert.Throws<InvalidOperationException>(() => registered.State.Readers = StateReaders.Observers);
            StringAssert.Contains("sets Readers in OnRegisterState", error.Message);
            Assert.Throws<InvalidOperationException>(() => registered.State.SendInterval = 2);
        }

        [Test]
        public void OwnerAuthorityCannotBeUsedWithAnOwnerOnlyState()
        {
            Connect(1);

            Assert.Throws<InvalidOperationException>(() => server.ServerManager.Spawn(new StandaloneEntity(PrefabId, new EntityBehaviour[] { new Registering(state =>
            {
                state.Readers = StateReaders.Owner;
                state.OwnerAuthority = true;
            }) })));
            Assert.Throws<InvalidOperationException>(() => server.ServerManager.Spawn(new StandaloneEntity(PrefabId, new EntityBehaviour[] { new Registering(state =>
            {
                state.OwnerAuthority = true;
                state.Readers = StateReaders.Owner;
            }) })));
        }

        [Test]
        public void TheLocalClientOfAHostReportsAnOwnerOnlyStateOnlyWhenItIsTheOwner()
        {
            Connect(1);
            server.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
            Secret ownedByRemote = NewSecret();
            StandaloneEntity remoteEntity = Spawn(ownedByRemote, PeerOf(0));
            Secret ownedByHost = NewSecret();
            Spawn(ownedByHost, server.ClientManager.LocalPeerId);
            Run(5);

            ownedByRemote.Value.Number = 6;
            ownedByHost.Value.Number = 9;
            Run(5);

            Assert.AreEqual(6, On(0, remoteEntity).Value.Number);
            CollectionAssert.IsEmpty(ownedByRemote.Changes);
            CollectionAssert.AreEqual(new[] { "value 9" }, ownedByHost.Changes);
        }

        private Secret NewSecret() => new Secret(readers, interval, onlyWhenDirty);

        private StandaloneEntity Spawn(Secret behaviour, ulong ownerId)
        {
            var entity = new StandaloneEntity(PrefabId, new EntityBehaviour[] { behaviour });
            server.ServerManager.Spawn(entity, ownerId);
            return entity;
        }

        private ulong PeerOf(int client) => clients[client].ClientManager.LocalPeerId;

        private Secret On(int client, StandaloneEntity onServer) =>
            (Secret)clients[client].ClientManager.Spawned[onServer.Record.ObjectId].EntityBehaviourList()[0];

        private void Connect(int clientCount)
        {
            var log = new NetworkLog(logged.Add, message => { });
            var files = new StandaloneBackendTest.MemorySceneFiles();
            server = StandaloneRuntime.Create(registry, new NetworkSettings(), factory, serverPrefabs, new StandaloneBehaviours(), files, () => now, log);
            server.ServerManager.StartConnection(7777);
            for (int index = 0; index < clientCount; index++)
            {
                NetworkRuntime client = StandaloneRuntime.Create(registry, new NetworkSettings(), factory, clientPrefabs, new StandaloneBehaviours(), files, () => now, log);
                client.ClientManager.OnObjectMismatch += mismatches.Add;
                client.ClientManager.StartConnection("127.0.0.1", 7777);
                clients.Add(client);
            }

            Run(10);
            foreach (NetworkRuntime client in clients)
            {
                Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            }
        }

        private void Run(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                server.BeginFrame(now, FrameSeconds);
                foreach (NetworkRuntime client in clients)
                {
                    client.BeginFrame(now, FrameSeconds);
                }

                server.EndFrame();
                foreach (NetworkRuntime client in clients)
                {
                    client.EndFrame();
                }
            }
        }

        private sealed class ClosedRule : IObserverRule
        {
            public bool RebuildsOnFirstAnchor => false;

            public bool RebuildsPeriodically => false;

            public bool Observes(ObserverContext context, INetworkEntity entity, ulong peerId) => false;
        }

        private sealed class Registering : EntityBehaviour
        {
            private readonly Action<NetworkState> register;

            public Registering(Action<NetworkState> register)
            {
                this.register = register;
            }

            protected override void OnRegisterState(NetworkState state) => register(state);
        }

        private sealed class SecretValue
        {
            public int Number { get; set; }
        }

        private sealed class Secret : EntityBehaviour
        {
            private readonly StateReaders readers;
            private readonly int interval;
            private readonly bool onlyWhenDirty;

            public Secret(StateReaders readers, int interval, bool onlyWhenDirty)
            {
                this.readers = readers;
                this.interval = interval;
                this.onlyWhenDirty = onlyWhenDirty;
            }

            public SecretValue Value { get; } = new SecretValue();

            public NetworkList<int> Cards { get; } = new NetworkList<int>();

            public List<string> Changes { get; } = new List<string>();

            public NetworkState State { get; private set; }

            public string StartedWith { get; private set; }

            public string Describe() => $"{Value.Number} [{string.Join(",", Cards)}]";

            public void MarkDirty() => SetStateDirty();

            public override void OnStartClient() => StartedWith = Describe();

            protected override void OnRegisterState(NetworkState state)
            {
                State = state;
                state.Readers = readers;
                state.SendInterval = interval;
                state.Use(SecretCodec.Instance, Value, previous => Changes.Add($"value {Value.Number}"), onlyWhenDirty);
                state.Use(0, Cards, (operation, index, oldItem, newItem) => Changes.Add(operation == NetworkListOperation.Add ? $"card {newItem}" : "reset"));
            }
        }

        private sealed class SecretCodec : IMessageCodec<SecretValue>
        {
            public static readonly SecretCodec Instance = new SecretCodec();

            private readonly byte[] buffer = new byte[sizeof(int)];

            public uint MessageId => 0x2000_0030;

            public ReadOnlyMemory<byte> Encode(SecretValue value)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value.Number);
                return buffer;
            }

            public void Decode(ReadOnlyMemory<byte> payload, ref SecretValue value)
            {
                value ??= new SecretValue();
                value.Number = BinaryPrimitives.ReadInt32LittleEndian(payload.Span);
            }
        }
    }
}
