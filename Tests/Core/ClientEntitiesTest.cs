using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ClientEntitiesTest
    {
        private const uint PrefabId = 0xA1;
        private const uint Fingerprint = 0xF1;

        [Test]
        public void TheClientCreatesARepresentationThroughItsBackendAndBindsIt()
        {
            var world = new World();
            var served = world.Served();
            world.Server.Spawn(served, 0);
            world.Run(10);

            Assert.AreEqual(1, world.Backend.Created.Count);
            FakeEntity created = world.Backend.Created[0];
            Assert.IsNotNull(created.Record);
            Assert.IsTrue(created.Record.OnClient);
            Assert.IsFalse(created.Record.OnServer);
            Assert.AreEqual(served.Record.ObjectId, created.Record.ObjectId);
            Assert.AreSame(created.Record, world.Client.Spawned[created.Record.ObjectId]);
            CollectionAssert.AreEqual(new[] { "client start client" }, world.ClientCalls);
        }

        [Test]
        public void TheRepresentationTablesOfBothSidesReturnTheBoundRepresentations()
        {
            var world = new World();
            var served = world.Served();
            world.Server.Spawn(served, 0);
            world.Run(10);
            FakeEntity created = world.Backend.Created[0];
            uint objectId = served.Record.ObjectId;

            Assert.AreSame(served, world.Server.Representations[objectId]);
            Assert.AreSame(created, world.Client.Representations[objectId]);
            Assert.IsTrue(world.Client.Representations.TryGetValue(objectId, out INetworkEntity found));
            Assert.AreSame(created, found);
            CollectionAssert.AreEqual(new INetworkEntity[] { created }, world.Client.Representations.Values);
            CollectionAssert.AreEqual(new[] { objectId }, world.Client.Representations.Keys);

            world.Client.ForgetDestroyed(created);

            Assert.AreEqual(0, world.Client.Representations.Count);
            Assert.IsFalse(world.Client.Representations.ContainsKey(objectId));
            Assert.AreEqual(1, world.Server.Representations.Count);
        }

        [Test]
        public void AServerDespawnStopsAndEndsTheClientRepresentation()
        {
            var world = new World();
            var served = world.Served();
            world.Server.Spawn(served, 0);
            world.Run(10);
            FakeEntity created = world.Backend.Created[0];

            world.Server.Despawn(served);
            world.Run(10);

            Assert.IsNull(created.Record);
            Assert.AreEqual(0, world.Client.Spawned.Count);
            CollectionAssert.AreEqual(new[] { "client start client", "client stop client" }, world.ClientCalls);
            CollectionAssert.AreEqual(new[] { created }, world.Backend.Ended);
        }

        [Test]
        public void AnUnknownPrefabStopsTheClientWithAMismatch()
        {
            var world = new World();
            world.Backend.KnownPrefab = false;
            var mismatches = new List<ObjectMismatchArgs>();
            world.ClientObjects.OnObjectMismatch += mismatches.Add;

            world.Server.Spawn(world.Served(), 0);
            world.Run(10);

            Assert.AreEqual(1, mismatches.Count);
            Assert.AreEqual(ObjectMismatchKind.UnknownPrefab, mismatches[0].Kind);
            Assert.AreEqual(0, world.Backend.Created.Count);
        }

        [Test]
        public void AnOwnerChangeReachesTheClientBehaviours()
        {
            var world = new World();
            var served = world.Served();
            world.Server.Spawn(served, 0);
            world.Run(10);
            FakeEntity created = world.Backend.Created[0];
            ulong localPeerId = world.ClientObjects.LocalPeerId;

            Assert.IsTrue(world.Server.ChangeOwner(served, localPeerId));
            world.Run(10);

            Assert.IsTrue(created.Record.IsOwner);
            Assert.AreEqual(localPeerId, created.Record.OwnerId);
            CollectionAssert.AreEqual(new[] { "client start client", "client owner was 0" }, world.ClientCalls);
        }

        [Test]
        public void ARepresentationDestroyedOnTheClientIsForgottenButTheRowStays()
        {
            var world = new World();
            world.Server.Spawn(world.Served(), 0);
            world.Run(10);
            FakeEntity created = world.Backend.Created[0];
            uint objectId = created.Record.ObjectId;

            Assert.IsTrue(world.Client.ForgetDestroyed(created));

            Assert.IsNull(created.Record);
            Assert.AreEqual(0, world.Client.Spawned.Count);
            Assert.IsTrue(world.ClientObjects.TryGet(objectId, out _));
            Assert.AreEqual(1, world.Warnings.Count);
            CollectionAssert.IsEmpty(world.Backend.Ended);
        }

        [Test]
        public void SpawningARootSpawnsItsActiveNestedObjectsWithItsOwnerAndTheClientPlacesThem()
        {
            var world = new World();
            world.Backend.NestedCount = 2;
            FakeEntity root = world.Served(new RecordingBehaviour("root", world.ServerCalls));
            FakeEntity active = world.Served(new RecordingBehaviour("active", world.ServerCalls));
            FakeEntity inactive = world.Served(new RecordingBehaviour("inactive", world.ServerCalls));
            world.ServerBackend.NestedParents[active] = (root, 0);
            world.ServerBackend.NestedParents[inactive] = (root, 1);
            world.ServerBackend.ActiveNested[root] = new List<INetworkEntity> { active };
            ulong peerId = world.ClientObjects.LocalPeerId;

            Assert.Throws<ArgumentException>(() => world.Server.Spawn(inactive, 0));

            world.Server.Spawn(root, peerId);
            world.Run(10);

            Assert.IsNotNull(active.Record);
            Assert.IsNull(inactive.Record);
            Assert.IsTrue(world.ServerObjects.TryGet(active.Record.ObjectId, out ObjectRow row));
            Assert.AreEqual(peerId, row.OwnerId);
            Assert.AreEqual(root.Record.ObjectId, row.ParentId);
            Assert.IsTrue(row.IsNested);
            Assert.AreEqual(1, world.Backend.Created.Count);
            Assert.AreEqual(1, world.Backend.Placed.Count);
            Assert.AreSame(world.Backend.Created[0], world.Backend.Placed[0].Parent);
            Assert.AreEqual(0, world.Backend.Placed[0].Index);
            Assert.IsTrue(world.Backend.Placed[0].Entity.Record.IsOwner);

            world.Server.Spawn(inactive, 0);
            world.Run(10);

            Assert.AreEqual(2, world.Backend.Placed.Count);
            Assert.AreEqual(1, world.Backend.Placed[1].Index);
            Assert.IsFalse(world.Backend.Placed[1].Entity.Record.IsOwner);
            Assert.AreEqual(1, world.Backend.Created.Count);
        }

        [Test]
        public void ANestedObjectDespawnsAloneOrWithItsRootAndAPlaceTheClientLacksIsRefused()
        {
            var world = new World();
            world.Backend.NestedCount = 1;
            FakeEntity root = world.Served(new RecordingBehaviour("root", world.ServerCalls));
            FakeEntity nested = world.Served(new RecordingBehaviour("nested", world.ServerCalls));
            world.ServerBackend.NestedParents[nested] = (root, 0);
            world.ServerBackend.ActiveNested[root] = new List<INetworkEntity> { nested };
            world.Server.Spawn(root, 0);
            world.Run(10);

            Assert.IsTrue(world.Server.Despawn(nested));
            world.Run(10);
            world.Server.Spawn(nested, 0);
            world.Run(10);
            world.Server.Despawn(root);
            world.Run(10);

            Assert.AreEqual(2, world.ServerBackend.EndedNested.Count);
            Assert.AreSame(nested, world.ServerBackend.EndedNested[0].Entity);
            Assert.IsTrue(world.ServerBackend.EndedNested[0].Alone);
            Assert.IsFalse(world.ServerBackend.EndedNested[1].Alone);
            CollectionAssert.AreEqual(new[] { "nested stop server", "nested stop server", "root stop server" }, world.ServerCalls);
            Assert.AreEqual(3, world.Backend.Ended.Count);
            Assert.AreSame(world.Backend.Placed[1].Entity, world.Backend.Ended[1]);
            Assert.AreSame(world.Backend.Created[0], world.Backend.Ended[2]);

            var mismatches = new List<ObjectMismatchArgs>();
            world.ClientObjects.OnObjectMismatch += mismatches.Add;
            world.Backend.NestedCount = 0;
            world.Server.Spawn(root, 0);
            world.Run(10);

            Assert.AreEqual(ObjectMismatchKind.InvalidSpawn, mismatches.Single().Kind);
            Assert.AreEqual(nested.Record.ObjectId, mismatches.Single().ObjectId);
        }

        [Test]
        public void SetParentParentsTheRepresentationsOnBothSides()
        {
            var world = new World();
            FakeEntity parent = world.Served();
            FakeEntity child = world.Served();
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(child, 0);
            world.Run(10);

            Assert.IsTrue(world.Server.SetParent(child, parent, false));
            world.Run(10);
            Assert.IsTrue(world.Server.SetParent(child, null, true));
            world.Run(10);

            Assert.AreSame(child, world.ServerBackend.Parents[0].Entity);
            Assert.AreSame(parent, world.ServerBackend.Parents[0].Parent);
            Assert.IsFalse(world.ServerBackend.Parents[0].WorldPositionStays);
            Assert.AreSame(child, world.ServerBackend.Parents[1].Entity);
            Assert.IsNull(world.ServerBackend.Parents[1].Parent);
            Assert.IsTrue(world.ServerBackend.Parents[1].WorldPositionStays);
            Assert.AreSame(world.Backend.Created[1], world.Backend.Parents[0].Entity);
            Assert.AreSame(world.Backend.Created[0], world.Backend.Parents[0].Parent);
            Assert.AreSame(world.Backend.Created[1], world.Backend.Parents[1].Entity);
            Assert.IsNull(world.Backend.Parents[1].Parent);
            Assert.AreEqual(2, world.Backend.Parents.Count);
        }

        [Test]
        public void SetParentRefusesAChildWithADynamicBodyAndObjectsNotSpawnedHere()
        {
            var world = new World();
            FakeEntity parent = world.Served();
            FakeEntity child = world.Served();
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(child, 0);
            world.ServerBackend.DynamicBody = entity => entity == child;

            Assert.Throws<InvalidOperationException>(() => world.Server.SetParent(child, parent, true));
            Assert.IsTrue(world.Server.SetParent(child, null, true));
            Assert.IsFalse(world.Server.SetParent(world.Served(), parent, true));
            Assert.Throws<ArgumentException>(() => world.Server.SetParent(parent, world.Served(), true));
            Assert.Throws<ArgumentNullException>(() => world.Server.SetParent(null, parent, true));
            Assert.AreEqual(0, world.ServerBackend.Parents.Count);
            Assert.IsTrue(world.ServerObjects.TryGet(child.Record.ObjectId, out ObjectRow row));
            Assert.AreEqual(0u, row.ParentId);
        }

        [Test]
        public void DespawningAParentStopsAndEndsItsChildrenFirstOnBothSides()
        {
            var world = new World();
            int created = 0;
            world.Backend.CreateBehaviour = () => new RecordingBehaviour(created++ == 0 ? "parent" : "child", world.ClientCalls);
            FakeEntity parent = world.Served(new RecordingBehaviour("parent", world.ServerCalls));
            FakeEntity child = world.Served(new RecordingBehaviour("child", world.ServerCalls));
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(child, 0);
            world.Server.SetParent(child, parent, true);
            world.Run(10);

            Assert.IsTrue(world.Server.Despawn(parent));
            world.Run(10);

            CollectionAssert.AreEqual(new[] { "child stop server", "parent stop server" }, world.ServerCalls);
            CollectionAssert.AreEqual(new[] { "parent start client", "child start client", "child stop client", "parent stop client" }, world.ClientCalls);
            Assert.IsNull(child.Record);
            Assert.AreEqual(0, world.ServerObjects.Count);
        }

        [Test]
        public void StoppingTheServerStopsChildrenBeforeTheirParentWhateverTheSpawnOrder()
        {
            var world = new World();
            FakeEntity child = world.Served(new RecordingBehaviour("child", world.ServerCalls));
            FakeEntity parent = world.Served(new RecordingBehaviour("parent", world.ServerCalls));
            FakeEntity other = world.Served(new RecordingBehaviour("other", world.ServerCalls));
            world.Server.Spawn(child, 0);
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(other, 0);
            world.Server.SetParent(child, parent, true);

            world.ServerSession.Stop();

            CollectionAssert.AreEqual(new[] { "other stop server", "child stop server", "parent stop server" }, world.ServerCalls);
            Assert.IsNull(child.Record);
            Assert.IsNull(parent.Record);
        }

        [Test]
        public void AParentChangeStopsPredictionFromItsTickAndASpawnUnderAParentIsParentedAfterCreate()
        {
            var world = new World();
            FakeEntity parent = world.Served();
            FakeEntity child = world.Served();
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(child, 0);
            world.Run(10);
            uint childId = child.Record.ObjectId;
            ulong peerId = world.ClientObjects.LocalPeerId;
            bool hidden = false;
            world.ServerObjects.Observes = (objectId, observer) => objectId != childId || !hidden;

            world.Server.SetParent(child, parent, true);
            world.Run(10);

            Assert.AreEqual(1u, world.Backend.Created[1].Record.ReconcileFrom);

            hidden = true;
            world.ServerObjects.RebuildObservers(childId);
            world.Run(10);
            hidden = false;
            world.ServerObjects.RebuildObservers(childId);
            world.Run(10);

            Assert.AreEqual(3, world.Backend.Created.Count);
            Assert.AreSame(world.Backend.Created[2], world.Backend.Parents[1].Entity);
            Assert.AreSame(world.Backend.Created[0], world.Backend.Parents[1].Parent);
            Assert.IsTrue(world.ServerObjects.IsObserver(childId, peerId));
        }

        internal sealed class World
        {
            public readonly List<string> ServerCalls = new List<string>();
            public readonly List<string> ClientCalls = new List<string>();
            public readonly List<string> Warnings = new List<string>();
            public readonly FakeClientBackend Backend;
            public readonly ServerSession ServerSession;
            public readonly ServerEntities Server;
            public readonly ClientSession ClientSession;
            public readonly ClientObjects ClientObjects;
            public readonly ClientEntities Client;
            public readonly MessageDispatcher ClientDispatcher;
            public readonly ServerObjects ServerObjects;
            public readonly FakeServerBackend ServerBackend = new FakeServerBackend();
            private TimeSpan now;

            public World(bool scenes = false)
            {
                var log = new NetworkLog(exception => throw exception, Warnings.Add);
                var serverDispatcher = new MessageDispatcher(TestObjects.Schema());
                ServerSession = new ServerSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), serverDispatcher, TestBundles.Protocol(TestObjects.Channels()));
                var serverObjects = new ServerObjects(ServerSession, TestObjects.Protocol(TestObjects.Channels()), objectId => Server.ReadSpawnData(objectId), scenes ? TestObjects.SceneProtocol(TestObjects.Channels()) : null);
                ServerObjects = serverObjects;
                var clock = new ServerClock(ServerSession, TestObjects.ClockProtocol());
                var inputs = new ServerInputs(ServerSession, serverObjects, TestObjects.InputProtocol(), clock);
                Server = new ServerEntities(this, ServerSession, serverObjects, inputs, serverDispatcher, TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), TestObjects.InputProtocol(), TestObjects.TransformProtocol(TestObjects.Channels()), new RpcMessageIds(), ServerBackend, log);
                var listener = new LoopbackListener(8);
                ServerSession.Start(listener);

                Backend = new FakeClientBackend(ClientCalls);
                ClientDispatcher = new MessageDispatcher(TestObjects.Schema());
                ClientSession = new ClientSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), ClientDispatcher, TestBundles.Protocol(TestObjects.Channels()));
                Client = new ClientEntities(this, ClientSession, ClientDispatcher, TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), TestObjects.TransformProtocol(TestObjects.Channels()), new RpcMessageIds(), null, Backend, log);
                ClientObjects = scenes
                    ? new ClientObjects(ClientSession, TestObjects.Protocol(TestObjects.Channels()), Client, TestObjects.SceneProtocol(TestObjects.Channels()), new InstantSceneHost())
                    : new ClientObjects(ClientSession, TestObjects.Protocol(TestObjects.Channels()), Client);
                Client.Attach(ClientObjects);
                ClientSession.Start(listener.Connect(), now);
                Run(20);
            }

            public FakeEntity Served() => Served(new RecordingBehaviour("server", ServerCalls));

            public FakeEntity Served(RecordingBehaviour behaviour) => new FakeEntity(PrefabId, behaviour);

            public void Run(int steps)
            {
                for (int step = 0; step < steps; step++)
                {
                    now += TimeSpan.FromMilliseconds(16);
                    ServerSession.Tick(now);
                    ClientSession.Tick(now);
                    ServerSession.Flush();
                    ClientSession.Flush();
                }
            }
        }

        private sealed class InstantSceneHost : ISceneHost
        {
            public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed)
            {
                loaded();
                return true;
            }

            public void Unload(NetworkScene scene, Action unloaded) => unloaded();
        }

        internal sealed class FakeServerBackend : IServerEntityBackend
        {
            public string NameOf(INetworkEntity entity) => "served";

            public void ValidateSpawn(INetworkEntity entity)
            {
            }

            public uint FingerprintOf(INetworkEntity entity, bool isSceneObject) => Fingerprint;

            public NetworkScene SceneOf(INetworkEntity entity) => default;

            public void MoveToScene(INetworkEntity entity, NetworkScene scene)
            {
            }

            public Func<INetworkEntity, bool> DynamicBody { get; set; }

            public List<(INetworkEntity Entity, INetworkEntity Parent, bool WorldPositionStays)> Parents { get; } = new List<(INetworkEntity, INetworkEntity, bool)>();

            public bool HasDynamicBody(INetworkEntity entity) => DynamicBody?.Invoke(entity) ?? false;

            public void SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays) => Parents.Add((entity, parent, worldPositionStays));

            public void PrepareSpawn(INetworkEntity entity)
            {
            }

            public void Activate(INetworkEntity entity)
            {
            }

            public void End(INetworkEntity entity, bool isSceneObject)
            {
            }

            public Dictionary<INetworkEntity, (INetworkEntity Parent, ushort Index)> NestedParents { get; } = new Dictionary<INetworkEntity, (INetworkEntity, ushort)>();

            public Dictionary<INetworkEntity, List<INetworkEntity>> ActiveNested { get; } = new Dictionary<INetworkEntity, List<INetworkEntity>>();

            public List<(INetworkEntity Entity, bool Alone)> EndedNested { get; } = new List<(INetworkEntity, bool)>();

            public INetworkEntity NestedParentOf(INetworkEntity entity, out ushort index)
            {
                if (NestedParents.TryGetValue(entity, out (INetworkEntity Parent, ushort Index) found))
                {
                    index = found.Index;
                    return found.Parent;
                }

                index = 0;
                return null;
            }

            public void CollectNestedToSpawn(INetworkEntity entity, List<INetworkEntity> nested)
            {
                if (ActiveNested.TryGetValue(entity, out List<INetworkEntity> found))
                {
                    nested.AddRange(found);
                }
            }

            public void EndNested(INetworkEntity entity, bool alone) => EndedNested.Add((entity, alone));

            public INetworkEntity CreatePredicted(uint prefabId, uint fingerprint, Vector3 position, Quaternion rotation, Vector3 scale, NetworkScene scene) => null;
        }

        internal sealed class FakeClientBackend : IClientEntityBackend
        {
            public readonly List<FakeEntity> Created = new List<FakeEntity>();
            public readonly List<FakeEntity> Ended = new List<FakeEntity>();
            private readonly List<string> calls;

            public FakeClientBackend(List<string> calls)
            {
                this.calls = calls;
            }

            public bool KnownPrefab { get; set; } = true;

            public Func<RecordingBehaviour> CreateBehaviour { get; set; }

            public SpawnResult CheckPrefab(in SpawnedObject spawned)
            {
                if (!KnownPrefab)
                {
                    return SpawnResult.UnknownPrefab;
                }

                return spawned.PrefabFingerprint == Fingerprint ? SpawnResult.Spawned : SpawnResult.IncompatiblePrefab;
            }

            public void PreparePredicted(INetworkEntity entity)
            {
            }

            public INetworkEntity Create(in SpawnedObject spawned)
            {
                var entity = new FakeEntity(spawned.PrefabId, CreateBehaviour?.Invoke() ?? new RecordingBehaviour("client", calls));
                Created.Add(entity);
                return entity;
            }

            public SpawnResult PlaceSceneObject(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
            {
                entity = null;
                return SpawnResult.UnknownSceneObject;
            }

            public int NestedCount { get; set; }

            public List<(FakeEntity Entity, INetworkEntity Parent, ushort Index)> Placed { get; } = new List<(FakeEntity, INetworkEntity, ushort)>();

            public SpawnResult PlaceNested(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
            {
                if (spawned.NestedIndex >= NestedCount)
                {
                    entity = null;
                    return SpawnResult.InvalidSpawn;
                }

                var placed = new FakeEntity(0, CreateBehaviour?.Invoke() ?? new RecordingBehaviour("nested", calls));
                Placed.Add((placed, parent, spawned.NestedIndex));
                entity = placed;
                return SpawnResult.Spawned;
            }

            public void End(INetworkEntity entity) => Ended.Add((FakeEntity)entity);

            public void MoveToScene(INetworkEntity entity, NetworkScene scene)
            {
            }

            public List<(INetworkEntity Entity, INetworkEntity Parent)> Parents { get; } = new List<(INetworkEntity, INetworkEntity)>();

            public void SetParent(INetworkEntity entity, INetworkEntity parent) => Parents.Add((entity, parent));

            public void HideOnHost(INetworkEntity entity)
            {
            }

            public void ShowOnHost(INetworkEntity entity)
            {
            }

            public void PrepareSceneObjects()
            {
            }
        }

        internal sealed class FakeEntity : INetworkEntity, IEntityBehaviours, IBehaviourLink, IRewindTargets, IEntityObserverRules
        {
            private readonly EntityBehaviour[] behaviours;

            public FakeEntity(uint prefabId, params EntityBehaviour[] behaviours)
            {
                PrefabId = prefabId;
                this.behaviours = behaviours;
                for (int index = 0; index < behaviours.Length; index++)
                {
                    ((RecordingBehaviour)behaviours[index]).AttachTo(this, index);
                }
            }

            public uint PrefabId { get; }

            public ulong SceneObjectId => 0;

            public bool DespawnWithOwner => true;

            public NetworkVisibility Visibility { get; set; } = NetworkVisibility.Rule;

            public IReadOnlyList<IObserverRule> ObserverRules { get; set; }

            public IReadOnlyList<EntityBehaviour> EntityBehaviours => behaviours;

            public bool LagCompensated { get; set; }

            public List<IRewindTarget> RewindTargets { get; } = new List<IRewindTarget>();

            public int RewindCollections { get; private set; }

            public void CollectRewindTargets(List<IRewindTarget> targets)
            {
                RewindCollections++;
                targets.AddRange(RewindTargets);
            }

            public EntityRecord Record { get; private set; }

            public Vector3 Position { get; set; }

            public Quaternion Rotation { get; set; } = Quaternion.Identity;

            public Vector3 Scale { get; set; } = Vector3.One;

            public int PositionReads { get; private set; }

            public Vector3 ReadWorldPosition()
            {
                PositionReads++;
                return Position;
            }

            public void ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale)
            {
                worldPosition = Position;
                worldRotation = Rotation;
                localScale = Scale;
            }

            public void Bind(EntityRecord record) => Record = record;

            public void Unbind(EntityRecord record)
            {
                if (Record == record)
                {
                    Record = null;
                }
            }

            INetworkEntity IBehaviourLink.Entity => this;

            bool IBehaviourLink.SpawnedOnServer => Record != null && Record.OnServer;

            bool IBehaviourLink.SpawnedOnClient => Record != null && Record.OnClient;

            bool IBehaviourLink.IsReplaying => false;

            RpcMessageIds IBehaviourLink.RpcIds(bool server) => throw new NotSupportedException();

            SendResult IBehaviourLink.SendToServer(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body) => throw new NotSupportedException();

            ulong IBehaviourLink.LocalClientPeerId => 0;

            int IBehaviourLink.SendToObservers(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options) => throw new NotSupportedException();

            SendResult IBehaviourLink.SendToObserver(ulong peerId, uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body) => throw new NotSupportedException();
        }

        internal class RecordingBehaviour : EntityBehaviour
        {
            private readonly string name;
            private readonly List<string> calls;

            public RecordingBehaviour(string name, List<string> calls)
            {
                this.name = name;
                this.calls = calls;
            }

            public void AttachTo(IBehaviourLink link, int index) => Attach(link, (byte)index);

            public override void OnStartClient() => calls.Add($"{name} start client");

            public override void OnStopClient() => calls.Add($"{name} stop client");

            public override void OnStopServer() => calls.Add($"{name} stop server");

            public override void OnOwnerChangedClient(ulong previousOwnerId) => calls.Add($"{name} owner was {previousOwnerId}");
        }
    }
}
