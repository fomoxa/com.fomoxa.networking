using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Networking.Objects
{
    internal sealed class ClientEntities : IObjectSpawner
    {
        private readonly ClientSession session;
        private readonly MessageDispatcher dispatcher;
        private readonly MessageChannels channels;
        private readonly StateProtocol stateProtocol;
        private readonly TransformProtocol transformProtocol;
        private readonly RpcMessageIds rpcIds;
        private readonly ServerEntities hostServer;
        private readonly IClientEntityBackend backend;
        private readonly NetworkLog log;
        private readonly Dictionary<uint, EntityRecord> spawned = new Dictionary<uint, EntityRecord>();
        private readonly Dictionary<uint, Type> rpcTypes = new Dictionary<uint, Type>();
        private readonly HashSet<uint> stateIds = new HashSet<uint>();
        private readonly List<EntityRecord> hiddenStarted = new List<EntityRecord>();
        private StateDelta stateDelta = new StateDelta();
        private CollectionChanges collectionChanges = new CollectionChanges();
        private CollectionContent collectionContent = new CollectionContent();
        private CollectionContents spawnContents = new CollectionContents();
        private readonly CollectionResync collectionResync = new CollectionResync();
        private TransformFrame transformFrame = new TransformFrame();
        private TransformSettle transformSettle = new TransformSettle();
        private TransformAuthority transformAuthority = new TransformAuthority();
        private readonly TransformFrames ownerFrames;
        private readonly TransformSettle ownerSettle = new TransformSettle();
        private readonly List<OwnerSend> ownerSends = new List<OwnerSend>();
        private readonly List<OwnerSend> ownerStateSends = new List<OwnerSend>();
        private readonly StateDelta ownerStateDelta = new StateDelta();
        private AnimatorAuthority animatorAuthority = new AnimatorAuthority();
        private uint ownerTicks;
        private readonly Dictionary<uint, INetworkEntity> predictedEntities = new Dictionary<uint, INetworkEntity>();
        private readonly List<bool> contentDiffers = new List<bool>();
        private readonly List<ReadOnlyMemory<byte>> predictedStates = new List<ReadOnlyMemory<byte>>();
        private readonly List<ReadOnlyMemory<byte>> predictedCollections = new List<ReadOnlyMemory<byte>>();
        private CollectionContents predictedContents = new CollectionContents();

        public ClientEntities(
            object owner,
            ClientSession session,
            MessageDispatcher dispatcher,
            MessageChannels channels,
            StateProtocol stateProtocol,
            TransformProtocol transformProtocol,
            RpcMessageIds rpcIds,
            ServerEntities hostServer,
            IClientEntityBackend backend,
            NetworkLog log)
        {
            Owner = owner;
            this.session = session;
            this.dispatcher = dispatcher;
            this.channels = channels;
            this.stateProtocol = stateProtocol;
            this.transformProtocol = transformProtocol;
            this.rpcIds = rpcIds;
            this.hostServer = hostServer;
            this.backend = backend;
            this.log = log;
            Representations = new RepresentationTable(spawned);
            dispatcher.RegisterObject(stateProtocol.DeltaCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverDelta(objectId, behaviourIndex, body));
            dispatcher.RegisterObject(stateProtocol.Collections.ChangesCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverChanges(objectId, behaviourIndex, body));
            dispatcher.RegisterObject(stateProtocol.Collections.ContentCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverContent(objectId, behaviourIndex, body));
            ownerFrames = new TransformFrames(transformProtocol.FrameCodec, peerId => session.FrameBudget, (peerId, payload) => session.Send(transformProtocol.FrameCodec.MessageId, payload));
            dispatcher.Register(transformProtocol.FrameCodec.MessageId, (peerId, payload) => DeliverFrame(payload));
            dispatcher.RegisterObject(transformProtocol.SettleCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverSettle(objectId, behaviourIndex, body));
            dispatcher.RegisterObject(transformProtocol.AuthorityCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverAuthority(objectId, behaviourIndex, body));
            dispatcher.RegisterObject(stateProtocol.AnimatorAuthorityCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverStateAuthority(objectId, behaviourIndex, body));
            dispatcher.RegisterObject(stateProtocol.ResyncCodec.MessageId, (peerId, objectId, behaviourIndex, body) => DeliverOwnerResync(objectId, behaviourIndex));
        }

        public event Action<EntityRecord> OnDespawning;

        public event Action<INetworkEntity> OnPredictedSpawnRejected;

        public event Action<INetworkEntity> OnOwnershipRejected;

        public object Owner { get; }

        public ClientObjects Objects { get; private set; }

        public bool ConnectedLocally { get; set; }

        public InputRules InputRules { get; set; } = new InputRules();

        public Dictionary<uint, EntityRecord> Spawned => spawned;

        public IReadOnlyDictionary<uint, INetworkEntity> Representations { get; }

        public bool TryGet(uint objectId, out EntityRecord record) => spawned.TryGetValue(objectId, out record);

        public void Attach(ClientObjects objects)
        {
            Objects = objects;
            objects.OnOwnerChanged += RaiseOwnerChanged;
            objects.OnSceneMoved += RaiseSceneMoved;
            objects.OnParentChanged += RaiseParentChanged;
            objects.PredictedSpawnConfirmed = ConfirmPredicted;
            objects.OnPredictedSpawnRejected += RaisePredictedSpawnRejected;
            objects.OnOwnershipRejected += RaiseOwnershipRejected;
        }

        public EntityRecord SpawnPredicted(INetworkEntity entity)
        {
            if (session.State != ConnectionState.Started || Objects.LocalPeerId == 0)
            {
                throw new InvalidOperationException("the client is not started");
            }

            if (entity.Record != null)
            {
                throw new ArgumentException($"{hostServer.NameOf(entity)} is already spawned", nameof(entity));
            }

            hostServer.CheckPredictedSpawn(entity, out uint fingerprint, out NetworkScene scene);
            if (scene != default && !Objects.HasLoadedScene(scene))
            {
                throw new InvalidOperationException($"{hostServer.NameOf(entity)} is in network scene {scene.Id}, which this client has not loaded");
            }

            uint objectId = Objects.TakeGrantedId();
            backend.PreparePredicted(entity);
            var record = new EntityRecord(entity, fingerprint) { ObjectId = objectId, Client = this };
            entity.Bind(record);
            spawned.Add(objectId, record);
            bool added = false;
            try
            {
                IReadOnlyList<EntityBehaviour> behaviours = entity.EntityBehaviourList();
                foreach (EntityBehaviour behaviour in behaviours)
                {
                    if (behaviour.TransformSlot != null)
                    {
                        behaviour.TransformSlot.Record = record;
                        behaviour.TransformSlot.Sync.HasDownstreamPosition = false;
                    }

                    behaviour.Register(rpcIds, channels, stateProtocol, InputRules);
                    record.HasInput |= behaviour.InputSlot != null;
                }

                WritePredictedStates(behaviours);
                entity.ReadRootPose(out Vector3 position, out Quaternion rotation, out Vector3 scale);
                added = Objects.AddPredicted(new ObjectRow(objectId, entity.PrefabId, 0, Objects.LocalPeerId, scene, 0, false, 0));
                if (!added)
                {
                    throw new InvalidOperationException($"object id {objectId} kept for a predicted spawn is already in use on this client");
                }

                Objects.SendPredictedSpawn(objectId, entity.PrefabId, scene, new SpawnData(fingerprint, position, rotation, scale, predictedStates, predictedCollections));
                predictedEntities.Add(objectId, entity);
                ResetReceive(behaviours);
                RouteRpcs(behaviours);
                RouteStates(behaviours);
                foreach (EntityBehaviour behaviour in behaviours)
                {
                    behaviour.OnStartClient();
                }

                foreach (EntityBehaviour behaviour in behaviours)
                {
                    behaviour.OnClientStarted();
                }
            }
            catch
            {
                if (!predictedEntities.ContainsKey(objectId))
                {
                    if (added)
                    {
                        Objects.ForgetPredicted(objectId);
                    }

                    Objects.ReturnGrantedId(objectId);
                    spawned.Remove(objectId);
                    StopSending(record);
                    record.Client = null;
                    entity.Unbind(record);
                }

                throw;
            }

            return record;
        }

        private void WritePredictedStates(IReadOnlyList<EntityBehaviour> behaviours)
        {
            predictedStates.Clear();
            predictedCollections.Clear();
            foreach (EntityBehaviour behaviour in behaviours)
            {
                predictedStates.Add(behaviour.StateSlot?.KeepCurrent() ?? ReadOnlyMemory<byte>.Empty);
                if (behaviour.Collections.Count == 0)
                {
                    predictedCollections.Add(ReadOnlyMemory<byte>.Empty);
                    continue;
                }

                predictedContents.Collections.Clear();
                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    predictedContents.Collections.Add(slot.Content());
                }

                predictedCollections.Add(stateProtocol.Collections.ContentsCodec.Encode(predictedContents).ToArray());
            }
        }

        private bool ConfirmPredicted(SpawnedObject confirmed)
        {
            predictedEntities.Remove(confirmed.ObjectId);
            if (!spawned.TryGetValue(confirmed.ObjectId, out EntityRecord record))
            {
                return true;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (!TryStageConfirmedCollections(behaviours, confirmed.Collections) || !TryValidateStates(behaviours, confirmed.States))
            {
                return false;
            }

            int at = 0;
            foreach (EntityBehaviour behaviour in behaviours)
            {
                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    slot.Commit(false, contentDiffers[at++]);
                }
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                StateSlot slot = behaviours[index].StateSlot;
                if (slot == null)
                {
                    continue;
                }

                slot.ApplyHidden();
                if (!slot.MatchesReceived(confirmed.States[index]))
                {
                    slot.Receive(confirmed.States[index], false);
                }
            }

            return true;
        }

        private bool TryStageConfirmedCollections(IReadOnlyList<EntityBehaviour> behaviours, IReadOnlyList<ReadOnlyMemory<byte>> collections)
        {
            contentDiffers.Clear();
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
                    stateProtocol.Collections.ContentsCodec.Decode(collections[index], ref spawnContents);
                    if (spawnContents.Collections.Count != slots.Count)
                    {
                        return false;
                    }

                    for (int at = 0; at < slots.Count; at++)
                    {
                        CollectionContent received = spawnContents.Collections[at];
                        contentDiffers.Add(!SameContent(slots[at].Content(), received));
                        slots[at].Stage(received);
                    }
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool SameContent(CollectionContent current, CollectionContent received) =>
            SameSegments(current.Keys, received.Keys) && SameSegments(current.Values, received.Values);

        private static bool SameSegments(List<ReadOnlyMemory<byte>> current, List<ReadOnlyMemory<byte>> received)
        {
            if (current.Count != received.Count)
            {
                return false;
            }

            for (int index = 0; index < current.Count; index++)
            {
                if (!current[index].Span.SequenceEqual(received[index].Span))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryValidateStates(IReadOnlyList<EntityBehaviour> behaviours, IReadOnlyList<ReadOnlyMemory<byte>> states)
        {
            if (states.Count != behaviours.Count)
            {
                return false;
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                StateSlot slot = behaviours[index].StateSlot;
                if (slot == null || states[index].IsEmpty)
                {
                    if (slot != null || !states[index].IsEmpty)
                    {
                        return false;
                    }

                    continue;
                }

                try
                {
                    slot.Validate(states[index]);
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            return true;
        }

        private void RaisePredictedSpawnRejected(uint objectId)
        {
            if (predictedEntities.Remove(objectId, out INetworkEntity entity))
            {
                OnPredictedSpawnRejected?.Invoke(entity);
            }
        }

        private void RaiseOwnershipRejected(uint objectId)
        {
            if (spawned.TryGetValue(objectId, out EntityRecord record))
            {
                OnOwnershipRejected?.Invoke(record.Representation);
            }
        }

        public SpawnResult Spawn(in SpawnedObject spawnedObject)
        {
            bool isSceneObject = spawnedObject.SceneObjectId != 0;
            bool isNested = spawnedObject.IsNested && !isSceneObject;
            if (!isSceneObject && !isNested)
            {
                SpawnResult checkedPrefab = backend.CheckPrefab(spawnedObject);
                if (checkedPrefab != SpawnResult.Spawned)
                {
                    return checkedPrefab;
                }
            }

            uint objectId = spawnedObject.ObjectId;
            EntityRecord record;
            INetworkEntity entity;
            if (ConnectedLocally)
            {
                if (hostServer == null || !hostServer.TryGet(objectId, out record))
                {
                    return SpawnResult.Spawned;
                }

                entity = record.Representation;
                if (spawned.TryGetValue(objectId, out EntityRecord hidden) && hidden == record)
                {
                    if (!TryApplySpawn(record.Representation.EntityBehaviourList(), spawnedObject, true))
                    {
                        return SpawnResult.InvalidSpawn;
                    }

                    backend.ShowOnHost(entity);
                    return SpawnResult.Spawned;
                }
            }
            else
            {
                INetworkEntity parentEntity = spawnedObject.ParentId != 0 && spawned.TryGetValue(spawnedObject.ParentId, out EntityRecord parentRecord) ? parentRecord.Representation : null;
                if (spawnedObject.ParentId != 0 && parentEntity == null && (isSceneObject || isNested))
                {
                    return SpawnResult.InvalidSpawn;
                }

                if (isSceneObject)
                {
                    SpawnResult placed = backend.PlaceSceneObject(spawnedObject, parentEntity, out entity);
                    if (placed != SpawnResult.Spawned)
                    {
                        return placed;
                    }
                }
                else if (isNested)
                {
                    SpawnResult placed = backend.PlaceNested(spawnedObject, parentEntity, out entity);
                    if (placed != SpawnResult.Spawned)
                    {
                        return placed;
                    }
                }
                else
                {
                    entity = backend.Create(spawnedObject);
                    if (spawnedObject.ParentId != 0 && spawned.TryGetValue(spawnedObject.ParentId, out EntityRecord parent))
                    {
                        backend.SetParent(entity, parent.Representation);
                    }
                }

                record = new EntityRecord(entity, spawnedObject.PrefabFingerprint) { ObjectId = objectId };
                entity.Bind(record);
            }

            record.Client = this;
            spawned.Add(objectId, record);
            foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
            {
                if (behaviour.TransformSlot != null)
                {
                    behaviour.TransformSlot.Record = record;
                    behaviour.TransformSlot.Sync.HasDownstreamPosition = false;
                }
            }

            bool statesValid;
            try
            {
                foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
                {
                    behaviour.Register(rpcIds, channels, stateProtocol, InputRules);
                    record.HasInput |= behaviour.InputSlot != null;
                }

                statesValid = TryApplySpawn(record.Representation.EntityBehaviourList(), spawnedObject, record.Server != null);
                if (statesValid)
                {
                    ResetReceive(entity.EntityBehaviourList());
                    RouteRpcs(entity.EntityBehaviourList());
                    RouteStates(entity.EntityBehaviourList());
                    foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
                    {
                        behaviour.OnStartClient();
                    }

                    foreach (EntityBehaviour behaviour in entity.EntityBehaviourList())
                    {
                        behaviour.OnClientStarted();
                    }
                }
            }
            catch
            {
                Abandon(record);
                throw;
            }

            if (!statesValid)
            {
                Abandon(record);
                return SpawnResult.InvalidSpawn;
            }

            if (record.Server != null)
            {
                backend.ShowOnHost(entity);
            }

            return SpawnResult.Spawned;
        }

        public void Despawn(uint objectId)
        {
            if (session.State != ConnectionState.Started)
            {
                predictedEntities.Remove(objectId);
            }

            if (session.State == ConnectionState.Started && spawned.TryGetValue(objectId, out EntityRecord shared) && shared.Server != null)
            {
                backend.HideOnHost(shared.Representation);
                return;
            }

            if (!spawned.Remove(objectId, out EntityRecord record))
            {
                return;
            }

            OnDespawning?.Invoke(record);
            try
            {
                foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
                {
                    behaviour.OnStopClient();
                }
            }
            catch (Exception exception) when (session.State == ConnectionState.Stopped)
            {
                log.Exception(exception);
            }
            finally
            {
                Detach(record);
            }
        }

        public void EndShared(EntityRecord record)
        {
            if (record.Client != this || !spawned.Remove(record.ObjectId))
            {
                return;
            }

            try
            {
                foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
                {
                    behaviour.OnStopClient();
                }
            }
            finally
            {
                record.Client = null;
            }
        }

        public bool ForgetDestroyed(INetworkEntity entity)
        {
            EntityRecord record = entity.Record;
            if (record == null || record.Client != this || !spawned.Remove(record.ObjectId))
            {
                return false;
            }

            log.Warning($"Fomoxa: object {record.ObjectId} (prefab 0x{entity.PrefabId:X8}) was destroyed on the client without a despawn from the server");
            record.Client = null;
            if (record.Server == null)
            {
                entity.Unbind(record);
            }

            return true;
        }

        public void DespawnHiddenOnHost()
        {
            hiddenStarted.Clear();
            foreach (EntityRecord record in spawned.Values)
            {
                if (!Objects.TryGet(record.ObjectId, out _))
                {
                    hiddenStarted.Add(record);
                }
            }

            for (int index = hiddenStarted.Count - 1; index >= 0; index--)
            {
                Despawn(hiddenStarted[index].ObjectId);
            }

            hiddenStarted.Clear();
        }

        private void Abandon(EntityRecord record)
        {
            spawned.Remove(record.ObjectId);
            Detach(record);
        }

        private void Detach(EntityRecord record)
        {
            StopSending(record);
            record.Client = null;
            if (record.Server == null)
            {
                INetworkEntity entity = record.Representation;
                entity.Unbind(record);
                backend.End(entity);
            }
        }

        private bool TryApplySpawn(IReadOnlyList<EntityBehaviour> behaviours, in SpawnedObject spawnedObject, bool shared)
        {
            bool readsOwnerState = spawnedObject.OwnerId != 0 && spawnedObject.OwnerId == Objects.LocalPeerId;
            if (!TryStageCollections(behaviours, spawnedObject.Collections, readsOwnerState) || !TryApplyStates(behaviours, spawnedObject.States, shared, readsOwnerState))
            {
                return false;
            }

            foreach (EntityBehaviour behaviour in behaviours)
            {
                if (!Reads(behaviour, readsOwnerState))
                {
                    continue;
                }

                foreach (CollectionSlot slot in behaviour.Collections)
                {
                    slot.Commit(shared, false);
                }
            }

            return true;
        }

        private static bool Reads(EntityBehaviour behaviour, bool readsOwnerState) =>
            readsOwnerState || behaviour.StateReaders != StateReaders.Owner;

        private bool TryStageCollections(IReadOnlyList<EntityBehaviour> behaviours, IReadOnlyList<ReadOnlyMemory<byte>> collections, bool readsOwnerState)
        {
            if (collections.Count != behaviours.Count)
            {
                return false;
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                IReadOnlyList<CollectionSlot> slots = behaviours[index].Collections;
                if (!Reads(behaviours[index], readsOwnerState))
                {
                    if (!collections[index].IsEmpty)
                    {
                        return false;
                    }

                    continue;
                }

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
                    stateProtocol.Collections.ContentsCodec.Decode(collections[index], ref spawnContents);
                    if (spawnContents.Collections.Count != slots.Count)
                    {
                        return false;
                    }

                    for (int at = 0; at < slots.Count; at++)
                    {
                        slots[at].Stage(spawnContents.Collections[at]);
                    }
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            return true;
        }

        internal static bool TryApplyStates(IReadOnlyList<EntityBehaviour> behaviours, IReadOnlyList<ReadOnlyMemory<byte>> states, bool shared, bool readsOwnerState = true)
        {
            if (states.Count != behaviours.Count)
            {
                return false;
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                StateSlot slot = behaviours[index].StateSlot;
                if (!Reads(behaviours[index], readsOwnerState))
                {
                    if (!states[index].IsEmpty)
                    {
                        return false;
                    }

                    continue;
                }

                if (slot == null || states[index].IsEmpty)
                {
                    if (slot != null || !states[index].IsEmpty)
                    {
                        return false;
                    }

                    continue;
                }

                try
                {
                    slot.Validate(states[index]);
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            for (int index = 0; index < behaviours.Count; index++)
            {
                if (Reads(behaviours[index], readsOwnerState))
                {
                    behaviours[index].StateSlot?.ApplyInitial(states[index], shared);
                }
                else
                {
                    behaviours[index].StateSlot?.ApplyHidden();
                }
            }

            return true;
        }

        private void RouteRpcs(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                Type type = behaviour.DeclaringType;
                foreach (uint messageId in behaviour.ClientRpcIds)
                {
                    if (stateIds.Contains(messageId))
                    {
                        throw new HandlerRegistrationException($"message id 0x{messageId:X8} is already a state model; {type.FullName} cannot use it as a client RPC");
                    }

                    if (rpcTypes.TryGetValue(messageId, out Type existing))
                    {
                        if (existing != type)
                        {
                            throw new HandlerRegistrationException($"message id 0x{messageId:X8} is already a client RPC of {existing.FullName}; {type.FullName} cannot use it");
                        }

                        continue;
                    }

                    uint routed = messageId;
                    dispatcher.RegisterObject(routed, (peerId, objectId, behaviourIndex, body) => DeliverRpc(routed, objectId, behaviourIndex, body));
                    rpcTypes.Add(routed, type);
                }
            }
        }

        private void RouteStates(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                StateSlot slot = behaviour.StateSlot;
                if (slot == null || stateIds.Contains(slot.MessageId))
                {
                    continue;
                }

                if (rpcTypes.ContainsKey(slot.MessageId))
                {
                    throw new HandlerRegistrationException($"message id 0x{slot.MessageId:X8} is already a client RPC of {rpcTypes[slot.MessageId].FullName}; {behaviour.DeclaringType.FullName} cannot use it as a state model");
                }

                uint routed = slot.MessageId;
                dispatcher.RegisterObject(routed, (peerId, objectId, behaviourIndex, body) => DeliverState(routed, objectId, behaviourIndex, body));
                stateIds.Add(routed);
            }
        }

        private void DeliverState(uint messageId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour))
            {
                return;
            }

            StateSlot slot = behaviour.StateSlot;
            if (slot == null || slot.MessageId != messageId)
            {
                return;
            }

            try
            {
                slot.Receive(body, record.Server != null);
            }
            catch (MessageDecodeException)
            {
                LoseSync(slot, objectId, behaviourIndex);
                throw;
            }
        }

        internal static void ResetReceive(IReadOnlyList<EntityBehaviour> behaviours)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                behaviour.TransformSlot?.Receiver.ResetReceive();
            }
        }

        internal static bool IsPredicting(IReadOnlyList<EntityBehaviour> behaviours)
        {
            for (int index = 0; index < behaviours.Count; index++)
            {
                if (behaviours[index].IsPredicting)
                {
                    return true;
                }
            }

            return false;
        }

        private void DeliverFrame(ReadOnlyMemory<byte> payload)
        {
            transformProtocol.FrameCodec.Decode(payload, ref transformFrame);
            ReadOnlySpan<byte> data = transformFrame.Items.Span;
            if (!TransformItems.IsWellFormed(data))
            {
                throw new MessageDecodeException("a transform frame has a malformed item", null);
            }

            int offset = 0;
            uint previousObjectId = 0;
            while (TransformItems.TryRead(data, ref offset, ref previousObjectId, out TransformItem item))
            {
                DeliverTransform(item.ObjectId, item.BehaviourIndex, transformFrame.Tick, item.Mask, item.PositionAxes, item.Generation, item.Position, item.Rotation, item.Scale, false);
            }
        }

        private void DeliverSettle(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            transformProtocol.SettleCodec.Decode(body, ref transformSettle);
            if (!SpawnTransform.TryUnpack(transformSettle.Mask, transformSettle.Values, out Vector3 position, out Quaternion rotation, out Vector3 scale))
            {
                throw new MessageDecodeException($"transform mask 0x{transformSettle.Mask:X2} does not match its {transformSettle.Values.Count} values", null);
            }

            DeliverTransform(objectId, behaviourIndex, transformSettle.Tick, transformSettle.Mask, TransformItems.AllAxes, transformSettle.Generation, position, rotation, scale, true);
        }

        private void DeliverTransform(uint objectId, byte behaviourIndex, uint tick, byte mask, byte positionAxes, byte generation, in Vector3 position, in Quaternion rotation, in Vector3 scale, bool settle)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record) || record.Server != null)
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (IsPredicting(behaviours) || behaviourIndex >= behaviours.Count)
            {
                return;
            }

            TransformSlot slot = behaviours[behaviourIndex].TransformSlot;
            if (slot == null)
            {
                return;
            }

            TransformSync sync = slot.Sync;
            if (sync.OwnerSending && sync.HasDownstream && generation == sync.DownstreamGeneration)
            {
                return;
            }

            Vector3 localPosition = position;
            if ((mask & SpawnTransform.PositionBit) != 0)
            {
                localPosition = TransformItems.WithAxes(positionAxes, position, KeptPosition(slot, generation));
                if (ReplacesDownstreamPosition(sync, tick, generation, settle))
                {
                    sync.HasDownstreamPosition = true;
                    sync.DownstreamPositionTick = tick;
                    sync.DownstreamPositionGeneration = generation;
                    sync.DownstreamPosition = localPosition;
                }
            }

            sync.HasDownstream = true;
            sync.DownstreamGeneration = generation;
            slot.Receiver.Receive(new TransformSample(tick, mask, localPosition, rotation, scale, settle, generation));
            if (sync.OwnerSending)
            {
                sync.OwnerGeneration++;
                sync.OwnerSettlePending = true;
            }
        }

        private static Vector3 KeptPosition(TransformSlot slot, byte generation)
        {
            if (slot.Sync.HasDownstreamPosition && generation == slot.Sync.DownstreamPositionGeneration)
            {
                return slot.Sync.DownstreamPosition;
            }

            slot.Source.ReadLocal(out Vector3 position, out _, out _);
            return position;
        }

        private static bool ReplacesDownstreamPosition(TransformSync sync, uint tick, byte generation, bool settle) =>
            !sync.HasDownstreamPosition
            || tick > sync.DownstreamPositionTick
            || (settle && generation == sync.DownstreamPositionGeneration);

        public void SyncOwnerTransforms()
        {
            ownerTicks++;
            ownerFrames.Begin(ownerTicks);
            for (int index = ownerSends.Count - 1; index >= 0; index--)
            {
                OwnerSend send = ownerSends[index];
                EntityRecord record = send.Record;
                TransformSlot slot = record.Representation.EntityBehaviourList()[send.Index].TransformSlot;
                TransformSync sync = slot.Sync;
                if (record.Client != this || !sync.OwnerSending || !Objects.IsOwner(record.ObjectId))
                {
                    sync.StopSending();
                    ownerSends.RemoveAt(index);
                    continue;
                }

                slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
                if (sync.OwnerSettlePending)
                {
                    sync.OwnerSettlePending = false;
                    sync.MarkSettled(position, rotation, scale);
                    SendOwnerSettle(record.ObjectId, send.Index, sync, sync.SelectedMask, position, rotation, scale);
                    continue;
                }

                TransformSend sample = sync.Sample(ownerTicks, position, rotation, scale, out byte mask, out byte positionAxes);
                if (sample == TransformSend.Update)
                {
                    ownerFrames.SetItem(record.ObjectId, send.Index, sync.OwnerGeneration, mask, positionAxes, position, rotation, scale);
                    ownerFrames.AddTo(0);
                }
                else if (sample == TransformSend.Settle)
                {
                    SendOwnerSettle(record.ObjectId, send.Index, sync, mask, position, rotation, scale);
                }
            }

            ownerFrames.Flush();
        }

        private void SendOwnerSettle(uint objectId, byte behaviourIndex, TransformSync sync, byte mask, in Vector3 position, in Quaternion rotation, in Vector3 scale)
        {
            ownerSettle.Tick = ownerTicks;
            ownerSettle.Mask = mask;
            ownerSettle.Generation = sync.OwnerGeneration;
            SpawnTransform.PackSelected(mask, position, rotation, scale, ownerSettle.Values);
            session.SendToObject(transformProtocol.SettleCodec.MessageId, objectId, behaviourIndex, transformProtocol.SettleCodec.Encode(ownerSettle).Span);
        }

        private void DeliverAuthority(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!spawned.TryGetValue(objectId, out EntityRecord record) || record.Server != null)
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (behaviourIndex >= behaviours.Count || behaviours[behaviourIndex].TransformSlot == null)
            {
                return;
            }

            transformProtocol.AuthorityCodec.Decode(body, ref transformAuthority);
            TransformSlot slot = behaviours[behaviourIndex].TransformSlot;
            TransformSync sync = slot.Sync;
            if (!transformAuthority.Enabled || !Objects.IsOwner(objectId))
            {
                sync.StopSending();
                return;
            }

            if (!sync.OwnerSending)
            {
                ownerSends.Add(new OwnerSend(record, behaviourIndex));
            }

            sync.OwnerSending = true;
            sync.OwnerSettlePending = false;
            sync.OwnerGeneration = transformAuthority.Generation;
            slot.Source.ReadLocal(out Vector3 position, out Quaternion rotation, out Vector3 scale);
            sync.MarkSettled(position, rotation, scale);
        }

        private static void StopSending(EntityRecord record)
        {
            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                behaviour.TransformSlot?.Sync.StopSending();
                if (behaviour.StateSlot != null)
                {
                    behaviour.StateSlot.OwnerSending = false;
                }
            }
        }

        public void SyncOwnerStates()
        {
            for (int index = ownerStateSends.Count - 1; index >= 0; index--)
            {
                OwnerSend send = ownerStateSends[index];
                EntityRecord record = send.Record;
                EntityBehaviour behaviour = record.Representation.EntityBehaviourList()[send.Index];
                StateSlot slot = behaviour.StateSlot;
                if (record.Client != this || slot == null || !slot.OwnerSending || !Objects.IsOwner(record.ObjectId))
                {
                    if (slot != null)
                    {
                        slot.OwnerSending = false;
                    }

                    ownerStateSends.RemoveAt(index);
                    continue;
                }

                behaviour.PrepareState();
                if (!slot.Capture())
                {
                    continue;
                }

                uint messageId = slot.MessageId;
                ReadOnlySpan<byte> body = slot.Sent.Span;
                if (slot.HasDelta)
                {
                    ownerStateDelta.Data = slot.Delta;
                    ReadOnlySpan<byte> delta = stateProtocol.DeltaCodec.Encode(ownerStateDelta).Span;
                    if (delta.Length < body.Length)
                    {
                        messageId = stateProtocol.DeltaCodec.MessageId;
                        body = delta;
                    }
                }

                session.SendToObject(messageId, record.ObjectId, send.Index, body);
            }
        }

        private void DeliverStateAuthority(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour) || record.Server != null || behaviour.StateSlot == null)
            {
                return;
            }

            stateProtocol.AnimatorAuthorityCodec.Decode(body, ref animatorAuthority);
            StateSlot slot = behaviour.StateSlot;
            if (!animatorAuthority.Enabled || !Objects.IsOwner(objectId))
            {
                slot.OwnerSending = false;
                return;
            }

            if (!slot.OwnerSending)
            {
                ownerStateSends.Add(new OwnerSend(record, behaviourIndex));
            }

            slot.OwnerSending = true;
            slot.ForgetSent();
        }

        private void DeliverOwnerResync(uint objectId, byte behaviourIndex)
        {
            if (TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour)
                && record.Server == null
                && behaviour.StateSlot != null
                && behaviour.StateSlot.OwnerSending)
            {
                behaviour.StateSlot.ForgetSent();
            }
        }

        private void DeliverDelta(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour))
            {
                return;
            }

            StateSlot slot = behaviour.StateSlot;
            if (slot == null || slot.OutOfSync)
            {
                return;
            }

            try
            {
                stateProtocol.DeltaCodec.Decode(body, ref stateDelta);
                slot.ReceiveDelta(stateDelta.Data, record.Server != null);
            }
            catch (MessageDecodeException)
            {
                LoseSync(slot, objectId, behaviourIndex);
                throw;
            }
        }

        private void DeliverChanges(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour) || behaviour.Collections.Count == 0)
            {
                return;
            }

            try
            {
                stateProtocol.Collections.ChangesCodec.Decode(body, ref collectionChanges);
            }
            catch (MessageDecodeException)
            {
                foreach (CollectionSlot unknown in behaviour.Collections)
                {
                    if (!unknown.OutOfSync)
                    {
                        LoseSync(unknown, objectId, behaviourIndex);
                    }
                }

                throw;
            }

            CollectionSlot slot = behaviour.CollectionAt(collectionChanges.Collection);
            if (slot == null || slot.OutOfSync)
            {
                return;
            }

            try
            {
                slot.Receive(collectionChanges, record.Server != null);
            }
            catch (MessageDecodeException)
            {
                LoseSync(slot, objectId, behaviourIndex);
                throw;
            }
        }

        private void DeliverContent(uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (!TryGetBehaviour(objectId, behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour) || behaviour.Collections.Count == 0)
            {
                return;
            }

            stateProtocol.Collections.ContentCodec.Decode(body, ref collectionContent);
            CollectionSlot slot = behaviour.CollectionAt(collectionContent.Collection);
            if (slot == null || (!slot.OutOfSync && behaviour.StateReaders != StateReaders.Owner))
            {
                return;
            }

            slot.Stage(collectionContent);
            slot.Commit(record.Server != null, true);
        }

        private void DeliverRpc(uint messageId, uint objectId, byte behaviourIndex, ReadOnlyMemory<byte> body)
        {
            if (TryGetBehaviour(objectId, behaviourIndex, out EntityRecord _, out EntityBehaviour behaviour)
                && behaviour.TryGetClientRpc(messageId, out ClientRpc rpc))
            {
                rpc.Invoke(body);
            }
        }

        private void LoseSync(StateSlot slot, uint objectId, byte behaviourIndex)
        {
            slot.MarkOutOfSync();
            session.SendToObject(stateProtocol.ResyncCodec.MessageId, objectId, behaviourIndex, ReadOnlySpan<byte>.Empty);
        }

        private void LoseSync(CollectionSlot slot, uint objectId, byte behaviourIndex)
        {
            slot.MarkOutOfSync();
            collectionResync.Collection = slot.Index;
            IMessageCodec<CollectionResync> codec = stateProtocol.Collections.ResyncCodec;
            session.SendToObject(codec.MessageId, objectId, behaviourIndex, codec.Encode(collectionResync).Span);
        }

        private void RaiseOwnerChanged(ObjectOwnerChangedArgs args)
        {
            if (!spawned.TryGetValue(args.ObjectId, out EntityRecord record))
            {
                return;
            }

            if (!Objects.IsOwner(args.ObjectId))
            {
                StopSending(record);
            }

            foreach (EntityBehaviour behaviour in record.Representation.EntityBehaviourList())
            {
                behaviour.OnOwnerChangedClient(args.PreviousOwnerId);
            }
        }

        private void RaiseParentChanged(ObjectParentChangedArgs args)
        {
            if (!spawned.TryGetValue(args.ObjectId, out EntityRecord record))
            {
                return;
            }

            if (!ConnectedLocally)
            {
                INetworkEntity parent = args.ParentId != 0 && spawned.TryGetValue(args.ParentId, out EntityRecord parentRecord) ? parentRecord.Representation : null;
                backend.SetParent(record.Representation, parent);
            }

            StopPredicting(record, args.Tick);
        }

        private void RaiseSceneMoved(ObjectSceneMovedArgs args)
        {
            if (!spawned.TryGetValue(args.ObjectId, out EntityRecord record))
            {
                return;
            }

            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            if (!ConnectedLocally)
            {
                backend.MoveToScene(record.Representation, args.Scene);
            }

            StopPredicting(record, args.Tick);
            foreach (EntityBehaviour behaviour in behaviours)
            {
                behaviour.OnSceneChangedClient(args.PreviousScene, args.Scene);
            }
        }

        private void StopPredicting(EntityRecord record, uint tick)
        {
            IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
            record.ReconcileFrom = tick;
            bool wasPredicting = IsPredicting(behaviours);
            foreach (EntityBehaviour behaviour in behaviours)
            {
                InputSlot slot = behaviour.InputSlot;
                if (slot?.Reconcile != null)
                {
                    slot.ClearHistory();
                    slot.Predicting = false;
                }
            }

            if (wasPredicting)
            {
                ResetReceive(behaviours);
            }
        }

        private bool TryGetBehaviour(uint objectId, byte behaviourIndex, out EntityRecord record, out EntityBehaviour behaviour)
        {
            if (spawned.TryGetValue(objectId, out record))
            {
                IReadOnlyList<EntityBehaviour> behaviours = record.Representation.EntityBehaviourList();
                if (behaviourIndex < behaviours.Count)
                {
                    behaviour = behaviours[behaviourIndex];
                    return true;
                }
            }

            behaviour = null;
            return false;
        }

        private readonly struct OwnerSend
        {
            public OwnerSend(EntityRecord record, byte index)
            {
                Record = record;
                Index = index;
            }

            public EntityRecord Record { get; }

            public byte Index { get; }
        }
    }
}
