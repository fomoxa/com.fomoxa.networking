using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Objects
{
    internal sealed class ServerEntities
    {
        private static readonly Comparison<EntityRecord> BySpawnSequence = (first, second) => first.SpawnSequence.CompareTo(second.SpawnSequence);

        private readonly ServerSession session;
        private readonly MessageDispatcher dispatcher;
        private readonly MessageChannels channels;
        private readonly StateProtocol stateProtocol;
        private readonly InputProtocol inputProtocol;
        private readonly TransformProtocol transformProtocol;
        private readonly RpcMessageIds rpcIds;
        private readonly IServerEntityBackend backend;
        private readonly NetworkLog log;
        private readonly Dictionary<uint, EntityRecord> spawned = new Dictionary<uint, EntityRecord>();
        private readonly LinkedList<EntityRecord> spawnOrder = new LinkedList<EntityRecord>();
        private readonly LinkedList<EntityRecord> inputOrder = new LinkedList<EntityRecord>();
        private readonly LinkedList<EntityRecord> stateOrder = new LinkedList<EntityRecord>();
        private readonly List<AnimatorTimelinePlayer> timelines = new List<AnimatorTimelinePlayer>();
        private readonly List<AnimatorTimelinePlayer> advancingTimelines = new List<AnimatorTimelinePlayer>();
        private readonly LinkedList<EntityRecord> markedOrder = new LinkedList<EntityRecord>();
        private List<EntityRecord> queuedStates = new List<EntityRecord>();
        private List<EntityRecord> syncingStates = new List<EntityRecord>();
        private readonly LinkedList<EntityRecord> transformOrder = new LinkedList<EntityRecord>();
        private List<EntityRecord> queuedTransforms = new List<EntityRecord>();
        private List<EntityRecord> syncingTransforms = new List<EntityRecord>();
        private readonly List<INetworkEntity> moved = new List<INetworkEntity>();
        private long spawnSequence;
        private readonly HashSet<INetworkEntity> sceneObjects = new HashSet<INetworkEntity>();
        private readonly Dictionary<ulong, List<EntityRecord>> owned = new Dictionary<ulong, List<EntityRecord>>();
        private readonly Dictionary<uint, Type> rpcTypes = new Dictionary<uint, Type>();
        private readonly HashSet<uint> stateIds = new HashSet<uint>();
        private readonly StateDelta stateDelta = new StateDelta();
        private readonly ReconcileState reconcileState = new ReconcileState();
        private readonly List<EntityRecord> applying = new List<EntityRecord>();
        private readonly List<ReconcileSend> reconciling = new List<ReconcileSend>();
        private readonly List<ReadOnlyMemory<byte>> spawnStates = new List<ReadOnlyMemory<byte>>();
        private readonly List<ReadOnlyMemory<byte>> spawnCollections = new List<ReadOnlyMemory<byte>>();
        private readonly ByteSegments spawnCollectionBytes = new ByteSegments();
        private readonly CollectionContents spawnContents = new CollectionContents();
        private readonly CollectionChanges collectionChanges = new CollectionChanges();
        private CollectionResync collectionResync = new CollectionResync();
        private readonly Dictionary<ulong, AnchorPositions> anchors = new Dictionary<ulong, AnchorPositions>();
        private readonly List<ObserverAddedArgs> enteredObservers = new List<ObserverAddedArgs>();
        private readonly List<long> enteredVersions = new List<long>();
        private readonly List<EnteredBuffered> enteringBuffered = new List<EnteredBuffered>();
        private readonly Dictionary<uint, List<BufferedRpc>> bufferedRpcs = new Dictionary<uint, List<BufferedRpc>>();
        private long bufferedVersion;
        private readonly TransformFrames transformFrames;
        private readonly TransformSettle transformSettle = new TransformSettle();
        private readonly TransformAuthority transformAuthority = new TransformAuthority();
        private TransformFrame ownerFrame = new TransformFrame();
        private TransformSettle ownerSettle = new TransformSettle();
        private readonly List<OwnerStream> ownerStreams = new List<OwnerStream>();
        private readonly List<OwnerStream> pendingAuthority = new List<OwnerStream>();
        private readonly List<OwnerState> pendingStateAuthority = new List<OwnerState>();
        private readonly AnimatorAuthority animatorAuthority = new AnimatorAuthority();
        private StateDelta ownerStateDelta = new StateDelta();
        private readonly List<PhysicsBody> collectedBodies = new List<PhysicsBody>();
        private readonly List<PhysicsBody2D> collectedBodies2D = new List<PhysicsBody2D>();
        private int anchorGeneration = 1;
        private uint predictedObjectId;
        private CollectionContents predictedContents = new CollectionContents();
        private readonly List<INetworkEntity> predictedNested = new List<INetworkEntity>();
        private uint sentReconcileTick;
        private readonly List<TransformSlot> heldSlots = new List<TransformSlot>();
        private static readonly List<EntityRecord> NoRecords = new List<EntityRecord>();

        public ServerEntities(
            object owner,
            ServerSession session,
            ServerObjects objects,
            ServerInputs inputs,
            MessageDispatcher dispatcher,
            MessageChannels channels,
            StateProtocol stateProtocol,
            InputProtocol inputProtocol,
            TransformProtocol transformProtocol,
            RpcMessageIds rpcIds,
            IServerEntityBackend backend,
            NetworkLog log)
        {
            Owner = owner;
            this.session = session;
            Objects = objects;
            Inputs = inputs;
            this.dispatcher = dispatcher;
            this.channels = channels;
            this.stateProtocol = stateProtocol;
            this.inputProtocol = inputProtocol;
            this.transformProtocol = transformProtocol;
            this.rpcIds = rpcIds;
            this.backend = backend;
            this.log = log;
            Representations = new RepresentationTable(spawned);
            RewindHistory = new ServerRewind(session, objects, spawned);
            Observers = new ObserverContext(this);
            Groups = new ObserverGroups(this);
            dispatcher.RegisterObject(stateProtocol.ResyncCodec.MessageId, Resync);
            dispatcher.RegisterObject(stateProtocol.Collections.ResyncCodec.MessageId, ResyncCollection);
            dispatcher.RegisterObject(stateProtocol.AnimatorCodec.MessageId, ReceiveOwnerState);
            dispatcher.RegisterObject(stateProtocol.DeltaCodec.MessageId, ReceiveOwnerStateDelta);
            transformFrames = new TransformFrames(transformProtocol.FrameCodec, session.FrameBudgetOf, SendFrame);
            dispatcher.Register(transformProtocol.FrameCodec.MessageId, ReceiveOwnerFrame);
            dispatcher.RegisterObject(transformProtocol.SettleCodec.MessageId, ReceiveOwnerSettle);
            objects.Observes = DecideObserver;
            objects.CollectCandidates = CollectCandidates;
            objects.RebuildsPeriodically = RebuildsPeriodically;
            objects.OnOwnerChanged += RaiseOwnerChanged;
            objects.DespawnWithOwner = objectId => !spawned.TryGetValue(objectId, out EntityRecord record) || record.Representation.DespawnWithOwner;
            objects.Despawner = DespawnForLeavingOwner;
            objects.OnObserverAdded += RememberEntered;
            objects.HidesStateFromOthers = HidesStateFromOthers;
            objects.PredictedSpawnRequested = AcceptPredictedSpawn;
            objects.OwnershipRequested = AcceptOwnershipRequest;
            session.OnRemoteConnectionState += ForgetLeavingPeer;
            session.OnServerConnectionState += DespawnAllWhenStopped;
        }

        public event Action<EntityRecord> OnSpawned;

        public event Action<EntityRecord> OnUnspawning;

        public event Action<ServerRpcRejectedArgs> OnServerRpcRejected;

        public Func<ulong, INetworkEntity, bool> PredictedSpawnFilter { get; set; }

        public Func<ulong, INetworkEntity, bool> OwnershipRequestFilter { get; set; }

        public object Owner { get; }

        public ServerObjects Objects { get; }

        public ServerRewind RewindHistory { get; }

        public ServerInputs Inputs { get; }

        public InputRules InputRules { get; set; } = new InputRules();

        public IObserverRule ObserverRule { get; set; }

        public ObserverContext Observers { get; }

        public ObserverGroups Groups { get; }

        public IReadOnlyDictionary<uint, EntityRecord> Spawned => spawned;

        public IReadOnlyDictionary<uint, INetworkEntity> Representations { get; }

        public LinkedList<EntityRecord> InSpawnOrder => spawnOrder;

        public EntityRecord Spawning { get; private set; }

        public bool TryGet(uint objectId, out EntityRecord record) => spawned.TryGetValue(objectId, out record);

        public List<EntityRecord> OwnedBy(ulong peerId) =>
            owned.TryGetValue(peerId, out List<EntityRecord> records) ? records : NoRecords;

        public bool IsSceneObject(INetworkEntity entity) => sceneObjects.Contains(entity);

        public void ResetSceneObjects() => sceneObjects.Clear();

        public void ForgetSceneObjects(Predicate<INetworkEntity> match) => sceneObjects.RemoveWhere(match);

        public void SpawnSceneObjects(IReadOnlyList<INetworkEntity> found)
        {
            foreach (INetworkEntity sceneObject in found)
            {
                if (sceneObject.Record == null)
                {
                    sceneObjects.Add(sceneObject);
                }
            }

            foreach (INetworkEntity sceneObject in ParentsFirst(found))
            {
                if (sceneObject.Record != null || !sceneObjects.Contains(sceneObject))
                {
                    continue;
                }

                try
                {
                    Spawn(sceneObject, 0);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }
            }
        }

        public void Spawn(INetworkEntity entity, ulong ownerId)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            if (session.State != ServerState.Started)
            {
                throw new InvalidOperationException("the server is not started");
            }

            if (entity.Record != null)
            {
                throw new ArgumentException($"{backend.NameOf(entity)} is already spawned", nameof(entity));
            }

            backend.ValidateSpawn(entity);
            bool isSceneObject = sceneObjects.Contains(entity);
            INetworkEntity nestedParent = backend.NestedParentOf(entity, out ushort nestedIndex);
            EntityRecord parentRecord = null;
            if (nestedParent != null)
            {
                parentRecord = nestedParent.Record;
                if (parentRecord == null || parentRecord.Server != this)
                {
                    throw new ArgumentException($"{backend.NameOf(entity)} is nested under {backend.NameOf(nestedParent)}, which is not spawned on this server; spawn the parent first", nameof(entity));
                }
            }

            bool isNested = nestedParent != null && !isSceneObject;
            uint fingerprint = isNested ? 0 : backend.FingerprintOf(entity, isSceneObject);
            backend.PrepareSpawn(entity);
            var record = new EntityRecord(entity, fingerprint);
            IReadOnlyList<EntityBehaviour> behaviours = entity.EntityBehaviourList();
            bool comparesState = false;
            foreach (EntityBehaviour behaviour in behaviours)
            {
                behaviour.Register(rpcIds, channels, stateProtocol, InputRules);
                record.HasInput |= behaviour.InputSlot != null;
                if (behaviour.StateSlot != null)
                {
                    behaviour.StateSlot.Record = record;
                    behaviour.StateSlot.UnmarkedSince = null;
                    behaviour.StateSlot.MarkWarned = false;
                    comparesState |= !behaviour.StateSlot.OnlyWhenDirty;
                    record.HasMarkedState |= behaviour.StateSlot.OnlyWhenDirty;
                }

                bool hasState = behaviour.StateSlot != null || behaviour.Collections.Count > 0;
                record.HasOwnerOnlyState |= hasState && behaviour.StateReaders == StateReaders.Owner;
                record.HasPacedState |= hasState && behaviour.StateSendInterval > 1;

                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    slot.Record = record;
                    slot.ClearPending();
                }
            }

            CaptureTransforms(record, behaviours);
            CheckOwnerAuthority(record, behaviours);

            RouteRpcs(behaviours);
            RouteStates(behaviours);
            CaptureStates(behaviours, true);
            NetworkScene scene = backend.SceneOf(entity);
            uint objectId;
            anchorGeneration++;
            record.GroupIds = Groups.GroupIdsOf(entity);
            Spawning = record;
            try
            {
                if (isSceneObject)
                {
                    objectId = Objects.SpawnScene(entity.SceneObjectId, ownerId, scene, parentRecord?.ObjectId ?? 0);
                }
                else if (isNested)
                {
                    objectId = Objects.SpawnNested(parentRecord.ObjectId, nestedIndex, ownerId);
                }
                else if (predictedObjectId != 0)
                {
                    objectId = Objects.SpawnPredicted(predictedObjectId, entity.PrefabId, ownerId, scene);
                }
                else
                {
                    objectId = Objects.Spawn(entity.PrefabId, ownerId, scene);
                }
            }
            finally
            {
                Spawning = null;
            }

            if (isSceneObject || nestedParent != null)
            {
                backend.Activate(entity);
            }

            record.ServerParent = parentRecord;
            record.Nested = nestedParent != null;
            record.ObjectId = objectId;
            record.Server = this;
            entity.Bind(record);
            spawned.Add(objectId, record);
            record.SpawnOrderNode = spawnOrder.AddLast(record);
            record.SpawnSequence = ++spawnSequence;
            if (comparesState)
            {
                record.StateOrderNode = stateOrder.AddLast(record);
            }

            if (record.HasMarkedState)
            {
                record.MarkedOrderNode = markedOrder.AddLast(record);
            }

            QueueSpawnedTransforms(record);
            if (ownerId != 0)
            {
                StartOwnerStreams(record);
                StartOwnerStates(record, ownerId);
            }

            if (record.HasInput)
            {
                record.InputOrderNode = inputOrder.AddLast(record);
            }

            bool firstOwned = AddOwned(ownerId, record);
            try
            {
                foreach (EntityBehaviour behaviour in behaviours)
                {
                    behaviour.OnStartServer();
                }
            }
            finally
            {
                OnSpawned?.Invoke(record);
                if (firstOwned)
                {
                    RebuildForFirstAnchor(ownerId);
                }
            }

            var nested = new List<INetworkEntity>();
            backend.CollectNestedToSpawn(entity, nested);
            foreach (INetworkEntity child in nested)
            {
                if (child.Record == null)
                {
                    Spawn(child, ownerId);
                }
            }
        }

        internal bool AllowsPredictedSpawn(INetworkEntity entity) => entity is IEntityPrediction prediction && prediction.AllowPredictedSpawn;

        internal bool AllowsTakeOwnership(INetworkEntity entity) => entity is IEntityPrediction prediction && prediction.AllowTakeOwnership;

        internal string NameOf(INetworkEntity entity) => backend.NameOf(entity);

        internal void CheckPredictedSpawn(INetworkEntity entity, out uint fingerprint, out NetworkScene scene)
        {
            if (!AllowsPredictedSpawn(entity))
            {
                throw new InvalidOperationException($"{backend.NameOf(entity)} does not allow predicted spawns; turn on AllowPredictedSpawn on its prefab");
            }

            if (entity.PrefabId == 0 || entity.SceneObjectId != 0 || IsSceneObject(entity))
            {
                throw new InvalidOperationException($"{backend.NameOf(entity)} is an object of a scene; a client spawns only prefab instances");
            }

            if (backend.NestedParentOf(entity, out _) != null)
            {
                throw new InvalidOperationException($"{backend.NameOf(entity)} is nested in another network object; a client spawns only root objects");
            }

            predictedNested.Clear();
            backend.CollectNestedToSpawn(entity, predictedNested);
            bool hasNested = predictedNested.Count > 0;
            predictedNested.Clear();
            if (hasNested)
            {
                throw new InvalidOperationException($"{backend.NameOf(entity)} has nested network objects; a client spawns only objects without nested network objects");
            }

            backend.ValidateSpawn(entity);
            fingerprint = backend.FingerprintOf(entity, false);
            scene = backend.SceneOf(entity);
        }

        internal bool SpawnPredictedOnHost(INetworkEntity entity, ulong peerId)
        {
            CheckPredictedSpawn(entity, out _, out _);
            if (PredictedSpawnFilter != null && !PredictedSpawnFilter(peerId, entity))
            {
                backend.End(entity, false);
                return false;
            }

            Spawn(entity, peerId);
            return true;
        }

        internal bool TakeOwnershipOnHost(INetworkEntity entity, ulong peerId) => AcceptOwnershipRequest(peerId, entity.Record.ObjectId);

        private bool AcceptPredictedSpawn(ulong peerId, ObjectSpawn request, bool granted)
        {
            uint objectId = request.ObjectId;
            if (!granted)
            {
                log.Warning($"Fomoxa rejected a predicted spawn of object {objectId} from peer {peerId}: the id is not kept for that peer");
                return false;
            }

            var scene = new NetworkScene(request.Scene);
            if (request.PrefabId == 0 || !SpawnTransform.TryUnpack(request.Mask, request.Values, out Vector3 position, out Quaternion rotation, out Vector3 scale) || !Objects.PeerHasScene(scene, peerId))
            {
                log.Warning($"Fomoxa rejected a predicted spawn of object {objectId} from peer {peerId}: the spawn is not valid");
                return false;
            }

            INetworkEntity entity = backend.CreatePredicted(request.PrefabId, request.PrefabFingerprint, position, rotation, scale, scene);
            if (entity == null)
            {
                log.Warning($"Fomoxa rejected a predicted spawn of object {objectId} from peer {peerId}: prefab 0x{request.PrefabId:X8} with fingerprint 0x{request.PrefabFingerprint:X8} is not registered");
                return false;
            }

            predictedNested.Clear();
            backend.CollectNestedToSpawn(entity, predictedNested);
            if (!AllowsPredictedSpawn(entity) || predictedNested.Count > 0)
            {
                log.Warning($"Fomoxa rejected a predicted spawn of object {objectId} from peer {peerId}: {backend.NameOf(entity)} does not allow predicted spawns");
                backend.End(entity, false);
                return false;
            }

            IReadOnlyList<EntityBehaviour> behaviours = entity.EntityBehaviourList();
            foreach (EntityBehaviour behaviour in behaviours)
            {
                behaviour.Register(rpcIds, channels, stateProtocol, InputRules);
            }

            if (!TryApplyPredictedCollections(behaviours, request.Collections) || !ClientEntities.TryApplyStates(behaviours, request.States, false))
            {
                log.Warning($"Fomoxa rejected a predicted spawn of object {objectId} from peer {peerId}: its states do not match {backend.NameOf(entity)}");
                backend.End(entity, false);
                return false;
            }

            foreach (EntityBehaviour behaviour in behaviours)
            {
                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    slot.Commit(false, false);
                }
            }

            bool approved;
            try
            {
                approved = PredictedSpawnFilter == null || PredictedSpawnFilter(peerId, entity);
            }
            catch
            {
                backend.End(entity, false);
                throw;
            }

            if (!approved)
            {
                backend.End(entity, false);
                return false;
            }

            predictedObjectId = objectId;
            try
            {
                Spawn(entity, peerId);
            }
            finally
            {
                predictedObjectId = 0;
            }

            return true;
        }

        private bool TryApplyPredictedCollections(IReadOnlyList<EntityBehaviour> behaviours, IReadOnlyList<ReadOnlyMemory<byte>> collections)
        {
            if (collections.Count != behaviours.Count)
            {
                return false;
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                IReadOnlyList<CollectionSlot> slots = behaviours[index].Collections;
                if (slots.Count == 0 || collections[index].IsEmpty)
                {
                    if (slots.Count != 0 || !collections[index].IsEmpty)
                    {
                        return false;
                    }

                    continue;
                }

                try
                {
                    stateProtocol.Collections.ContentsCodec.Decode(collections[index], ref predictedContents);
                    if (predictedContents.Collections.Count != slots.Count)
                    {
                        return false;
                    }

                    for (int at = 0; at < slots.Count; at++)
                    {
                        slots[at].Stage(predictedContents.Collections[at]);
                    }
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            return true;
        }

        private bool AcceptOwnershipRequest(ulong peerId, uint objectId)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                log.Warning($"Fomoxa rejected an ownership request for object {objectId} from peer {peerId}: the object is not spawned");
                return false;
            }

            if (!AllowsTakeOwnership(record.Representation))
            {
                log.Warning($"Fomoxa rejected an ownership request for object {objectId} from peer {peerId}: {backend.NameOf(record.Representation)} does not allow taking ownership");
                return false;
            }

            if (!Objects.IsObserver(objectId, peerId))
            {
                log.Warning($"Fomoxa rejected an ownership request for object {objectId} from peer {peerId}: the peer does not observe the object");
                return false;
            }

            if (record.OwnerId == peerId)
            {
                return true;
            }

            if (OwnershipRequestFilter != null && !OwnershipRequestFilter(peerId, record.Representation))
            {
                return false;
            }

            return ChangeOwner(record.Representation, peerId);
        }

        private List<INetworkEntity> ParentsFirst(IReadOnlyList<INetworkEntity> found)
        {
            var depths = new List<(int Depth, int Index)>(found.Count);
            for (int index = 0; index < found.Count; index++)
            {
                int depth = 0;
                INetworkEntity current = found[index];
                while (depth <= found.Count && (current = backend.NestedParentOf(current, out ushort _)) != null)
                {
                    depth++;
                }

                depths.Add((depth, index));
            }

            depths.Sort((first, second) => first.Depth != second.Depth ? first.Depth.CompareTo(second.Depth) : first.Index.CompareTo(second.Index));
            var ordered = new List<INetworkEntity>(found.Count);
            foreach ((int _, int index) in depths)
            {
                ordered.Add(found[index]);
            }

            return ordered;
        }

        public bool Despawn(INetworkEntity entity)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            return Unspawn(entity.Record, true, true);
        }

        public void DespawnDestroyed(INetworkEntity entity)
        {
            Unspawn(entity.Record, false, true);
            sceneObjects.Remove(entity);
        }

        public bool ChangeOwner(INetworkEntity entity, ulong ownerId)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            EntityRecord record = entity.Record;
            if (record == null || record.Server != this)
            {
                return false;
            }

            anchorGeneration++;
            ulong previousOwnerId = record.OwnerId;
            if (!Objects.ChangeOwner(record.ObjectId, ownerId))
            {
                return false;
            }

            if (previousOwnerId != ownerId && owned.TryGetValue(ownerId, out List<EntityRecord> records) && records.Count == 1)
            {
                RebuildForFirstAnchor(ownerId);
            }

            return true;
        }

        public bool MoveToScene(INetworkEntity entity, NetworkScene scene)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            EntityRecord record = entity.Record;
            if (record == null || record.Server != this || !Objects.CanMoveToScene(record.ObjectId, scene, out NetworkScene previousScene))
            {
                return false;
            }

            if (previousScene == scene)
            {
                return true;
            }

            var tree = new List<EntityRecord>();
            AddTree(record, tree);
            heldSlots.Clear();
            foreach (EntityRecord member in tree)
            {
                ReleaseHeldBodies(member.Representation.EntityBehaviourList());
            }

            try
            {
                MoveTree(tree, scene);
                anchorGeneration++;
                try
                {
                    Objects.MoveToScene(record.ObjectId, scene, sentReconcileTick + 1);
                }
                catch
                {
                    MoveTree(tree, previousScene);
                    throw;
                }
            }
            finally
            {
                HoldReleasedBodies();
            }

            foreach (EntityRecord member in tree)
            {
                foreach (EntityBehaviour behaviour in member.Representation.EntityBehaviourList())
                {
                    behaviour.OnSceneChangedServer(previousScene, scene);
                }
            }

            return true;
        }

        public bool SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            EntityRecord record = entity.Record;
            if (record == null || record.Server != this)
            {
                return false;
            }

            uint parentId = 0;
            EntityRecord parentRecord = null;
            if (parent != null)
            {
                parentRecord = parent.Record;
                if (parentRecord == null || parentRecord.Server != this)
                {
                    throw new ArgumentException($"{backend.NameOf(parent)} is not spawned on this server", nameof(parent));
                }

                parentId = parentRecord.ObjectId;
            }

            if (!Objects.CanSetParent(record.ObjectId, parentId, out uint previousParentId))
            {
                return false;
            }

            if (previousParentId == parentId)
            {
                return true;
            }

            if (parentId != 0 && backend.HasDynamicBody(entity))
            {
                throw new InvalidOperationException($"{backend.NameOf(entity)} has a dynamic body; make its bodies kinematic before giving it a parent");
            }

            INetworkEntity previousParent = previousParentId != 0 && spawned.TryGetValue(previousParentId, out EntityRecord previousRecord) ? previousRecord.Representation : null;
            backend.SetParent(entity, parent, worldPositionStays);
            anchorGeneration++;
            try
            {
                Objects.SetParent(record.ObjectId, parentId, sentReconcileTick + 1);
            }
            catch
            {
                backend.SetParent(entity, previousParent, worldPositionStays);
                throw;
            }

            record.ServerParent = parentRecord;

            foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
            {
                behaviour.TransformSlot?.Sync.Teleport();
            }

            return true;
        }

        private void AddTree(EntityRecord record, List<EntityRecord> tree)
        {
            tree.Add(record);
            foreach (uint childId in Objects.ChildrenOf(record.ObjectId))
            {
                if (spawned.TryGetValue(childId, out EntityRecord child))
                {
                    AddTree(child, tree);
                }
            }
        }

        private void MoveTree(List<EntityRecord> tree, NetworkScene scene)
        {
            foreach (EntityRecord member in tree)
            {
                backend.MoveToScene(member.Representation, scene);
            }
        }

        private void ReleaseHeldBodies(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                TransformSlot slot = behaviour.TransformSlot;
                if (slot != null && (slot.Sync.KinematicBodies.Count > 0 || slot.Sync.KinematicBodies2D.Count > 0))
                {
                    RestoreKinds(slot.Sync);
                    heldSlots.Add(slot);
                }
            }
        }

        private void HoldReleasedBodies()
        {
            foreach (TransformSlot slot in heldSlots)
            {
                MakeKinematic(slot);
            }

            heldSlots.Clear();
        }

        public bool IsObserver(INetworkEntity entity, ulong peerId)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            EntityRecord record = entity.Record;
            return record != null && record.Server == this && Objects.IsObserver(record.ObjectId, peerId);
        }

        public bool RebuildObservers(INetworkEntity entity)
        {
            if (entity == null)
            {
                throw new ArgumentNullException(nameof(entity));
            }

            anchorGeneration++;
            EntityRecord record = entity.Record;
            return record != null && record.Server == this && Objects.RebuildObservers(record.ObjectId);
        }

        public void RebuildObserversOfPeer(ulong peerId)
        {
            anchorGeneration++;
            Objects.RebuildObserversOfPeer(peerId);
        }

        public void RebuildObservers()
        {
            anchorGeneration++;
            Objects.RebuildObservers();
        }

        public void RebuildObserversRound()
        {
            anchorGeneration++;
            Objects.RebuildObserversRound();
        }

        public void NextAnchorRound() => anchorGeneration++;

        public IReadOnlyList<Vector3> AnchorsOf(ulong peerId)
        {
            List<EntityRecord> records = OwnedBy(peerId);
            if (records.Count == 0)
            {
                return Array.Empty<Vector3>();
            }

            if (!anchors.TryGetValue(peerId, out AnchorPositions cached))
            {
                cached = new AnchorPositions();
                anchors.Add(peerId, cached);
            }

            if (cached.Generation != anchorGeneration)
            {
                cached.Generation = anchorGeneration;
                cached.Positions.Clear();
                foreach (EntityRecord record in records)
                {
                    cached.Positions.Add(record.Representation.ReadWorldPosition());
                }
            }

            return cached.Positions;
        }

        public SpawnData ReadSpawnData(uint objectId)
        {
            EntityRecord record = Spawning;
            if (record == null && !spawned.TryGetValue(objectId, out record))
            {
                throw new InvalidOperationException($"object {objectId} has no representation on the server");
            }

            INetworkEntity entity = record.Representation;
            spawnStates.Clear();
            IReadOnlyList<EntityBehaviour> behaviours = entity.EntityBehaviourList();
            if (record.StatesStale)
            {
                CaptureStates(behaviours, false);
                record.StatesStale = false;
            }

            bool showsOwnerState = Objects.SpawnShowsOwnerState;
            for (int index = 0; index < behaviours.Count; index++)
            {
                bool hidden = !showsOwnerState && behaviours[index].StateReaders == StateReaders.Owner;
                spawnStates.Add(hidden ? ReadOnlyMemory<byte>.Empty : behaviours[index].StateSlot?.Sent ?? ReadOnlyMemory<byte>.Empty);
            }

            WriteSpawnCollections(behaviours, showsOwnerState);
            entity.ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale);
            return new SpawnData(record.Fingerprint, worldPosition, worldRotation, localScale, spawnStates, spawnCollections);
        }

        public void SyncTransforms(uint tick)
        {
            transformFrames.Begin(tick);
            for (int enteredIndex = 0; enteredIndex < enteredObservers.Count; enteredIndex++)
            {
                ObserverAddedArgs entered = enteredObservers[enteredIndex];
                if (!spawned.TryGetValue(entered.ObjectId, out EntityRecord enteredRecord) || !Objects.IsObserver(entered.ObjectId, entered.PeerId))
                {
                    continue;
                }

                if (bufferedRpcs.ContainsKey(entered.ObjectId))
                {
                    enteringBuffered.Add(new EnteredBuffered(entered.ObjectId, entered.PeerId, enteredVersions[enteredIndex]));
                }

                IReadOnlyList<EntityBehaviour> enteredBehaviours = enteredRecord.Representation.EntityBehaviourList();
                bool ownerEntered = Objects.TryGet(entered.ObjectId, out ObjectRow enteredRow) && enteredRow.OwnerId == entered.PeerId;
                for (int index = 0; index < enteredBehaviours.Count; index++)
                {
                    TransformSlot slot = enteredBehaviours[index].TransformSlot;
                    if (slot != null && ownerEntered && slot.Sync.OwnerDriven)
                    {
                        QueueAuthority(enteredRecord, slot);
                    }

                    StateSlot state = enteredBehaviours[index].StateSlot;
                    if (state != null && ownerEntered && state.OwnerDriven)
                    {
                        QueueStateAuthority(enteredRecord, state, (byte)index);
                    }

                    if (slot != null && slot.Sync.SettlePending)
                    {
                        slot.Sync.SettleToOwner |= ownerEntered;
                        QueueTransform(enteredRecord);
                    }
                    else if (slot != null)
                    {
                        slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
                        if (enteredRecord.TransformsStale)
                        {
                            slot.Sync.MarkSettled(position, rotation, scale);
                        }

                        ReadOnlySpan<byte> settle = EncodeSettle(slot.Sync, tick, slot.Sync.SelectedMask, position, rotation, scale);
                        session.SendToObject(entered.PeerId, transformProtocol.SettleCodec.MessageId, enteredRecord.ObjectId, (byte)index, settle);
                    }
                }
            }

            enteredObservers.Clear();
            enteredVersions.Clear();
            (queuedTransforms, syncingTransforms) = (syncingTransforms, queuedTransforms);
            if (syncingTransforms.Count > 1)
            {
                syncingTransforms.Sort(BySpawnSequence);
            }

            LinkedListNode<EntityRecord> node = transformOrder.First;
            int queued = 0;
            while (node != null || queued < syncingTransforms.Count)
            {
                EntityRecord record;
                if (queued < syncingTransforms.Count && (node == null || syncingTransforms[queued].SpawnSequence < node.Value.SpawnSequence))
                {
                    record = syncingTransforms[queued++];
                    record.TransformQueued = false;
                    if (record.Server != this)
                    {
                        continue;
                    }
                }
                else
                {
                    record = node.Value;
                    node = node.Next;
                }

                SyncTransform(record, tick);
            }

            syncingTransforms.Clear();
            transformFrames.Flush();
            SendBufferedRpcs();
            SendPendingAuthority();
            SendPendingStateAuthority();
        }

        public IPhysicsMotion Motion { get; set; }

        public void CollectMotion(IPhysicsMotion motion)
        {
            moved.Clear();
            motion.CollectMoved(moved);
            foreach (INetworkEntity entity in moved)
            {
                EntityRecord record = entity.Record;
                if (record != null && record.Server == this)
                {
                    SignalTransform(record);
                }
            }

            moved.Clear();
        }

        internal void SignalTransform(EntityRecord record)
        {
            record.TransformSignaled = true;
            QueueTransform(record);
        }

        private void QueueTransform(EntityRecord record)
        {
            if (record.TransformQueued || record.TransformOrderNode != null)
            {
                return;
            }

            record.TransformQueued = true;
            queuedTransforms.Add(record);
        }

        private void SyncTransform(EntityRecord record, uint tick)
        {
            bool signaled = record.TransformSignaled;
            record.TransformSignaled = false;
            if (Objects.ObserversOf(record.ObjectId).Count == 0)
            {
                record.TransformsStale = true;
                return;
            }

            record.TransformsStale = false;
            ulong ownerId = Objects.TryGet(record.ObjectId, out ObjectRow row) ? row.OwnerId : 0;
            bool polled = false;
            bool moving = false;
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                TransformSlot slot = behaviours[index].TransformSlot;
                if (slot == null)
                {
                    continue;
                }

                TransformSync sync = slot.Sync;
                if (slot.Tracked && !signaled && !sync.Moving && !sync.SettlePending)
                {
                    continue;
                }

                slot.Tracked = Follows(record, slot);
                slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
                ulong forwardExcept = sync.OwnerDriven ? ownerId : 0;
                if (sync.SettlePending)
                {
                    ulong settleExcept = sync.SettleToOwner ? 0 : forwardExcept;
                    sync.SettlePending = false;
                    sync.SettleToOwner = false;
                    sync.MarkSettled(position, rotation, scale);
                    Objects.SendToObservers(transformProtocol.SettleCodec.MessageId, record.ObjectId, (byte)index, EncodeSettle(sync, tick, sync.SelectedMask, position, rotation, scale), settleExcept);
                }
                else
                {
                    TransformSend send = sync.Sample(tick, position, rotation, scale, out byte mask, out byte positionAxes);
                    if (send == TransformSend.Update)
                    {
                        transformFrames.SetItem(record.ObjectId, (byte)index, sync.Generation, mask, positionAxes, position, rotation, scale);
                        AddToObserverFrames(record.ObjectId, forwardExcept);
                    }
                    else if (send == TransformSend.Settle)
                    {
                        Objects.SendToObservers(transformProtocol.SettleCodec.MessageId, record.ObjectId, (byte)index, EncodeSettle(sync, tick, mask, position, rotation, scale), forwardExcept);
                    }
                }

                polled |= !slot.Tracked;
                moving |= slot.Tracked && sync.Moving;
            }

            PlaceInTransformOrder(record, polled);
            if (moving && !polled)
            {
                QueueTransform(record);
            }
        }

        public int SendRpcToObservers(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options, ulong localClientPeerId)
        {
            if (options == RpcOptions.None)
            {
                return Objects.SendToObservers(messageId, objectId, behaviourIndex, body);
            }

            ulong ownerId = (options & RpcOptions.ExcludeOwner) != 0 && Objects.TryGet(objectId, out ObjectRow row) ? row.OwnerId : 0;
            ulong localId = (options & RpcOptions.RunLocally) != 0 ? localClientPeerId : 0;
            if ((options & RpcOptions.BufferLast) != 0 && (spawned.ContainsKey(objectId) || Spawning?.ObjectId == objectId))
            {
                Buffer(objectId, behaviourIndex, messageId, body, options, localId);
            }

            return Objects.SendToObservers(messageId, objectId, behaviourIndex, body, ownerId, localId);
        }

        private void Buffer(uint objectId, byte behaviourIndex, uint messageId, ReadOnlySpan<byte> body, RpcOptions options, ulong localClientPeerId)
        {
            if (!bufferedRpcs.TryGetValue(objectId, out List<BufferedRpc> buffered))
            {
                buffered = new List<BufferedRpc>();
                bufferedRpcs.Add(objectId, buffered);
            }

            for (int index = 0; index < buffered.Count; index++)
            {
                if (buffered[index].BehaviourIndex == behaviourIndex && buffered[index].MessageId == messageId)
                {
                    buffered.RemoveAt(index);
                    break;
                }
            }

            buffered.Add(new BufferedRpc(behaviourIndex, messageId, body.ToArray(), options, localClientPeerId, ++bufferedVersion));
        }

        private void RememberEntered(ObserverAddedArgs entered)
        {
            enteredObservers.Add(entered);
            enteredVersions.Add(bufferedVersion);
        }

        private void SendBufferedRpcs()
        {
            foreach (EnteredBuffered entered in enteringBuffered)
            {
                if (!bufferedRpcs.TryGetValue(entered.ObjectId, out List<BufferedRpc> buffered) || !Objects.IsObserver(entered.ObjectId, entered.PeerId))
                {
                    continue;
                }

                ulong ownerId = Objects.TryGet(entered.ObjectId, out ObjectRow row) ? row.OwnerId : 0;
                foreach (BufferedRpc rpc in buffered)
                {
                    bool toOwner = (rpc.Options & RpcOptions.ExcludeOwner) != 0 && entered.PeerId == ownerId;
                    bool ranThere = rpc.LocalClientPeerId != 0 && entered.PeerId == rpc.LocalClientPeerId;
                    if (rpc.Version <= entered.Version && !toOwner && !ranThere)
                    {
                        session.SendToObject(entered.PeerId, rpc.MessageId, entered.ObjectId, rpc.BehaviourIndex, rpc.Body);
                    }
                }
            }

            enteringBuffered.Clear();
        }

        private void AddToObserverFrames(uint objectId, ulong exceptPeerId)
        {
            IReadOnlyList<ulong> peerIds = Objects.ObserversOf(objectId);
            for (int index = 0; index < peerIds.Count; index++)
            {
                if (peerIds[index] != exceptPeerId)
                {
                    transformFrames.AddTo(peerIds[index]);
                }
            }
        }

        private void SendFrame(ulong peerId, ReadOnlySpan<byte> payload)
        {
            if (session.PeerState(peerId) == ConnectionState.Started)
            {
                session.Send(peerId, transformProtocol.FrameCodec.MessageId, payload);
            }
        }

        private bool Follows(EntityRecord record, TransformSlot slot)
        {
            switch (slot.Target)
            {
                case TransformTarget.EntityPose:
                    return record.Representation is IPoseSignals signals
                        && signals.SignalsPose
                        && (!signals.HasBody || (Motion != null && Motion.ReportsMotion(record.Representation)));
                case TransformTarget.BodyRoot:
                    return !slot.Sync.Settings.SyncScale && Motion != null && Motion.ReportsMotion(record.Representation);
                default:
                    return false;
            }
        }

        private void QueueSpawnedTransforms(EntityRecord record)
        {
            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                if (behaviour.TransformSlot != null)
                {
                    SignalTransform(record);
                    return;
                }
            }
        }

        private void PlaceInTransformOrder(EntityRecord record, bool polled)
        {
            if (polled == (record.TransformOrderNode != null))
            {
                return;
            }

            if (!polled)
            {
                transformOrder.Remove(record.TransformOrderNode);
                record.TransformOrderNode = null;
                return;
            }

            LinkedListNode<EntityRecord> after = transformOrder.Last;
            while (after != null && after.Value.SpawnSequence > record.SpawnSequence)
            {
                after = after.Previous;
            }

            record.TransformOrderNode = after == null ? transformOrder.AddFirst(record) : transformOrder.AddAfter(after, record);
        }

        internal void AddTimeline(AnimatorTimelinePlayer player)
        {
            if (!timelines.Contains(player))
            {
                timelines.Add(player);
            }
        }

        internal void RemoveTimeline(AnimatorTimelinePlayer player) => timelines.Remove(player);

        internal void AdvanceTimelines(float delta)
        {
            advancingTimelines.AddRange(timelines);
            try
            {
                foreach (AnimatorTimelinePlayer player in advancingTimelines)
                {
                    if (timelines.Contains(player))
                    {
                        player.Advance(delta);
                    }
                }
            }
            finally
            {
                advancingTimelines.Clear();
            }
        }

        public void SyncStates(uint tick)
        {
            (queuedStates, syncingStates) = (syncingStates, queuedStates);
            if (syncingStates.Count > 1)
            {
                syncingStates.Sort(BySpawnSequence);
            }

            LinkedListNode<EntityRecord> node = stateOrder.First;
            int queued = 0;
            while (node != null || queued < syncingStates.Count)
            {
                EntityRecord record;
                if (queued < syncingStates.Count && (node == null || syncingStates[queued].SpawnSequence < node.Value.SpawnSequence))
                {
                    record = syncingStates[queued++];
                    record.StateQueued = false;
                    if (record.Server != this)
                    {
                        continue;
                    }
                }
                else
                {
                    record = node.Value;
                    node = node.Next;
                }

                SyncState(record, tick);
            }

            syncingStates.Clear();
        }

        internal TimeSpan StateMarkWarning { get; set; }

        internal void CheckStateMarks(TimeSpan now)
        {
            if (StateMarkWarning <= TimeSpan.Zero)
            {
                return;
            }

            for (LinkedListNode<EntityRecord> node = markedOrder.First; node != null; node = node.Next)
            {
                EntityRecord record = node.Value;
                foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
                {
                    StateSlot slot = behaviour.StateSlot;
                    if (slot == null || !slot.OnlyWhenDirty || slot.MarkWarned)
                    {
                        continue;
                    }

                    CheckStateMark(record, behaviour, slot, now);
                }
            }
        }

        private void CheckStateMark(EntityRecord record, EntityBehaviour behaviour, StateSlot slot, TimeSpan now)
        {
            if (slot.Dirty)
            {
                slot.UnmarkedSince = null;
                return;
            }

            Prepare(behaviour);
            if (slot.MatchesSent())
            {
                slot.UnmarkedSince = null;
                return;
            }

            if (slot.UnmarkedSince == null)
            {
                slot.UnmarkedSince = now;
                return;
            }

            TimeSpan unmarked = now - slot.UnmarkedSince.Value;
            if (unmarked < StateMarkWarning)
            {
                return;
            }

            slot.MarkWarned = true;
            log.Warning($"{behaviour.DeclaringType.Name} on object {record.ObjectId} ({backend.NameOf(record.Representation)}) changed its state {unmarked.TotalSeconds:0.##} s ago without SetStateDirty(); the change is not sent");
        }

        internal void QueueState(EntityRecord record)
        {
            if (record.StateQueued || record.StateOrderNode != null)
            {
                return;
            }

            record.StateQueued = true;
            queuedStates.Add(record);
            if (Objects.ObserversOf(record.ObjectId).Count == 0)
            {
                record.StatesStale = true;
            }
        }

        private void SyncState(EntityRecord record, uint tick)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (!record.StatePhaseSet)
            {
                record.StatePhaseSet = true;
                record.StatePhaseTick = tick;
            }

            if (Objects.ObserversOf(record.ObjectId).Count == 0)
            {
                record.StatesStale = true;
                foreach (EntityBehaviour behaviour in behaviours)
                {
                    foreach (CollectionSlot slot in behaviour.Collections)
                    {
                        slot.ClearPending();
                    }
                }

                return;
            }

            bool marked = record.HasMarkedState;
            bool waiting = false;
            for (int index = 0; index < behaviours.Count; index++)
            {
                EntityBehaviour behaviour = behaviours[index];
                if (record.HasPacedState && (tick - record.StatePhaseTick) % (uint)behaviour.StateSendInterval != 0)
                {
                    waiting |= HasUnsent(behaviour);
                    continue;
                }

                SyncBehaviourState(record, behaviour, (byte)index, marked);
                SyncCollections(record, behaviour, (byte)index);
            }

            if (waiting && record.StateOrderNode == null)
            {
                QueueState(record);
            }
        }

        private static bool HasUnsent(EntityBehaviour behaviour)
        {
            if (behaviour.StateSlot != null && behaviour.StateSlot.Dirty)
            {
                return true;
            }

            foreach (CollectionSlot slot in behaviour.Collections)
            {
                if (slot.HasPending)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HidesStateFromOthers(uint objectId)
        {
            EntityRecord record = Spawning;
            if (record == null && !spawned.TryGetValue(objectId, out record))
            {
                return false;
            }

            return record.HasOwnerOnlyState;
        }

        private void SendState(EntityRecord record, EntityBehaviour behaviour, uint messageId, byte index, ReadOnlySpan<byte> body, ulong exceptPeerId)
        {
            if (behaviour.StateReaders != StateReaders.Owner)
            {
                Objects.SendToObservers(messageId, record.ObjectId, index, body, exceptPeerId);
                return;
            }

            ulong ownerId = record.OwnerId;
            if (ownerId != 0)
            {
                Objects.SendToObserver(ownerId, messageId, record.ObjectId, index, body);
            }
        }

        private void SendOwnerOnlyStates(EntityRecord record, ulong ownerId)
        {
            if (!record.HasOwnerOnlyState || ownerId == 0 || Objects.OwnerEntered || !Objects.IsObserver(record.ObjectId, ownerId))
            {
                return;
            }

            if (record.StatesStale)
            {
                CaptureStates(record.Representation.EntityBehaviourList(), false);
                record.StatesStale = false;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            CollectionProtocol protocol = stateProtocol.Collections;
            for (int index = 0; index < behaviours.Count; index++)
            {
                EntityBehaviour behaviour = behaviours[index];
                if (behaviour.StateReaders != StateReaders.Owner)
                {
                    continue;
                }

                StateSlot slot = behaviour.StateSlot;
                if (slot != null)
                {
                    session.SendToObject(ownerId, slot.MessageId, record.ObjectId, (byte)index, slot.Sent.Span);
                }

                foreach (CollectionSlot collection in behaviour.Collections)
                {
                    session.SendToObject(ownerId, protocol.ContentCodec.MessageId, record.ObjectId, (byte)index, protocol.ContentCodec.Encode(collection.Content()).Span);
                }
            }
        }

        private void SyncBehaviourState(EntityRecord record, EntityBehaviour behaviour, byte index, bool marked)
        {
            StateSlot slot = behaviour.StateSlot;
            if (slot == null || (marked && !slot.NeedsCapture))
            {
                return;
            }

            Prepare(behaviour);
            if (!slot.Capture())
            {
                return;
            }

            uint messageId = slot.MessageId;
            ReadOnlySpan<byte> body = slot.Sent.Span;
            if (slot.HasDelta)
            {
                stateDelta.Data = slot.Delta;
                ReadOnlySpan<byte> delta = stateProtocol.DeltaCodec.Encode(stateDelta).Span;
                if (delta.Length < body.Length)
                {
                    messageId = stateProtocol.DeltaCodec.MessageId;
                    body = delta;
                }
            }

            SendState(record, behaviour, messageId, index, body, slot.OwnerDriven ? slot.DrivenBy : 0);
        }

        private static void Prepare(EntityBehaviour behaviour)
        {
            if (behaviour.StateSlot == null || !behaviour.StateSlot.OwnerDriven)
            {
                behaviour.PrepareState();
            }
        }

        private void SyncCollections(EntityRecord record, EntityBehaviour behaviour, byte index)
        {
            foreach (CollectionSlot slot in behaviour.Collections)
            {
                if (!slot.HasPending)
                {
                    continue;
                }

                slot.FillChanges(collectionChanges);
                IMessageCodec<CollectionChanges> codec = stateProtocol.Collections.ChangesCodec;
                ReadOnlySpan<byte> body = codec.Encode(collectionChanges).Span;
                slot.ClearPending();
                SendState(record, behaviour, codec.MessageId, index, body, 0);
            }
        }

        private void WriteSpawnCollections(IReadOnlyList<EntityBehaviour> behaviours, bool showsOwnerState)
        {
            spawnCollectionBytes.Clear();
            foreach (EntityBehaviour behaviour in behaviours)
            {
                if (behaviour.Collections.Count == 0 || (!showsOwnerState && behaviour.StateReaders == StateReaders.Owner))
                {
                    spawnCollectionBytes.Add(ReadOnlySpan<byte>.Empty);
                    continue;
                }

                spawnContents.Collections.Clear();
                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    spawnContents.Collections.Add(slot.Content());
                }

                spawnCollectionBytes.Add(stateProtocol.Collections.ContentsCodec.Encode(spawnContents).Span);
            }

            spawnCollectionBytes.CopyTo(spawnCollections);
        }

        public void ApplyInputs(uint tick, ulong hostPeerId)
        {
            applying.Clear();
            foreach (EntityRecord record in inputOrder)
            {
                applying.Add(record);
            }

            foreach (EntityRecord record in applying)
            {
                if (record.Server != this || !Objects.TryGet(record.ObjectId, out ObjectRow row) || row.OwnerId == 0)
                {
                    continue;
                }

                IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
                for (int index = 0; index < behaviours.Count; index++)
                {
                    InputSlot slot = behaviours[index].InputSlot;
                    if (slot == null || record.Server != this)
                    {
                        continue;
                    }

                    try
                    {
                        if (hostPeerId != 0 && row.OwnerId == hostPeerId)
                        {
                            slot.GatherAndApply(new InputContext(tick, false));
                        }
                        else if (Inputs.TakeInput(record.ObjectId, (byte)index, tick, out ReadOnlyMemory<byte> input, out bool repeated, out uint repeatedTicks)
                            && ApplyInput(slot, input, new InputContext(tick, repeated, false, repeatedTicks), row.OwnerId)
                            && slot.Reconcile != null
                            && tick % (uint)InputRules.ReconcileInterval == 0)
                        {
                            reconciling.Add(new ReconcileSend(record, (byte)index, row.OwnerId));
                        }
                    }
                    catch (Exception exception)
                    {
                        log.Exception(exception);
                    }
                }
            }

            applying.Clear();
        }

        public void SendReconcileStates(uint tick)
        {
            sentReconcileTick = tick;
            foreach (ReconcileSend send in reconciling)
            {
                EntityRecord record = send.Record;
                if (record.Server != this)
                {
                    continue;
                }

                try
                {
                    SendReconcileState(record.Representation.EntityBehaviourList()[send.BehaviourIndex].InputSlot, send.OwnerId, record.ObjectId, send.BehaviourIndex, tick);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }
            }

            reconciling.Clear();
        }

        private bool Unspawn(EntityRecord record, bool destroy, bool alone)
        {
            if (record == null || record.Server != this || !spawned.ContainsKey(record.ObjectId))
            {
                return false;
            }

            UnspawnChildren(record.ObjectId, destroy);
            if (!spawned.Remove(record.ObjectId))
            {
                return false;
            }

            bufferedRpcs.Remove(record.ObjectId);

            record.ServerParent = null;

            uint objectId = record.ObjectId;
            INetworkEntity entity = record.Representation;
            spawnOrder.Remove(record.SpawnOrderNode);
            record.SpawnOrderNode = null;
            if (record.StateOrderNode != null)
            {
                stateOrder.Remove(record.StateOrderNode);
                record.StateOrderNode = null;
            }

            if (record.MarkedOrderNode != null)
            {
                markedOrder.Remove(record.MarkedOrderNode);
                record.MarkedOrderNode = null;
            }
            if (record.TransformOrderNode != null)
            {
                transformOrder.Remove(record.TransformOrderNode);
                record.TransformOrderNode = null;
            }
            Groups.ForgetEntity(entity);
            if (record.InputOrderNode != null)
            {
                inputOrder.Remove(record.InputOrderNode);
                record.InputOrderNode = null;
            }

            RemoveOwned(Objects.TryGet(objectId, out ObjectRow row) ? row.OwnerId : 0, record);
            EndOwnerStreams(record);
            EndOwnerStates(record);
            try
            {
                OnUnspawning?.Invoke(record);
                foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
                {
                    behaviour.OnStopServer();
                }
            }
            finally
            {
                if (session.State == ServerState.Started)
                {
                    Objects.Despawn(objectId);
                }

                record.Server = null;
                entity.Unbind(record);
                if (destroy && record.Nested)
                {
                    backend.EndNested(entity, alone);
                }
                else if (destroy)
                {
                    backend.End(entity, sceneObjects.Contains(entity));
                }
            }

            return true;
        }

        private List<EntityRecord> LeafFirst()
        {
            var children = new Dictionary<EntityRecord, List<EntityRecord>>();
            foreach (EntityRecord record in spawnOrder)
            {
                EntityRecord parent = record.ServerParent;
                if (parent == null)
                {
                    continue;
                }

                if (!children.TryGetValue(parent, out List<EntityRecord> found))
                {
                    found = new List<EntityRecord>();
                    children.Add(parent, found);
                }

                found.Add(record);
            }

            var order = new List<EntityRecord>(spawnOrder.Count);
            var placed = new HashSet<EntityRecord>();
            for (LinkedListNode<EntityRecord> node = spawnOrder.Last; node != null; node = node.Previous)
            {
                AddLeafFirst(node.Value, children, order, placed);
            }

            return order;
        }

        private static void AddLeafFirst(EntityRecord record, Dictionary<EntityRecord, List<EntityRecord>> children, List<EntityRecord> order, HashSet<EntityRecord> placed)
        {
            if (placed.Contains(record))
            {
                return;
            }

            if (children.TryGetValue(record, out List<EntityRecord> found))
            {
                for (int index = found.Count - 1; index >= 0; index--)
                {
                    AddLeafFirst(found[index], children, order, placed);
                }
            }

            placed.Add(record);
            order.Add(record);
        }

        private void UnspawnChildren(uint objectId, bool destroy)
        {
            IReadOnlyList<uint> children = Objects.ChildrenOf(objectId);
            if (children.Count == 0)
            {
                return;
            }

            var copy = new List<uint>(children);
            for (int index = copy.Count - 1; index >= 0; index--)
            {
                if (!spawned.TryGetValue(copy[index], out EntityRecord child))
                {
                    continue;
                }

                try
                {
                    Unspawn(child, destroy, false);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }
            }
        }

        private void CaptureStates(IReadOnlyList<EntityBehaviour> behaviours, bool everySlot)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                if (behaviour.StateSlot != null && (everySlot || behaviour.StateSlot.NeedsCapture))
                {
                    Prepare(behaviour);
                    behaviour.StateSlot.Capture();
                }
            }
        }

        private void RouteRpcs(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                Type type = behaviour.DeclaringType;
                foreach (uint messageId in behaviour.ServerRpcIds)
                {
                    if (stateIds.Contains(messageId))
                    {
                        throw new HandlerRegistrationException($"message id 0x{messageId:X8} is already a state model; {type.FullName} cannot use it as a server RPC");
                    }

                    if (rpcTypes.TryGetValue(messageId, out Type existing))
                    {
                        if (existing != type)
                        {
                            throw new HandlerRegistrationException($"message id 0x{messageId:X8} is already a server RPC of {existing.FullName}; {type.FullName} cannot use it");
                        }

                        continue;
                    }

                    uint routed = messageId;
                    dispatcher.RegisterObject(routed, (peerId, objectId, behaviourIndex, body) => DeliverRpc(routed, peerId, objectId, behaviourIndex, body));
                    rpcTypes.Add(routed, type);
                }
            }
        }

        private void RouteStates(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                StateSlot slot = behaviour.StateSlot;
                if (slot == null)
                {
                    continue;
                }

                if (rpcTypes.ContainsKey(slot.MessageId))
                {
                    throw new HandlerRegistrationException($"message id 0x{slot.MessageId:X8} is already a server RPC of {rpcTypes[slot.MessageId].FullName}; {behaviour.DeclaringType.FullName} cannot use it as a state model");
                }

                stateIds.Add(slot.MessageId);
            }
        }

        private void DeliverRpc(uint messageId, ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count || !behaviours[behaviourIndex].TryGetServerRpc(messageId, out ServerRpc rpc))
            {
                return;
            }

            if (rpc.RequireOwnership && record.OwnerId != peerId)
            {
                OnServerRpcRejected?.Invoke(new ServerRpcRejectedArgs(peerId, objectId, behaviourIndex, messageId));
                return;
            }

            rpc.Invoke(peerId, body);
        }

        private void Resync(ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count)
            {
                return;
            }

            StateSlot slot = behaviours[behaviourIndex].StateSlot;
            if (slot == null || !Objects.IsObserver(objectId, peerId) || !Reads(record, behaviours[behaviourIndex], peerId))
            {
                return;
            }

            session.SendToObject(peerId, slot.MessageId, objectId, behaviourIndex, slot.Sent.Span);
        }

        private void ResyncCollection(ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record) || !Objects.IsObserver(objectId, peerId))
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count)
            {
                return;
            }

            if (!Reads(record, behaviours[behaviourIndex], peerId))
            {
                return;
            }

            CollectionProtocol protocol = stateProtocol.Collections;
            protocol.ResyncCodec.Decode(body, ref collectionResync);
            CollectionSlot slot = behaviours[behaviourIndex].CollectionAt(collectionResync.Collection);
            if (slot == null)
            {
                return;
            }

            session.SendToObject(peerId, protocol.ContentCodec.MessageId, objectId, behaviourIndex, protocol.ContentCodec.Encode(slot.Content()).Span);
        }

        private static bool Reads(EntityRecord record, EntityBehaviour behaviour, ulong peerId) =>
            behaviour.StateReaders != StateReaders.Owner || (peerId != 0 && record.OwnerId == peerId);

        private bool DecideObserver(uint objectId, ulong peerId)
        {
            EntityRecord record = Spawning;
            if (record == null && !spawned.TryGetValue(objectId, out record))
            {
                return false;
            }

            if (record.GroupIds != null && !Groups.Shares(record.GroupIds, peerId))
            {
                return false;
            }

            switch (record.Representation.Visibility)
            {
                case NetworkVisibility.Everyone:
                    return true;
                case NetworkVisibility.OwnerOnly:
                    return false;
            }

            IReadOnlyList<IObserverRule> rules = OwnRules(record.Representation);
            if (rules == null)
            {
                return Observes(ObserverRule, record.Representation, peerId);
            }

            for (int index = 0; index < rules.Count; index++)
            {
                if (!Observes(rules[index], record.Representation, peerId))
                {
                    return false;
                }
            }

            return true;
        }

        private bool Observes(IObserverRule rule, INetworkEntity entity, ulong peerId)
        {
            if (rule == null)
            {
                return true;
            }

            try
            {
                return rule.Observes(Observers, entity, peerId);
            }
            catch (Exception exception)
            {
                log.Exception(exception);
                return false;
            }
        }

        private static IReadOnlyList<IObserverRule> OwnRules(INetworkEntity entity) =>
            entity is IEntityObserverRules own && own.ObserverRules != null && own.ObserverRules.Count > 0 ? own.ObserverRules : null;

        private bool RebuildsPeriodically(uint objectId)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record) || record.Representation.Visibility != NetworkVisibility.Rule)
            {
                return false;
            }

            IReadOnlyList<IObserverRule> rules = OwnRules(record.Representation);
            if (rules == null)
            {
                IObserverRule rule = ObserverRule;
                return rule != null && rule.RebuildsPeriodically;
            }

            for (int index = 0; index < rules.Count; index++)
            {
                if (rules[index] != null && rules[index].RebuildsPeriodically)
                {
                    return true;
                }
            }

            return false;
        }

        private bool AnyRuleRebuildsOnFirstAnchor()
        {
            IObserverRule managerRule = ObserverRule;
            if (managerRule != null && managerRule.RebuildsOnFirstAnchor)
            {
                return true;
            }

            foreach (EntityRecord record in spawned.Values)
            {
                IReadOnlyList<IObserverRule> rules = OwnRules(record.Representation);
                if (rules == null)
                {
                    continue;
                }

                for (int index = 0; index < rules.Count; index++)
                {
                    if (rules[index] != null && rules[index].RebuildsOnFirstAnchor)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private bool CollectCandidates(uint objectId, HashSet<ulong> peers)
        {
            EntityRecord record = Spawning;
            if (record == null && !spawned.TryGetValue(objectId, out record))
            {
                return false;
            }

            if (record.GroupIds == null)
            {
                return false;
            }

            Groups.CollectPeers(record.GroupIds, peers);
            return true;
        }

        private void RebuildForFirstAnchor(ulong peerId)
        {
            if (session.PeerState(peerId) == ConnectionState.Started && AnyRuleRebuildsOnFirstAnchor())
            {
                Objects.RebuildObserversOfPeer(peerId);
            }
        }

        private void DespawnForLeavingOwner(uint objectId)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                Objects.Despawn(objectId);
                return;
            }

            try
            {
                Unspawn(record, true, true);
            }
            catch (Exception exception)
            {
                log.Exception(exception);
            }
        }

        private void RaiseOwnerChanged(ObjectOwnerChangedArgs args)
        {
            if (!spawned.TryGetValue(args.ObjectId, out EntityRecord record))
            {
                return;
            }

            RemoveOwned(args.PreviousOwnerId, record);
            AddOwned(args.OwnerId, record);
            MoveOwnerStreams(record, args.OwnerId);
            MoveOwnerStates(record, args.PreviousOwnerId, args.OwnerId);
            SendOwnerOnlyStates(record, args.OwnerId);
            bool ownerLeft = args.PreviousOwnerId != 0 && session.PeerState(args.PreviousOwnerId) != ConnectionState.Started;
            try
            {
                foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
                {
                    behaviour.OnOwnerChangedServer(args.PreviousOwnerId);
                }
            }
            catch (Exception exception) when (ownerLeft)
            {
                log.Exception(exception);
            }
        }

        private void DespawnAllWhenStopped(ServerConnectionStateArgs args)
        {
            if (args.State != ServerState.Stopped)
            {
                return;
            }

            foreach (EntityRecord record in LeafFirst())
            {
                try
                {
                    Unspawn(record, true, false);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }
            }

            while (spawnOrder.Last != null)
            {
                try
                {
                    Unspawn(spawnOrder.Last.Value, true, false);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }
            }

            sceneObjects.Clear();
            owned.Clear();
            anchors.Clear();
            Groups.Clear();
            queuedStates.Clear();
            pendingStateAuthority.Clear();
        }

        private void ForgetLeavingPeer(ConnectionStateArgs args)
        {
            if (args.State != ConnectionState.Stopped)
            {
                return;
            }

            anchors.Remove(args.PeerId);
            Groups.ForgetPeer(args.PeerId);
            if (owned.TryGetValue(args.PeerId, out List<EntityRecord> records) && records.Count == 0)
            {
                owned.Remove(args.PeerId);
            }
        }

        private bool AddOwned(ulong ownerId, EntityRecord record)
        {
            if (ownerId == 0)
            {
                return false;
            }

            if (!owned.TryGetValue(ownerId, out List<EntityRecord> records))
            {
                records = new List<EntityRecord>();
                owned.Add(ownerId, records);
            }

            records.Add(record);
            return records.Count == 1;
        }

        private void RemoveOwned(ulong ownerId, EntityRecord record)
        {
            if (ownerId != 0 && owned.TryGetValue(ownerId, out List<EntityRecord> records))
            {
                records.Remove(record);
            }
        }

        private bool ApplyInput(InputSlot slot, ReadOnlyMemory<byte> input, InputContext context, ulong ownerId)
        {
            try
            {
                slot.Apply(input, context);
                return true;
            }
            catch (MessageDecodeException)
            {
                Inputs.CountDropped(ownerId);
                return false;
            }
        }

        private void SendReconcileState(InputSlot slot, ulong ownerId, uint objectId, byte behaviourIndex, uint tick)
        {
            reconcileState.Tick = tick;
            reconcileState.Data = slot.Reconcile.Capture();
            session.SendToObject(ownerId, inputProtocol.ReconcileCodec.MessageId, objectId, behaviourIndex, inputProtocol.ReconcileCodec.Encode(reconcileState).Span);
        }

        private static void CaptureTransforms(EntityRecord record, IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                TransformSlot slot = behaviour.TransformSlot;
                if (slot != null)
                {
                    slot.Record = record;
                    slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
                    slot.Sync.CaptureSpawn(position, rotation, scale);
                }
            }
        }

        public void ApplyOwnerTransforms()
        {
            for (int index = 0; index < ownerStreams.Count; index++)
            {
                OwnerStream stream = ownerStreams[index];
                TransformSync sync = stream.Slot.Sync;
                if (sync.Buffer.IsEmpty)
                {
                    continue;
                }

                TransformSample pose = sync.Buffer.Advance(sync.OwnerInterpolationTicks);
                if (sync.HasWritten && SamePose(pose, sync.Written))
                {
                    continue;
                }

                try
                {
                    WriteOwnerPose(stream.Slot, pose);
                }
                catch (Exception exception)
                {
                    log.Exception(exception);
                }

                sync.Written = pose;
                sync.HasWritten = true;
                stream.Slot.Signal();
            }
        }

        internal void SetOwnerAuthority(EntityRecord record, TransformSlot slot, bool value)
        {
            TransformSync sync = slot.Sync;
            ulong ownerId = Objects.TryGet(record.ObjectId, out ObjectRow row) ? row.OwnerId : 0;
            if (value)
            {
                CheckOwnerAuthority(record, slot);
                sync.SetOwnerAuthority(true);
                if (ownerId != 0)
                {
                    StartOwnerStream(record, slot, IndexOf(record, slot));
                }

                return;
            }

            sync.SetOwnerAuthority(false);
            if (!sync.OwnerDriven)
            {
                return;
            }

            byte index = IndexOf(record, slot);
            if (ownerId != 0 && Objects.IsObserver(record.ObjectId, ownerId))
            {
                SendAuthority(ownerId, record.ObjectId, index, sync.UpstreamGeneration, false);
            }

            EndOwnerStream(slot);
            sync.NextGeneration(true);
        }

        private void CheckOwnerAuthority(EntityRecord record, IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                TransformSlot slot = behaviour.TransformSlot;
                if (slot != null && slot.Sync.OwnerAuthority)
                {
                    CheckOwnerAuthority(record, slot);
                }
            }
        }

        private void CheckOwnerAuthority(EntityRecord record, TransformSlot slot)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            foreach (EntityBehaviour behaviour in behaviours)
            {
                if (behaviour.InputSlot != null)
                {
                    throw new InvalidOperationException($"{backend.NameOf(record.Representation)} cannot let its owner decide its transform: {behaviour.DeclaringType.FullName} predicts with [NetworkInput] or [NetworkReconcile]");
                }
            }

            if (!Writable(slot.Source))
            {
                throw new InvalidOperationException($"{backend.NameOf(record.Representation)} cannot let its owner decide its transform: the transform source {slot.Source.GetType().FullName} does not implement {nameof(ITransformWriter)}");
            }
        }

        private static bool Writable(ITransformSource source)
        {
            switch (source)
            {
                case EntityPoseSource entityPose:
                    return entityPose.Writable;
                case ChildBodySource childBody:
                    return childBody.Writable;
                default:
                    return source is ITransformWriter;
            }
        }

        private void StartOwnerStreams(EntityRecord record)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                TransformSlot slot = behaviours[index].TransformSlot;
                if (slot != null && slot.Sync.OwnerAuthority)
                {
                    StartOwnerStream(record, slot, (byte)index);
                }
            }
        }

        private void StartOwnerStream(EntityRecord record, TransformSlot slot, byte index)
        {
            TransformSync sync = slot.Sync;
            if (!sync.OwnerDriven)
            {
                sync.OwnerDriven = true;
                ownerStreams.Add(new OwnerStream(record, slot, index));
                MakeKinematic(slot);
            }

            QueueAuthority(record, slot);
        }

        private void EndOwnerStreams(EntityRecord record)
        {
            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                TransformSlot slot = behaviour.TransformSlot;
                if (slot != null && slot.Sync.OwnerDriven)
                {
                    EndOwnerStream(slot);
                }
            }
        }

        private void EndOwnerStream(TransformSlot slot)
        {
            for (int index = ownerStreams.Count - 1; index >= 0; index--)
            {
                if (ownerStreams[index].Slot == slot)
                {
                    ownerStreams.RemoveAt(index);
                }
            }

            RestoreKinds(slot.Sync);
            slot.Sync.StopOwnerStream();
        }

        private void MoveOwnerStreams(EntityRecord record, ulong ownerId)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                TransformSlot slot = behaviours[index].TransformSlot;
                if (slot == null || !slot.Sync.OwnerAuthority)
                {
                    continue;
                }

                TransformSync sync = slot.Sync;
                if (ownerId == 0)
                {
                    if (sync.OwnerDriven)
                    {
                        EndOwnerStream(slot);
                    }
                }
                else
                {
                    sync.Buffer.Reset();
                    sync.HasAccepted = false;
                    sync.AwaitingBreak = false;
                    sync.HasWritten = false;
                    StartOwnerStream(record, slot, (byte)index);
                }

                sync.NextGeneration(true);
            }
        }

        private void QueueAuthority(EntityRecord record, TransformSlot slot)
        {
            if (slot.Sync.AuthorityPending)
            {
                return;
            }

            slot.Sync.AuthorityPending = true;
            pendingAuthority.Add(new OwnerStream(record, slot, IndexOf(record, slot)));
        }

        private void SendPendingAuthority()
        {
            foreach (OwnerStream pending in pendingAuthority)
            {
                TransformSync sync = pending.Slot.Sync;
                if (!sync.AuthorityPending)
                {
                    continue;
                }

                sync.AuthorityPending = false;
                EntityRecord record = pending.Record;
                if (record.Server != this
                    || !sync.OwnerDriven
                    || !Objects.TryGet(record.ObjectId, out ObjectRow row)
                    || row.OwnerId == 0
                    || !Objects.IsObserver(record.ObjectId, row.OwnerId))
                {
                    continue;
                }

                sync.UpstreamGeneration++;
                sync.AwaitingBreak = false;
                sync.HasAccepted = false;
                sync.Buffer.Reset();
                SendAuthority(row.OwnerId, record.ObjectId, pending.Index, sync.UpstreamGeneration, true);
            }

            pendingAuthority.Clear();
        }

        private void SendAuthority(ulong ownerId, uint objectId, byte index, byte generation, bool enabled)
        {
            transformAuthority.Generation = generation;
            transformAuthority.Enabled = enabled;
            session.SendToObject(ownerId, transformProtocol.AuthorityCodec.MessageId, objectId, index, transformProtocol.AuthorityCodec.Encode(transformAuthority).Span);
        }

        private void ReceiveOwnerFrame(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            transformProtocol.FrameCodec.Decode(payload, ref ownerFrame);
            ReadOnlySpan<byte> data = ownerFrame.Items.Span;
            if (!TransformItems.IsWellFormed(data))
            {
                throw new MessageDecodeException("a transform frame has a malformed item", null);
            }

            int offset = 0;
            uint previousObjectId = 0;
            while (TransformItems.TryRead(data, ref offset, ref previousObjectId, out TransformItem item))
            {
                ReceiveOwnerTransform(peerId, item.ObjectId, item.BehaviourIndex, ownerFrame.Tick, item.Mask, item.PositionAxes, item.Generation, item.Position, item.Rotation, item.Scale, false);
            }
        }

        private void ReceiveOwnerSettle(ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            transformProtocol.SettleCodec.Decode(body, ref ownerSettle);
            if (!SpawnTransform.TryUnpack(ownerSettle.Mask, ownerSettle.Values, out Vector3 position, out Quaternion rotation, out Vector3 scale))
            {
                throw new MessageDecodeException($"transform mask 0x{ownerSettle.Mask:X2} does not match its {ownerSettle.Values.Count} values", null);
            }

            ReceiveOwnerTransform(peerId, objectId, behaviourIndex, ownerSettle.Tick, ownerSettle.Mask, TransformItems.AllAxes, ownerSettle.Generation, position, rotation, scale, true);
        }

        private void ReceiveOwnerTransform(ulong peerId, uint objectId, byte behaviourIndex, uint tick, byte mask, byte positionAxes, byte generation, in Vector3 position, in Quaternion rotation, in Vector3 scale, bool settle)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count)
            {
                return;
            }

            TransformSlot slot = behaviours[behaviourIndex].TransformSlot;
            if (slot == null || !slot.Sync.OwnerDriven || !Objects.TryGet(objectId, out ObjectRow row) || row.OwnerId != peerId)
            {
                return;
            }

            TransformSync sync = slot.Sync;
            bool discontinuity;
            bool ownerTeleport = false;
            if (generation == sync.UpstreamGeneration && !sync.AwaitingBreak)
            {
                discontinuity = !sync.HasAccepted;
            }
            else if (generation == (byte)(sync.UpstreamGeneration + 1))
            {
                discontinuity = true;
                ownerTeleport = !sync.AwaitingBreak;
            }
            else
            {
                return;
            }

            TransformSample accepted;
            if (discontinuity)
            {
                slot.Source.ReadLocal(out Vector3 currentPosition, out Quaternion currentRotation, out Vector3 currentScale);
                accepted = new TransformSample(tick, sync.SelectedMask, currentPosition, currentRotation, currentScale, true, sync.UpstreamGeneration);
            }
            else
            {
                accepted = sync.Accepted;
            }

            var incoming = new TransformSample(
                tick,
                mask,
                (mask & SpawnTransform.PositionBit) != 0 ? TransformItems.WithAxes(positionAxes, position, accepted.LocalPosition) : accepted.LocalPosition,
                (mask & SpawnTransform.RotationBit) != 0 ? rotation : accepted.LocalRotation,
                (mask & SpawnTransform.ScaleBit) != 0 ? scale : accepted.LocalScale,
                settle,
                generation);
            uint ticks = discontinuity || tick <= accepted.Tick ? 0 : tick - accepted.Tick;
            OwnerSampleFilter filter = sync.OwnerSampleFilter;
            if (filter != null && !filter(accepted, incoming, ticks))
            {
                return;
            }

            sync.UpstreamGeneration = generation;
            sync.AwaitingBreak = false;
            if (discontinuity || tick > accepted.Tick)
            {
                sync.Accepted = incoming;
                sync.HasAccepted = true;
            }

            sync.Buffer.Receive(incoming, discontinuity);
            if (ownerTeleport)
            {
                sync.NextGeneration(false);
            }
        }

        private static void WriteOwnerPose(TransformSlot slot, in TransformSample pose)
        {
            byte selected = slot.Sync.SelectedMask;
            slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
            ((ITransformWriter)slot.Source).WriteLocal(
                (selected & SpawnTransform.PositionBit) != 0 ? pose.LocalPosition : position,
                (selected & SpawnTransform.RotationBit) != 0 ? pose.LocalRotation : rotation,
                (selected & SpawnTransform.ScaleBit) != 0 ? pose.LocalScale : scale);
        }

        private static bool SamePose(in TransformSample first, in TransformSample second) =>
            first.LocalPosition.Equals(second.LocalPosition)
                && first.LocalRotation.Equals(second.LocalRotation)
                && first.LocalScale.Equals(second.LocalScale);

        private void MakeKinematic(TransformSlot slot)
        {
            if (!(slot.Source is IOwnerBodies owned))
            {
                return;
            }

            TransformSync sync = slot.Sync;
            collectedBodies.Clear();
            collectedBodies2D.Clear();
            owned.CollectBodies(collectedBodies, collectedBodies2D);
            foreach (PhysicsBody body in collectedBodies)
            {
                BodyKind kind = body.Kind;
                if (kind != BodyKind.Kinematic)
                {
                    sync.KinematicBodies.Add(body);
                    sync.KinematicKinds.Add(kind);
                    body.Kind = BodyKind.Kinematic;
                }
            }

            foreach (PhysicsBody2D body in collectedBodies2D)
            {
                BodyKind kind = body.Kind;
                if (kind != BodyKind.Kinematic)
                {
                    sync.KinematicBodies2D.Add(body);
                    sync.KinematicKinds2D.Add(kind);
                    body.Kind = BodyKind.Kinematic;
                }
            }

            collectedBodies.Clear();
            collectedBodies2D.Clear();
        }

        private static void RestoreKinds(TransformSync sync)
        {
            for (int index = 0; index < sync.KinematicBodies.Count; index++)
            {
                PhysicsBody body = sync.KinematicBodies[index];
                if (body.IsValid)
                {
                    body.Kind = sync.KinematicKinds[index];
                }
            }

            for (int index = 0; index < sync.KinematicBodies2D.Count; index++)
            {
                PhysicsBody2D body = sync.KinematicBodies2D[index];
                if (body.IsValid)
                {
                    body.Kind = sync.KinematicKinds2D[index];
                }
            }

            sync.KinematicBodies.Clear();
            sync.KinematicKinds.Clear();
            sync.KinematicBodies2D.Clear();
            sync.KinematicKinds2D.Clear();
        }

        internal void SetStateOwnerAuthority(EntityRecord record, StateSlot slot, bool value)
        {
            slot.OwnerAuthority = value;
            byte index = StateIndexOf(record, slot);
            ulong ownerId = Objects.TryGet(record.ObjectId, out ObjectRow row) ? row.OwnerId : 0;
            if (value)
            {
                StartOwnerState(record, slot, index, ownerId);
            }
            else if (slot.OwnerDriven)
            {
                StopOwnerState(record, slot, index, slot.DrivenBy);
            }
        }

        private void StartOwnerStates(EntityRecord record, ulong ownerId)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                StateSlot slot = behaviours[index].StateSlot;
                if (slot != null && slot.OwnerAuthority)
                {
                    StartOwnerState(record, slot, (byte)index, ownerId);
                }
            }
        }

        private void StartOwnerState(EntityRecord record, StateSlot slot, byte index, ulong ownerId)
        {
            if (ownerId == 0 || session.IsLocalPeer(ownerId))
            {
                return;
            }

            slot.OwnerDriven = true;
            slot.DrivenBy = ownerId;
            QueueStateAuthority(record, slot, index);
        }

        private void StopOwnerState(EntityRecord record, StateSlot slot, byte index, ulong previousOwnerId)
        {
            slot.OwnerDriven = false;
            slot.DrivenBy = 0;
            slot.AwaitingFull = false;
            if (previousOwnerId == 0
                || session.PeerState(previousOwnerId) != ConnectionState.Started
                || !Objects.IsObserver(record.ObjectId, previousOwnerId))
            {
                return;
            }

            SendStateAuthority(previousOwnerId, record.ObjectId, index, false);
            session.SendToObject(previousOwnerId, slot.MessageId, record.ObjectId, index, slot.Sent.Span);
        }

        private static void EndOwnerStates(EntityRecord record)
        {
            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                StateSlot slot = behaviour.StateSlot;
                if (slot != null)
                {
                    slot.OwnerDriven = false;
                    slot.DrivenBy = 0;
                    slot.AwaitingFull = false;
                    slot.AuthorityPending = false;
                }
            }
        }

        private void MoveOwnerStates(EntityRecord record, ulong previousOwnerId, ulong ownerId)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                StateSlot slot = behaviours[index].StateSlot;
                if (slot == null || !slot.OwnerAuthority)
                {
                    continue;
                }

                if (slot.OwnerDriven)
                {
                    StopOwnerState(record, slot, (byte)index, previousOwnerId);
                }

                StartOwnerState(record, slot, (byte)index, ownerId);
            }
        }

        private void QueueStateAuthority(EntityRecord record, StateSlot slot, byte index)
        {
            if (slot.AuthorityPending)
            {
                return;
            }

            slot.AuthorityPending = true;
            pendingStateAuthority.Add(new OwnerState(record, slot, index));
        }

        private void SendPendingStateAuthority()
        {
            foreach (OwnerState pending in pendingStateAuthority)
            {
                StateSlot slot = pending.Slot;
                if (!slot.AuthorityPending)
                {
                    continue;
                }

                slot.AuthorityPending = false;
                EntityRecord record = pending.Record;
                if (record.Server != this
                    || !slot.OwnerDriven
                    || !Objects.IsObserver(record.ObjectId, slot.DrivenBy))
                {
                    continue;
                }

                slot.AwaitingFull = true;
                SendStateAuthority(slot.DrivenBy, record.ObjectId, pending.Index, true);
            }

            pendingStateAuthority.Clear();
        }

        private void SendStateAuthority(ulong ownerId, uint objectId, byte index, bool enabled)
        {
            animatorAuthority.Enabled = enabled;
            IMessageCodec<AnimatorAuthority> codec = stateProtocol.AnimatorAuthorityCodec;
            session.SendToObject(ownerId, codec.MessageId, objectId, index, codec.Encode(animatorAuthority).Span);
        }

        private void ReceiveOwnerState(ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetOwnerState(peerId, objectId, behaviourIndex, out StateSlot slot) || slot.MessageId != stateProtocol.AnimatorCodec.MessageId)
            {
                return;
            }

            try
            {
                AcceptOwnerState(slot, slot.ReceiveOwner(body));
            }
            catch (MessageDecodeException)
            {
                LoseOwnerState(slot, peerId, objectId, behaviourIndex);
                throw;
            }
        }

        private void ReceiveOwnerStateDelta(ulong peerId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetOwnerState(peerId, objectId, behaviourIndex, out StateSlot slot) || slot.AwaitingFull)
            {
                return;
            }

            try
            {
                stateProtocol.DeltaCodec.Decode(body, ref ownerStateDelta);
                AcceptOwnerState(slot, slot.ReceiveOwnerDelta(ownerStateDelta.Data));
            }
            catch (MessageDecodeException)
            {
                LoseOwnerState(slot, peerId, objectId, behaviourIndex);
                throw;
            }
        }

        private bool TryGetOwnerState(ulong peerId, uint objectId, byte behaviourIndex, out StateSlot slot)
        {
            slot = null;
            if (!spawned.TryGetValue(objectId, out EntityRecord record))
            {
                return false;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count)
            {
                return false;
            }

            slot = behaviours[behaviourIndex].StateSlot;
            return slot != null && slot.OwnerDriven && slot.DrivenBy == peerId;
        }

        private static void AcceptOwnerState(StateSlot slot, bool accepted)
        {
            if (accepted)
            {
                slot.MarkDirty();
            }
        }

        private void LoseOwnerState(StateSlot slot, ulong peerId, uint objectId, byte behaviourIndex)
        {
            slot.AwaitingFull = true;
            session.SendToObject(peerId, stateProtocol.ResyncCodec.MessageId, objectId, behaviourIndex, ReadOnlySpan<byte>.Empty);
        }

        private static byte StateIndexOf(EntityRecord record, StateSlot slot)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                if (behaviours[index].StateSlot == slot)
                {
                    return (byte)index;
                }
            }

            throw new InvalidOperationException("the state slot does not belong to its entity");
        }

        private static byte IndexOf(EntityRecord record, TransformSlot slot)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            for (int index = 0; index < behaviours.Count; index++)
            {
                if (behaviours[index].TransformSlot == slot)
                {
                    return (byte)index;
                }
            }

            throw new InvalidOperationException("the transform slot does not belong to its entity");
        }

        private ReadOnlySpan<byte> EncodeSettle(TransformSync sync, uint tick, byte mask, in Vector3 position, in Quaternion rotation, in Vector3 scale)
        {
            transformSettle.Tick = tick;
            transformSettle.Mask = mask;
            transformSettle.Generation = sync.Generation;
            SpawnTransform.PackSelected(mask, position, rotation, scale, transformSettle.Values);
            return transformProtocol.SettleCodec.Encode(transformSettle).Span;
        }

        private readonly struct OwnerStream
        {
            public OwnerStream(EntityRecord record, TransformSlot slot, byte index)
            {
                Record = record;
                Slot = slot;
                Index = index;
            }

            public EntityRecord Record { get; }

            public TransformSlot Slot { get; }

            public byte Index { get; }
        }

        private readonly struct OwnerState
        {
            public OwnerState(EntityRecord record, StateSlot slot, byte index)
            {
                Record = record;
                Slot = slot;
                Index = index;
            }

            public EntityRecord Record { get; }

            public StateSlot Slot { get; }

            public byte Index { get; }
        }

        private readonly struct ReconcileSend
        {
            public ReconcileSend(EntityRecord record, byte behaviourIndex, ulong ownerId)
            {
                Record = record;
                BehaviourIndex = behaviourIndex;
                OwnerId = ownerId;
            }

            public EntityRecord Record { get; }

            public byte BehaviourIndex { get; }

            public ulong OwnerId { get; }
        }

        private sealed class AnchorPositions
        {
            public readonly List<Vector3> Positions = new List<Vector3>();

            public int Generation;
        }

        private readonly struct EnteredBuffered
        {
            public EnteredBuffered(uint objectId, ulong peerId, long version)
            {
                ObjectId = objectId;
                PeerId = peerId;
                Version = version;
            }

            public uint ObjectId { get; }

            public ulong PeerId { get; }

            public long Version { get; }
        }

        private sealed class BufferedRpc
        {
            public BufferedRpc(byte behaviourIndex, uint messageId, byte[] body, RpcOptions options, ulong localClientPeerId, long version)
            {
                BehaviourIndex = behaviourIndex;
                MessageId = messageId;
                Body = body;
                Options = options;
                LocalClientPeerId = localClientPeerId;
                Version = version;
            }

            public byte BehaviourIndex { get; }

            public uint MessageId { get; }

            public byte[] Body { get; }

            public RpcOptions Options { get; }

            public ulong LocalClientPeerId { get; }

            public long Version { get; }
        }
    }
}
