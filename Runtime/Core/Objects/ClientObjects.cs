using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Objects
{
    internal sealed class ClientObjects
    {
        private readonly ClientSession session;
        private readonly ObjectProtocol protocol;
        private readonly IObjectSpawner spawner;
        private readonly ObjectTable table = new ObjectTable();
        private readonly HashSet<(NetworkScene, ulong)> sceneObjectIds = new HashSet<(NetworkScene, ulong)>();
        private readonly HashSet<(uint, ushort)> nestedSlots = new HashSet<(uint, ushort)>();
        private readonly List<uint> clearing = new List<uint>();
        private LocalPeer localPeer = new LocalPeer();
        private ObjectSpawn spawn = new ObjectSpawn();
        private ObjectSceneSpawn sceneSpawn = new ObjectSceneSpawn();
        private ObjectDespawn despawn = new ObjectDespawn();
        private ObjectOwnerChange ownerChange = new ObjectOwnerChange();
        private ObjectSceneMove sceneMove = new ObjectSceneMove();
        private ObjectParentChange parentChange = new ObjectParentChange();
        private ObjectNestedSpawn nestedSpawn = new ObjectNestedSpawn();
        private ObjectIdGrant idGrant = new ObjectIdGrant();
        private OwnershipAnswer ownershipAnswer = new OwnershipAnswer();
        private readonly OwnershipRequest ownershipRequest = new OwnershipRequest();
        private readonly ObjectSpawn predictedSpawn = new ObjectSpawn();
        private readonly Queue<uint> grantedIds = new Queue<uint>();
        private readonly HashSet<uint> predicted = new HashSet<uint>();
        private readonly Dictionary<uint, OwnershipClaim> claims = new Dictionary<uint, OwnershipClaim>();
        private readonly HashSet<uint> cleared = new HashSet<uint>();
        private readonly SceneProtocol sceneProtocol;
        private readonly ISceneHost sceneHost;
        private readonly Dictionary<NetworkScene, SceneRef> loadedScenes = new Dictionary<NetworkScene, SceneRef>();
        private readonly List<SceneStep> sceneSteps = new List<SceneStep>();
        private readonly SceneLoaded sceneLoaded = new SceneLoaded();
        private SceneLoad sceneLoad = new SceneLoad();
        private SceneUnload sceneUnload = new SceneUnload();
        private bool sceneBusy;
        private SceneStep sceneRunning;

        public ClientObjects(ClientSession session, ObjectProtocol protocol, IObjectSpawner spawner)
            : this(session, protocol, spawner, null, null)
        {
        }

        public ClientObjects(ClientSession session, ObjectProtocol protocol, IObjectSpawner spawner, SceneProtocol sceneProtocol, ISceneHost sceneHost)
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            this.spawner = spawner ?? throw new ArgumentNullException(nameof(spawner));
            if ((sceneProtocol == null) != (sceneHost == null))
            {
                throw new ArgumentException("a scene protocol needs a scene host, and a scene host needs a scene protocol", nameof(sceneHost));
            }

            this.sceneProtocol = sceneProtocol;
            this.sceneHost = sceneHost;
            MessageDispatcher dispatcher = session.Dispatcher;
            dispatcher.Register(protocol.LocalPeerCodec.MessageId, OnLocalPeer);
            session.SetAcceptance(protocol.LocalPeerCodec.MessageId);
            dispatcher.Register(protocol.SpawnCodec.MessageId, OnSpawn);
            dispatcher.Register(protocol.SceneSpawnCodec.MessageId, OnSceneSpawn);
            dispatcher.Register(protocol.DespawnCodec.MessageId, OnDespawn);
            dispatcher.Register(protocol.OwnerChangeCodec.MessageId, OnOwnerChange);
            dispatcher.Register(protocol.SceneMoveCodec.MessageId, OnSceneMove);
            dispatcher.Register(protocol.ParentChangeCodec.MessageId, OnParentChange);
            dispatcher.Register(protocol.NestedSpawnCodec.MessageId, OnNestedSpawn);
            if (protocol.HasPrediction)
            {
                dispatcher.Register(protocol.IdGrantCodec.MessageId, OnIdGrant);
                dispatcher.Register(protocol.OwnershipAnswerCodec.MessageId, OnOwnershipAnswer);
            }
            if (sceneProtocol != null)
            {
                dispatcher.Register(sceneProtocol.LoadCodec.MessageId, OnSceneLoad);
                dispatcher.Register(sceneProtocol.UnloadCodec.MessageId, OnSceneUnload);
            }

            session.SetStoppedHandler(Clear);
        }

        public event Action<ObjectMismatchArgs> OnObjectMismatch;

        public event Action<ObjectOwnerChangedArgs> OnOwnerChanged;

        public event Action<ObjectSceneMovedArgs> OnSceneMoved;

        public event Action<ObjectParentChangedArgs> OnParentChanged;

        public event Action<ulong> OnLocalPeerAssigned;

        public event Action<uint> OnPredictedSpawnRejected;

        public event Action<uint> OnOwnershipRejected;

        public event Action<NetworkScene, uint> OnSceneLoadStarted;

        public event Action<NetworkScene, float> OnSceneLoadProgress;

        public event Action<NetworkScene> OnSceneLoaded;

        public event Action<NetworkScene> OnSceneUnloaded;

        public ulong LocalPeerId { get; private set; }

        public ushort ServerTickRate { get; private set; }

        public PhysicsBackend PhysicsBackend { get; set; } = PhysicsBackend.Rigidbody;

        public int Count => table.Count;

        public int PredictedSpawnIdsLeft => grantedIds.Count;

        public bool IsPredicted(uint objectId) => predicted.Contains(objectId);

        public bool IsClaimingOwnership(uint objectId) => claims.ContainsKey(objectId);

        internal Func<SpawnedObject, bool> PredictedSpawnConfirmed { get; set; }

        public bool TryGet(uint objectId, out ObjectRow row) => table.TryGet(objectId, out row);

        public IReadOnlyList<uint> ChildrenOf(uint objectId) => table.ChildrenOf(objectId);

        public IReadOnlyCollection<NetworkScene> LoadedScenes => loadedScenes.Keys;

        internal bool HasLoadedScene(NetworkScene scene) => loadedScenes.ContainsKey(scene);

        public uint SceneIdOf(NetworkScene scene)
        {
            if (loadedScenes.TryGetValue(scene, out SceneRef loaded))
            {
                return loaded.SceneId;
            }

            return sceneBusy && sceneRunning.Load && sceneRunning.Scene == scene ? sceneRunning.SceneId : 0;
        }

        public bool IsOwner(uint objectId) =>
            LocalPeerId != 0 && table.TryGet(objectId, out ObjectRow row) && row.OwnerId == LocalPeerId;

        public void ForgetLoadedScenes()
        {
            loadedScenes.Clear();
        }

        internal uint TakeGrantedId()
        {
            if (grantedIds.Count == 0)
            {
                throw new InvalidOperationException("no object id is kept for a predicted spawn; the server keeps PredictedSpawnIds ids for each client and sends a new one after each predicted spawn it answers");
            }

            return grantedIds.Dequeue();
        }

        internal void ReturnGrantedId(uint objectId)
        {
            var kept = new List<uint>(grantedIds);
            grantedIds.Clear();
            grantedIds.Enqueue(objectId);
            foreach (uint id in kept)
            {
                grantedIds.Enqueue(id);
            }
        }

        internal bool AddPredicted(ObjectRow row)
        {
            if (!table.TryAdd(row))
            {
                return false;
            }

            predicted.Add(row.ObjectId);
            return true;
        }

        internal void ForgetPredicted(uint objectId)
        {
            predicted.Remove(objectId);
            Forget(objectId);
        }

        internal void SendPredictedSpawn(uint objectId, uint prefabId, NetworkScene scene, in SpawnData data)
        {
            predictedSpawn.ObjectId = objectId;
            predictedSpawn.PrefabId = prefabId;
            predictedSpawn.OwnerId = 0;
            predictedSpawn.ParentId = 0;
            predictedSpawn.Scene = scene.Id;
            predictedSpawn.PrefabFingerprint = data.PrefabFingerprint;
            SpawnTransform.Pack(data, predictedSpawn);
            session.EnqueueObjectMessage(protocol.SpawnCodec.MessageId, protocol.SpawnCodec.Encode(predictedSpawn).Span);
        }

        internal void ClaimOwnership(uint objectId)
        {
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                throw new InvalidOperationException($"object {objectId} is not spawned on this client");
            }

            if (!claims.TryGetValue(objectId, out OwnershipClaim claim))
            {
                claim = new OwnershipClaim { ServerOwnerId = row.OwnerId };
                claims.Add(objectId, claim);
            }

            claim.Pending++;
            ownershipRequest.ObjectId = objectId;
            session.EnqueueObjectMessage(protocol.OwnershipRequestCodec.MessageId, protocol.OwnershipRequestCodec.Encode(ownershipRequest).Span);
            table.SetOwner(objectId, LocalPeerId, out ulong previousOwnerId);
            if (previousOwnerId != LocalPeerId)
            {
                OnOwnerChanged?.Invoke(new ObjectOwnerChangedArgs(objectId, previousOwnerId, LocalPeerId));
            }
        }

        private void OnIdGrant(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.IdGrantCodec, payload, ref idGrant))
            {
                return;
            }

            foreach (uint objectId in idGrant.Ids)
            {
                if (objectId != 0)
                {
                    grantedIds.Enqueue(objectId);
                }
            }
        }

        private void OnOwnershipAnswer(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.OwnershipAnswerCodec, payload, ref ownershipAnswer))
            {
                return;
            }

            uint objectId = ownershipAnswer.ObjectId;
            if (!claims.TryGetValue(objectId, out OwnershipClaim claim))
            {
                return;
            }

            claim.Pending--;
            if (claim.Pending > 0)
            {
                if (!ownershipAnswer.Accepted)
                {
                    OnOwnershipRejected?.Invoke(objectId);
                }

                return;
            }

            claims.Remove(objectId);
            if (table.SetOwner(objectId, claim.ServerOwnerId, out ulong previousOwnerId) && previousOwnerId != claim.ServerOwnerId)
            {
                OnOwnerChanged?.Invoke(new ObjectOwnerChangedArgs(objectId, previousOwnerId, claim.ServerOwnerId));
            }

            if (!ownershipAnswer.Accepted)
            {
                OnOwnershipRejected?.Invoke(objectId);
            }
        }

        private void OnLocalPeer(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.LocalPeerCodec, payload, ref localPeer))
            {
                return;
            }

            if (localPeer.TickRate == 0 || !Enum.IsDefined(typeof(PhysicsBackend), localPeer.PhysicsBackend))
            {
                Mismatch(ObjectMismatchKind.InvalidMessage, 0, 0, 0);
                return;
            }

            if ((PhysicsBackend)localPeer.PhysicsBackend != PhysicsBackend)
            {
                session.Abort(StopReason.PhysicsBackendMismatch);
                return;
            }

            LocalPeerId = localPeer.PeerId;
            ServerTickRate = localPeer.TickRate;
            OnLocalPeerAssigned?.Invoke(LocalPeerId);
        }

        private void OnSpawn(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.SpawnCodec, payload, ref spawn))
            {
                return;
            }

            if (spawn.PrefabId == 0)
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, spawn.ObjectId, 0, 0);
                return;
            }

            if (predicted.Contains(spawn.ObjectId))
            {
                ConfirmPredicted();
                return;
            }

            var scene = new NetworkScene(spawn.Scene);
            if (scene != default && !loadedScenes.ContainsKey(scene))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, spawn.ObjectId, spawn.PrefabId, 0);
                return;
            }

            Spawn(spawn.ObjectId, spawn.PrefabId, 0, spawn.PrefabFingerprint, spawn.OwnerId, spawn.Mask, spawn.Values, spawn.States, spawn.Collections, scene, spawn.ParentId, false, 0);
        }

        private void ConfirmPredicted()
        {
            uint objectId = spawn.ObjectId;
            table.TryGet(objectId, out ObjectRow row);
            if (spawn.PrefabId != row.PrefabId || spawn.OwnerId != LocalPeerId || spawn.ParentId != 0 || !SpawnTransform.TryUnpack(spawn.Mask, spawn.Values, out Vector3 position, out Quaternion rotation, out Vector3 scale))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, spawn.PrefabId, 0);
                return;
            }

            predicted.Remove(objectId);
            if (PredictedSpawnConfirmed != null && !PredictedSpawnConfirmed(new SpawnedObject(objectId, spawn.PrefabId, 0, spawn.PrefabFingerprint, spawn.OwnerId, position, rotation, scale, spawn.States, row.Scene, spawn.Collections, 0, false, 0)))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, spawn.PrefabId, 0);
            }
        }

        private void OnNestedSpawn(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.NestedSpawnCodec, payload, ref nestedSpawn))
            {
                return;
            }

            uint parentId = nestedSpawn.ParentId;
            if (parentId == 0)
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, nestedSpawn.ObjectId, 0, 0);
                return;
            }

            if (!table.TryGet(parentId, out ObjectRow parent))
            {
                Mismatch(ObjectMismatchKind.UnknownObject, parentId, 0, 0);
                return;
            }

            if (nestedSlots.Contains((parentId, nestedSpawn.Index)))
            {
                Mismatch(ObjectMismatchKind.DuplicateObject, nestedSpawn.ObjectId, 0, 0);
                return;
            }

            Spawn(nestedSpawn.ObjectId, 0, 0, 0, nestedSpawn.OwnerId, nestedSpawn.Mask, nestedSpawn.Values, nestedSpawn.States, nestedSpawn.Collections, parent.Scene, parentId, true, nestedSpawn.Index);
        }

        private void OnSceneSpawn(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.SceneSpawnCodec, payload, ref sceneSpawn))
            {
                return;
            }

            if (sceneSpawn.SceneObjectId == 0)
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, sceneSpawn.ObjectId, 0, 0);
                return;
            }

            var scene = new NetworkScene(sceneSpawn.Scene);
            if (scene != default && (!loadedScenes.TryGetValue(scene, out SceneRef loaded) || (uint)(sceneSpawn.SceneObjectId >> 32) != loaded.SceneId))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, sceneSpawn.ObjectId, 0, sceneSpawn.SceneObjectId);
                return;
            }

            Spawn(sceneSpawn.ObjectId, 0, sceneSpawn.SceneObjectId, sceneSpawn.Fingerprint, sceneSpawn.OwnerId, sceneSpawn.Mask, sceneSpawn.Values, sceneSpawn.States, sceneSpawn.Collections, scene, sceneSpawn.ParentId, sceneSpawn.ParentId != 0, 0);
        }

        private void Spawn(uint objectId, uint prefabId, ulong sceneObjectId, uint fingerprint, ulong ownerId, byte mask, List<float> values, List<ReadOnlyMemory<byte>> states, List<ReadOnlyMemory<byte>> collections, NetworkScene scene, uint parentId, bool isNested, ushort nestedIndex)
        {
            if (objectId == 0 || !SpawnTransform.TryUnpack(mask, values, out Vector3 position, out Quaternion rotation, out Vector3 scale))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, prefabId, sceneObjectId);
                return;
            }

            if (parentId != 0)
            {
                if (!table.TryGet(parentId, out ObjectRow parent))
                {
                    Mismatch(ObjectMismatchKind.UnknownObject, parentId, 0, 0);
                    return;
                }

                if (sceneObjectId != 0 && parent.SceneObjectId == 0 || parent.Scene != scene || parentId == objectId)
                {
                    Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, prefabId, sceneObjectId);
                    return;
                }
            }

            if ((sceneObjectId != 0 && sceneObjectIds.Contains((scene, sceneObjectId))) || !table.TryAdd(new ObjectRow(objectId, prefabId, sceneObjectId, ownerId, scene, parentId, isNested, nestedIndex)))
            {
                Mismatch(ObjectMismatchKind.DuplicateObject, objectId, prefabId, sceneObjectId);
                return;
            }

            if (sceneObjectId != 0)
            {
                sceneObjectIds.Add((scene, sceneObjectId));
            }
            else if (isNested)
            {
                nestedSlots.Add((parentId, nestedIndex));
            }

            SpawnResult result;
            try
            {
                result = spawner.Spawn(new SpawnedObject(objectId, prefabId, sceneObjectId, fingerprint, ownerId, position, rotation, scale, states, scene, collections, parentId, isNested, nestedIndex));
            }
            catch
            {
                Forget(objectId);
                throw;
            }

            if (result == SpawnResult.Spawned)
            {
                return;
            }

            Forget(objectId);
            Mismatch(KindOf(result), objectId, prefabId, sceneObjectId);
        }

        private void OnDespawn(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.DespawnCodec, payload, ref despawn))
            {
                return;
            }

            uint objectId = despawn.ObjectId;
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                Mismatch(ObjectMismatchKind.UnknownObject, objectId, 0, 0);
                return;
            }

            bool rejected = predicted.Remove(objectId);
            DespawnTree(objectId, row);
            if (rejected)
            {
                OnPredictedSpawnRejected?.Invoke(objectId);
            }
        }

        private void DespawnTree(uint objectId, ObjectRow row)
        {
            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            if (children.Count > 0)
            {
                var copy = new List<uint>(children);
                for (int index = copy.Count - 1; index >= 0; index--)
                {
                    if (table.TryGet(copy[index], out ObjectRow child))
                    {
                        DespawnTree(copy[index], child);
                    }
                }
            }

            try
            {
                spawner.Despawn(objectId);
            }
            finally
            {
                Forget(objectId);
            }
        }

        private void OnParentChange(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.ParentChangeCodec, payload, ref parentChange))
            {
                return;
            }

            uint objectId = parentChange.ObjectId;
            uint parentId = parentChange.ParentId;
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                Mismatch(ObjectMismatchKind.UnknownObject, objectId, 0, 0);
                return;
            }

            if (parentId != 0)
            {
                if (!table.TryGet(parentId, out ObjectRow parent))
                {
                    Mismatch(ObjectMismatchKind.UnknownObject, parentId, 0, 0);
                    return;
                }

                if (row.SceneObjectId != 0 || row.IsNested || parent.Scene != row.Scene || table.IsInSubtree(parentId, objectId))
                {
                    Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, row.PrefabId, row.SceneObjectId);
                    return;
                }
            }
            else if (row.IsNested)
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, row.PrefabId, row.SceneObjectId);
                return;
            }

            if (row.ParentId == parentId)
            {
                return;
            }

            table.SetParent(objectId, parentId, out uint previousParentId);
            OnParentChanged?.Invoke(new ObjectParentChangedArgs(objectId, previousParentId, parentId, parentChange.Tick));
        }

        private void OnOwnerChange(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.OwnerChangeCodec, payload, ref ownerChange))
            {
                return;
            }

            uint objectId = ownerChange.ObjectId;
            if (claims.TryGetValue(objectId, out OwnershipClaim claim) && table.Contains(objectId))
            {
                claim.ServerOwnerId = ownerChange.OwnerId;
                return;
            }

            if (!table.SetOwner(objectId, ownerChange.OwnerId, out ulong previousOwnerId))
            {
                Mismatch(ObjectMismatchKind.UnknownObject, objectId, 0, 0);
                return;
            }

            OnOwnerChanged?.Invoke(new ObjectOwnerChangedArgs(objectId, previousOwnerId, ownerChange.OwnerId));
        }

        private void OnSceneMove(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(protocol.SceneMoveCodec, payload, ref sceneMove))
            {
                return;
            }

            uint objectId = sceneMove.ObjectId;
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                Mismatch(ObjectMismatchKind.UnknownObject, objectId, 0, 0);
                return;
            }

            var scene = new NetworkScene(sceneMove.Scene);
            if (row.SceneObjectId != 0 || (scene != default && !loadedScenes.ContainsKey(scene)))
            {
                Mismatch(ObjectMismatchKind.InvalidSpawn, objectId, row.PrefabId, row.SceneObjectId);
                return;
            }

            if (row.Scene == scene)
            {
                return;
            }

            table.SetScene(objectId, scene, out NetworkScene previousScene);
            OnSceneMoved?.Invoke(new ObjectSceneMovedArgs(objectId, previousScene, scene, sceneMove.Tick));
        }

        private void OnSceneLoad(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(sceneProtocol.LoadCodec, payload, ref sceneLoad))
            {
                return;
            }

            if (!sceneLoad.Scenes.TrueForAll(IsValid))
            {
                Mismatch(ObjectMismatchKind.InvalidMessage, 0, 0, 0);
                return;
            }

            if (sceneLoad.Full)
            {
                foreach (KeyValuePair<NetworkScene, SceneRef> loaded in loadedScenes)
                {
                    if (!Lists(sceneLoad.Scenes, loaded.Value))
                    {
                        sceneSteps.Add(SceneStep.Unloading(loaded.Key));
                    }
                }

                if (sceneBusy && sceneRunning.Load && !Lists(sceneLoad.Scenes, sceneRunning.Ref))
                {
                    sceneSteps.Add(SceneStep.Unloading(sceneRunning.Scene));
                }
            }

            foreach (SceneRef sceneRef in sceneLoad.Scenes)
            {
                if (!IsLoadPending(new NetworkScene(sceneRef.Scene)))
                {
                    sceneSteps.Add(SceneStep.Loading(sceneRef));
                }
            }

            RunScenes();
        }

        private void OnSceneUnload(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            if (!TryDecode(sceneProtocol.UnloadCodec, payload, ref sceneUnload))
            {
                return;
            }

            foreach (uint id in sceneUnload.Scenes)
            {
                var scene = new NetworkScene(id);
                int queued = sceneSteps.FindIndex(step => step.Load && step.Scene == scene);
                if (queued >= 0)
                {
                    sceneSteps.RemoveAt(queued);
                }
                else
                {
                    sceneSteps.Add(SceneStep.Unloading(scene));
                }
            }

            RunScenes();
        }

        private static bool IsValid(SceneRef sceneRef) =>
            sceneRef.Scene != 0 && sceneRef.SceneId != 0 && Enum.IsDefined(typeof(ScenePhysics), sceneRef.Physics);

        private static bool Lists(List<SceneRef> scenes, SceneRef wanted) =>
            scenes.Exists(listed => listed.Scene == wanted.Scene && listed.SceneId == wanted.SceneId && listed.Physics == wanted.Physics);

        private bool IsLoadPending(NetworkScene scene) =>
            (sceneBusy && sceneRunning.Load && sceneRunning.Scene == scene)
            || sceneSteps.Exists(step => step.Load && step.Scene == scene);

        private void RunScenes()
        {
            while (!sceneBusy && sceneSteps.Count > 0)
            {
                SceneStep step = sceneSteps[0];
                sceneSteps.RemoveAt(0);
                NetworkScene scene = step.Scene;
                if (step.Load)
                {
                    if (loadedScenes.ContainsKey(scene))
                    {
                        ReportLoaded(scene);
                        continue;
                    }

                    sceneBusy = true;
                    sceneRunning = step;
                    SceneRef sceneRef = step.Ref;
                    OnSceneLoadStarted?.Invoke(scene, sceneRef.SceneId);
                    if (!sceneHost.TryLoad(scene, sceneRef.SceneId, (ScenePhysics)sceneRef.Physics, progress => ReportProgress(scene, progress), () => FinishLoad(sceneRef), () => FailLoad(scene)))
                    {
                        FailLoad(scene);
                        return;
                    }
                }
                else if (loadedScenes.ContainsKey(scene))
                {
                    sceneBusy = true;
                    sceneRunning = step;
                    sceneHost.Unload(scene, () => FinishUnload(scene));
                }
            }
        }

        private void ReportProgress(NetworkScene scene, float progress)
        {
            if (!sceneBusy || !sceneRunning.Load || sceneRunning.Scene != scene)
            {
                return;
            }

            OnSceneLoadProgress?.Invoke(scene, float.IsNaN(progress) ? 0f : Math.Clamp(progress, 0f, 1f));
        }

        private void FinishLoad(SceneRef sceneRef)
        {
            var scene = new NetworkScene(sceneRef.Scene);
            sceneBusy = false;
            loadedScenes.Add(scene, sceneRef);
            OnSceneLoaded?.Invoke(scene);
            ReportLoaded(scene);
            RunScenes();
        }

        private void FailLoad(NetworkScene scene)
        {
            sceneBusy = false;
            sceneSteps.Clear();
            OnObjectMismatch?.Invoke(new ObjectMismatchArgs(ObjectMismatchKind.UnknownScene, 0, 0, 0, scene));
            session.Abort(StopReason.PrefabMismatch);
        }

        private void FinishUnload(NetworkScene scene)
        {
            sceneBusy = false;
            loadedScenes.Remove(scene);
            OnSceneUnloaded?.Invoke(scene);
            RunScenes();
        }

        private void ReportLoaded(NetworkScene scene)
        {
            if (session.State != ConnectionState.Started)
            {
                return;
            }

            sceneLoaded.Scenes.Clear();
            sceneLoaded.Scenes.Add(scene.Id);
            session.EnqueueObjectMessage(sceneProtocol.LoadedCodec.MessageId, sceneProtocol.LoadedCodec.Encode(sceneLoaded).Span);
        }

        private bool TryDecode<T>(IMessageCodec<T> codec, ReadOnlyMemory<byte> payload, ref T value)
        {
            try
            {
                codec.Decode(payload, ref value);
                return true;
            }
            catch (MessageDecodeException)
            {
                Mismatch(ObjectMismatchKind.InvalidMessage, 0, 0, 0);
                return false;
            }
        }

        private static ObjectMismatchKind KindOf(SpawnResult result)
        {
            switch (result)
            {
                case SpawnResult.IncompatiblePrefab:
                    return ObjectMismatchKind.IncompatiblePrefab;
                case SpawnResult.UnknownSceneObject:
                    return ObjectMismatchKind.UnknownSceneObject;
                case SpawnResult.IncompatibleSceneObject:
                    return ObjectMismatchKind.IncompatibleSceneObject;
                case SpawnResult.InvalidSpawn:
                    return ObjectMismatchKind.InvalidSpawn;
                default:
                    return ObjectMismatchKind.UnknownPrefab;
            }
        }

        private void Forget(uint objectId)
        {
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                return;
            }

            table.Remove(objectId);
            predicted.Remove(objectId);
            claims.Remove(objectId);
            sceneObjectIds.Remove((row.Scene, row.SceneObjectId));
            if (row.IsNested && row.SceneObjectId == 0)
            {
                nestedSlots.Remove((row.ParentId, row.NestedIndex));
            }
        }

        private void Mismatch(ObjectMismatchKind kind, uint objectId, uint prefabId, ulong sceneObjectId)
        {
            OnObjectMismatch?.Invoke(new ObjectMismatchArgs(kind, objectId, prefabId, sceneObjectId));
            bool isBuildMismatch = kind == ObjectMismatchKind.UnknownPrefab
                || kind == ObjectMismatchKind.IncompatiblePrefab
                || kind == ObjectMismatchKind.UnknownSceneObject
                || kind == ObjectMismatchKind.IncompatibleSceneObject;
            session.Abort(isBuildMismatch ? StopReason.PrefabMismatch : StopReason.ObjectMismatch);
        }

        private void Clear()
        {
            clearing.Clear();
            table.CopyIdsTo(clearing);
            int spawnedCount = clearing.Count;
            cleared.Clear();
            for (int index = spawnedCount - 1; index >= 0; index--)
            {
                AddLeafFirst(clearing[index]);
            }

            clearing.RemoveRange(0, spawnedCount);
            clearing.Reverse();
            cleared.Clear();
            table.Clear();
            predicted.Clear();
            claims.Clear();
            grantedIds.Clear();
            sceneObjectIds.Clear();
            nestedSlots.Clear();
            sceneSteps.Clear();
            LocalPeerId = 0;
            ServerTickRate = 0;
            for (int index = clearing.Count - 1; index >= 0; index--)
            {
                spawner.Despawn(clearing[index]);
            }
        }

        private void AddLeafFirst(uint objectId)
        {
            if (cleared.Contains(objectId))
            {
                return;
            }

            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            for (int index = children.Count - 1; index >= 0; index--)
            {
                AddLeafFirst(children[index]);
            }

            cleared.Add(objectId);
            clearing.Add(objectId);
        }

        private readonly struct SceneStep
        {
            private SceneStep(NetworkScene scene, SceneRef sceneRef, bool load)
            {
                Scene = scene;
                Ref = sceneRef;
                Load = load;
            }

            public NetworkScene Scene { get; }

            public SceneRef Ref { get; }

            public uint SceneId => Ref.SceneId;

            public bool Load { get; }

            public static SceneStep Loading(SceneRef sceneRef) =>
                new SceneStep(new NetworkScene(sceneRef.Scene), new SceneRef { Scene = sceneRef.Scene, SceneId = sceneRef.SceneId, Physics = sceneRef.Physics }, true);

            public static SceneStep Unloading(NetworkScene scene) => new SceneStep(scene, null, false);
        }
    
        private sealed class OwnershipClaim
        {
            public int Pending { get; set; }

            public ulong ServerOwnerId { get; set; }
        }
    }
}
