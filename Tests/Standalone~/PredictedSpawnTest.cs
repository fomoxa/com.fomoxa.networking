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
    public sealed class PredictedSpawnTest
    {
        private const uint PrefabId = 0x0000_0801;
        private const uint Fingerprint = 0x0000_F2D0;
        private const double FrameSeconds = 1.0 / 30;

        private FomoxaRegistry registry;
        private StandaloneBackendTest.LoopbackFactory factory;
        private TimeSpan now;
        private NetworkRuntime server;
        private List<NetworkRuntime> clients;
        private StandalonePrefabs serverPrefabs;
        private StandalonePrefabs clientPrefabs;
        private bool serverAllows;
        private int predictedSpawnIds;
        private List<Exception> logged;
        private List<string> warnings;
        private List<ObjectMismatchArgs> mismatches;
        private List<INetworkEntity> ended;

        [SetUp]
        public void SetUp()
        {
            registry = TestObjects.Registry(new MessageSchema(ItemCodec.Instance.MessageId, ItemCodec.Instance.MessageId, new ulong[] { ItemCodec.Instance.MessageId }));
            registry.Channels.Set(ItemCodec.Instance.MessageId, Channel.ReliableOrdered);
            factory = new StandaloneBackendTest.LoopbackFactory();
            serverPrefabs = new StandalonePrefabs();
            clientPrefabs = new StandalonePrefabs();
            clients = new List<NetworkRuntime>();
            serverAllows = true;
            predictedSpawnIds = 2;
            logged = new List<Exception>();
            warnings = new List<string>();
            mismatches = new List<ObjectMismatchArgs>();
            ended = new List<INetworkEntity>();
            serverPrefabs.Register(PrefabId, Fingerprint, () => NewEntity(serverAllows));
            serverPrefabs.Ended = ended.Add;
            clientPrefabs.Register(PrefabId, Fingerprint, () => NewEntity(true));
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void APredictedSpawnShowsAtOnceAndTheServerConfirmsItWithTheSameValues()
        {
            Connect(2);
            StandaloneEntity predicted = NewEntity(true);
            Item onClient = ItemOf(predicted);
            onClient.Value.Number = 5;
            onClient.Tags.Add(1);

            clients[0].ClientManager.Spawn(predicted);

            uint objectId = predicted.Record.ObjectId;
            Assert.AreNotEqual(0u, objectId);
            Assert.AreSame(predicted, clients[0].ClientManager.Spawned[objectId]);
            Assert.IsTrue(clients[0].ClientManager.Objects.IsOwner(objectId));
            Assert.AreEqual(1, clients[0].ClientManager.PredictedSpawnIdsLeft);
            Assert.AreEqual("5 [1]", onClient.StartedWith);

            Run(5);

            INetworkEntity onServer = server.ServerManager.Spawned[objectId];
            Assert.AreEqual("5 [1]", ItemOf(onServer).Describe());
            Assert.AreEqual(PeerOf(0), onServer.Record.OwnerId);
            Assert.AreEqual("5 [1]", ItemOf(clients[1].ClientManager.Spawned[objectId]).StartedWith);
            Assert.IsFalse(clients[0].ClientManager.Objects.IsPredicted(objectId));
            CollectionAssert.IsEmpty(onClient.Changes);
            Assert.AreEqual(2, clients[0].ClientManager.PredictedSpawnIdsLeft);
            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void TheConfirmationReplacesPredictedValuesTheServerChanged()
        {
            Connect(1);
            server.ServerManager.PredictedSpawnFilter = (peerId, entity) =>
            {
                ItemOf(entity).Value.Number = 9;
                ItemOf(entity).Tags.Add(2);
                return true;
            };
            StandaloneEntity predicted = NewEntity(true);
            Item onClient = ItemOf(predicted);
            onClient.Value.Number = 5;
            onClient.Tags.Add(1);

            clients[0].ClientManager.Spawn(predicted);
            Run(5);

            Assert.AreEqual("9 [1,2]", onClient.Describe());
            CollectionAssert.AreEqual(new[] { "tags reset", "value 9" }, onClient.Changes);
            Assert.AreEqual("9 [1,2]", ItemOf(server.ServerManager.Spawned[predicted.Record.ObjectId]).Describe());
        }

        [Test]
        public void ARejectedSpawnIsDespawnedThenReportedAndTheIdIsReplaced()
        {
            Connect(2);
            ulong askedBy = 0;
            server.ServerManager.PredictedSpawnFilter = (peerId, entity) =>
            {
                askedBy = peerId;
                return false;
            };
            var rejected = new List<INetworkEntity>();
            clients[0].ClientManager.OnPredictedSpawnRejected += entity =>
            {
                Assert.IsTrue(ItemOf(entity).Stopped);
                rejected.Add(entity);
            };
            StandaloneEntity predicted = NewEntity(true);

            clients[0].ClientManager.Spawn(predicted);
            uint objectId = predicted.Record.ObjectId;
            Run(5);

            Assert.AreEqual(PeerOf(0), askedBy);
            CollectionAssert.AreEqual(new[] { predicted }, rejected);
            Assert.IsFalse(clients[0].ClientManager.Spawned.ContainsKey(objectId));
            Assert.IsFalse(server.ServerManager.Spawned.ContainsKey(objectId));
            Assert.IsFalse(clients[1].ClientManager.Spawned.ContainsKey(objectId));
            Assert.AreEqual(1, ended.Count);
            Assert.AreEqual(2, clients[0].ClientManager.PredictedSpawnIdsLeft);
            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void TheServerRejectsWithAWarningASpawnOfAPrefabWithoutTheFlag()
        {
            serverAllows = false;
            Connect(1);
            var rejected = new List<INetworkEntity>();
            clients[0].ClientManager.OnPredictedSpawnRejected += rejected.Add;

            clients[0].ClientManager.Spawn(NewEntity(true));
            Run(5);

            Assert.AreEqual(1, rejected.Count);
            Assert.AreEqual(0, server.ServerManager.Spawned.Count);
            Assert.That(warnings, Has.Some.Contains("does not allow predicted spawns"));
            Assert.AreEqual(1, ended.Count);
        }

        [Test]
        public void TheClientChecksTheFlagTheIdsAndTheObjectBeforeSending()
        {
            Connect(1);
            ClientManager client = clients[0].ClientManager;

            var noFlag = Assert.Throws<InvalidOperationException>(() => client.Spawn(NewEntity(false)));
            StringAssert.Contains("AllowPredictedSpawn", noFlag.Message);
            Assert.Throws<InvalidOperationException>(() => client.Spawn(new StandaloneEntity(PrefabId, 0x55, 0x66, new EntityBehaviour[] { new Item() }) { AllowPredictedSpawn = true }));
            Assert.AreEqual(2, client.PredictedSpawnIdsLeft);

            StandaloneEntity first = NewEntity(true);
            client.Spawn(first);
            Assert.Throws<ArgumentException>(() => client.Spawn(first));
            client.Spawn(NewEntity(true));
            var noId = Assert.Throws<InvalidOperationException>(() => client.Spawn(NewEntity(true)));
            StringAssert.Contains("PredictedSpawnIds", noId.Message);
            Assert.AreEqual(2, client.Spawned.Count);
        }

        [Test]
        public void WithoutPredictedSpawnIdsTheClientHasNoIdToSpawnWith()
        {
            predictedSpawnIds = 0;
            Connect(1);

            Assert.AreEqual(0, clients[0].ClientManager.PredictedSpawnIdsLeft);
            Assert.Throws<InvalidOperationException>(() => clients[0].ClientManager.Spawn(NewEntity(true)));
        }

        [Test]
        public void KeptIdsAreNeverGivenToObjectsTheServerSpawns()
        {
            predictedSpawnIds = 3;
            Connect(1);
            var serverIds = new List<uint>();
            for (int index = 0; index < 6; index++)
            {
                StandaloneEntity entity = NewEntity(true);
                server.ServerManager.Spawn(entity);
                serverIds.Add(entity.Record.ObjectId);
            }

            Run(5);
            var predictedIds = new List<uint>();
            for (int index = 0; index < 3; index++)
            {
                StandaloneEntity predicted = NewEntity(true);
                clients[0].ClientManager.Spawn(predicted);
                predictedIds.Add(predicted.Record.ObjectId);
            }

            Run(5);

            CollectionAssert.IsEmpty(serverIds.Intersect(predictedIds));
            Assert.AreEqual(9, server.ServerManager.Spawned.Count);
            Assert.AreEqual(3, server.ServerManager.Objects.GrantedIdCount(PeerOf(0)));
            Assert.AreEqual(3, clients[0].ClientManager.PredictedSpawnIdsLeft);
        }

        [Test]
        public void TheIdsOfAPeerThatLeavesAreDropped()
        {
            Connect(1);
            ulong peerId = PeerOf(0);
            Assert.AreEqual(2, server.ServerManager.Objects.GrantedIdCount(peerId));

            clients[0].ClientManager.StopConnection();
            Run(10);

            Assert.AreEqual(0, server.ServerManager.Objects.GrantedIdCount(peerId));
            Assert.AreEqual(0, clients[0].ClientManager.PredictedSpawnIdsLeft);
        }

        [Test]
        public void TakingOwnershipChangesTheOwnerAtOnceAndTheServerAccepts()
        {
            Connect(2);
            StandaloneEntity entity = NewEntity(true);
            server.ServerManager.Spawn(entity, PeerOf(0));
            Run(5);
            Item onClient = ItemOf(clients[1].ClientManager.Spawned[entity.Record.ObjectId]);

            clients[1].ClientManager.TakeOwnership(clients[1].ClientManager.Spawned[entity.Record.ObjectId]);

            Assert.IsTrue(clients[1].ClientManager.Objects.IsOwner(entity.Record.ObjectId));
            Assert.IsTrue(clients[1].ClientManager.Objects.IsClaimingOwnership(entity.Record.ObjectId));
            CollectionAssert.AreEqual(new[] { $"owner from {PeerOf(0)}" }, onClient.Changes);

            Run(5);

            Assert.AreEqual(PeerOf(1), entity.Record.OwnerId);
            Assert.IsTrue(clients[1].ClientManager.Objects.IsOwner(entity.Record.ObjectId));
            Assert.IsFalse(clients[1].ClientManager.Objects.IsClaimingOwnership(entity.Record.ObjectId));
            Assert.IsFalse(clients[0].ClientManager.Objects.IsOwner(entity.Record.ObjectId));
            CollectionAssert.AreEqual(new[] { $"owner from {PeerOf(0)}" }, onClient.Changes);
        }

        [Test]
        public void ARejectedOwnershipRequestTurnsBackAndIsReported()
        {
            Connect(2);
            server.ServerManager.OwnershipRequestFilter = (peerId, entity) => false;
            StandaloneEntity entity = NewEntity(true);
            server.ServerManager.Spawn(entity, PeerOf(0));
            Run(5);
            INetworkEntity onClient = clients[1].ClientManager.Spawned[entity.Record.ObjectId];
            var rejected = new List<INetworkEntity>();
            clients[1].ClientManager.OnOwnershipRejected += rejected.Add;

            clients[1].ClientManager.TakeOwnership(onClient);
            Run(5);

            Assert.AreEqual(PeerOf(0), entity.Record.OwnerId);
            Assert.IsFalse(clients[1].ClientManager.Objects.IsOwner(entity.Record.ObjectId));
            CollectionAssert.AreEqual(new[] { onClient }, rejected);
            CollectionAssert.AreEqual(new[] { $"owner from {PeerOf(0)}", $"owner from {PeerOf(1)}" }, ItemOf(onClient).Changes);
            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void AnOwnerChangeOnTheWayWaitsForTheAnswer()
        {
            Connect(2);
            server.ServerManager.OwnershipRequestFilter = (peerId, entity) => false;
            StandaloneEntity entity = NewEntity(true);
            server.ServerManager.Spawn(entity);
            Run(5);
            INetworkEntity onClient = clients[0].ClientManager.Spawned[entity.Record.ObjectId];

            clients[0].ClientManager.TakeOwnership(onClient);
            Assert.IsTrue(server.ServerManager.ChangeOwner(entity, PeerOf(1)));
            Run(1);
            Run(5);

            Assert.IsFalse(clients[0].ClientManager.Objects.IsOwner(entity.Record.ObjectId));
            Assert.IsTrue(clients[0].ClientManager.Objects.TryGet(entity.Record.ObjectId, out ObjectRow row));
            Assert.AreEqual(PeerOf(1), row.OwnerId);
            CollectionAssert.AreEqual(new[] { "owner from 0", $"owner from {PeerOf(0)}" }, ItemOf(onClient).Changes);
        }

        [Test]
        public void TheServerRejectsWithAWarningAnOwnershipRequestForAnObjectWithoutTheFlag()
        {
            Connect(1);
            StandaloneEntity entity = NewEntity(false);
            server.ServerManager.Spawn(entity);
            Run(5);
            INetworkEntity onClient = clients[0].ClientManager.Spawned[entity.Record.ObjectId];
            ((StandaloneEntity)onClient).AllowTakeOwnership = false;

            var error = Assert.Throws<InvalidOperationException>(() => clients[0].ClientManager.TakeOwnership(onClient));
            StringAssert.Contains("AllowTakeOwnership", error.Message);

            ((StandaloneEntity)onClient).AllowTakeOwnership = true;
            var rejected = new List<INetworkEntity>();
            clients[0].ClientManager.OnOwnershipRejected += rejected.Add;
            clients[0].ClientManager.TakeOwnership(onClient);
            Run(5);

            Assert.AreEqual(1, rejected.Count);
            Assert.AreEqual(0ul, entity.Record.OwnerId);
            Assert.That(warnings, Has.Some.Contains("does not allow taking ownership"));
        }

        [Test]
        public void TheLocalClientOfAHostSpawnsAndTakesOwnershipOnTheServerAtOnce()
        {
            Connect(1);
            server.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
            ulong hostPeer = server.ClientManager.LocalPeerId;
            StandaloneEntity predicted = NewEntity(true);

            server.ClientManager.Spawn(predicted);

            Assert.AreSame(server.ServerManager, predicted.Record.Server.Owner);
            Assert.AreEqual(hostPeer, predicted.Record.OwnerId);
            Run(5);
            Assert.IsTrue(clients[0].ClientManager.Spawned.ContainsKey(predicted.Record.ObjectId));

            StandaloneEntity remote = NewEntity(true);
            server.ServerManager.Spawn(remote, PeerOf(0));
            Run(5);
            server.ClientManager.TakeOwnership(remote);
            Assert.AreEqual(hostPeer, remote.Record.OwnerId);

            server.ServerManager.PredictedSpawnFilter = (peerId, entity) => false;
            var rejected = new List<INetworkEntity>();
            server.ClientManager.OnPredictedSpawnRejected += rejected.Add;
            StandaloneEntity refused = NewEntity(true);
            server.ClientManager.Spawn(refused);
            CollectionAssert.AreEqual(new[] { refused }, rejected);
            Assert.IsNull(refused.Record);
        }

        private static StandaloneEntity NewEntity(bool allows) =>
            new StandaloneEntity(PrefabId, new EntityBehaviour[] { new Item() }) { AllowPredictedSpawn = allows, AllowTakeOwnership = allows };

        private static Item ItemOf(INetworkEntity entity) => (Item)entity.EntityBehaviourList()[0];

        private ulong PeerOf(int client) => clients[client].ClientManager.LocalPeerId;

        private void Connect(int clientCount)
        {
            var log = new NetworkLog(logged.Add, warnings.Add);
            var files = new StandaloneBackendTest.MemorySceneFiles();
            server = StandaloneRuntime.Create(registry, new NetworkSettings { PredictedSpawnIds = predictedSpawnIds }, factory, serverPrefabs, new StandaloneBehaviours(), files, () => now, log);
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

        private sealed class ItemValue
        {
            public int Number { get; set; }
        }

        private sealed class Item : EntityBehaviour
        {
            public ItemValue Value { get; } = new ItemValue();

            public NetworkList<int> Tags { get; } = new NetworkList<int>();

            public List<string> Changes { get; } = new List<string>();

            public string StartedWith { get; private set; }

            public bool Stopped { get; private set; }

            public string Describe() => $"{Value.Number} [{string.Join(",", Tags)}]";

            public override void OnStartClient() => StartedWith = Describe();

            public override void OnStopClient() => Stopped = true;

            public override void OnOwnerChangedClient(ulong previousOwnerId) => Changes.Add($"owner from {previousOwnerId}");

            protected override void OnRegisterState(NetworkState state)
            {
                state.Use(ItemCodec.Instance, Value, previous => Changes.Add($"value {Value.Number}"));
                state.Use(0, Tags, (operation, index, oldItem, newItem) => Changes.Add(operation == NetworkListOperation.Reset ? "tags reset" : $"tag {newItem}"));
            }
        }

        private sealed class ItemCodec : IMessageCodec<ItemValue>
        {
            public static readonly ItemCodec Instance = new ItemCodec();

            private readonly byte[] buffer = new byte[sizeof(int)];

            public uint MessageId => 0x2000_0040;

            public ReadOnlyMemory<byte> Encode(ItemValue value)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value.Number);
                return buffer;
            }

            public void Decode(ReadOnlyMemory<byte> payload, ref ItemValue value)
            {
                value ??= new ItemValue();
                value.Number = BinaryPrimitives.ReadInt32LittleEndian(payload.Span);
            }
        }
    }
}
