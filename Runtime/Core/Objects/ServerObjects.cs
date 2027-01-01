using System;
using System.Collections.Generic;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Objects
{
    internal sealed class ServerObjects
    {
        private readonly ServerSession session;
        private readonly ObjectProtocol protocol;
        private readonly SpawnSource source;
        private readonly ObjectTable table = new ObjectTable();
        private readonly HashSet<(NetworkScene, ulong)> sceneObjectIds = new HashSet<(NetworkScene, ulong)>();
        private readonly HashSet<(uint, ushort)> nestedSlots = new HashSet<(uint, ushort)>();
        private readonly Dictionary<uint, ObserverSet> observers = new Dictionary<uint, ObserverSet>();
        private readonly List<uint> ownedByLeavingPeer = new List<uint>();
        private readonly List<ulong> startedPeers = new List<ulong>();
        private readonly List<ulong> entering = new List<ulong>();
        private readonly List<ulong> leaving = new List<ulong>();
        private readonly List<ulong> staying = new List<ulong>();
        private readonly List<ObserverAddedArgs> added = new List<ObserverAddedArgs>();
        private readonly List<FailedEntry> failedEntries = new List<FailedEntry>();
        private readonly List<uint> roundObjectIds = new List<uint>();
        private readonly List<uint> everyObjectIds = new List<uint>();
        private readonly HashSet<ulong> candidateSet = new HashSet<ulong>();
        private readonly List<ulong> candidatePeers = new List<ulong>();
        private readonly List<ObjectRow> orderedRows = new List<ObjectRow>();
        private readonly LocalPeer localPeer = new LocalPeer();
        private ushort tickRate = 30;
        private readonly ObjectSpawn spawn = new ObjectSpawn();
        private readonly ObjectSceneSpawn sceneSpawn = new ObjectSceneSpawn();
        private readonly ObjectDespawn despawn = new ObjectDespawn();
        private readonly ObjectOwnerChange ownerChange = new ObjectOwnerChange();
        private readonly ObjectSceneMove sceneMove = new ObjectSceneMove();
        private readonly ObjectParentChange parentChange = new ObjectParentChange();
        private readonly ObjectNestedSpawn nestedSpawn = new ObjectNestedSpawn();
        private readonly Dictionary<ulong, HashSet<uint>> grantedIds = new Dictionary<ulong, HashSet<uint>>();
        private readonly HashSet<uint> reservedIds = new HashSet<uint>();
        private readonly ObjectIdGrant idGrant = new ObjectIdGrant();
        private readonly OwnershipAnswer ownershipAnswer = new OwnershipAnswer();
        private ObjectSpawn predictedSpawn = new ObjectSpawn();
        private OwnershipRequest ownershipRequest = new OwnershipRequest();
        private uint presetObjectId;
        private int predictedSpawnIds;
        private int observerInterval = 15;
        private int roundTick;
        private int roundCursor;
        private int roundShare;
        private bool deciding;

        public ServerObjects(ServerSession session, ObjectProtocol protocol, SpawnSource source)
            : this(session, protocol, source, null)
        {
        }

        public ServerObjects(ServerSession session, ObjectProtocol protocol, SpawnSource source, SceneProtocol sceneProtocol)
        {
            this.session = session ?? throw new ArgumentNullException(nameof(session));
            this.protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            session.SetPeerStartHandler(StartPeer);
            session.OnServerConnectionState += OnServerState;
            session.OnRemoteConnectionState += OnPeerState;
            if (sceneProtocol != null)
            {
                Scenes = new ServerScenes(this, session, sceneProtocol);
            }

            if (protocol.HasPrediction)
            {
                session.Dispatcher.Register(protocol.SpawnCodec.MessageId, OnPredictedSpawn);
                session.Dispatcher.Register(protocol.OwnershipRequestCodec.MessageId, OnOwnershipRequest);
            }
        }

        public event Action<ObjectOwnerChangedArgs> OnOwnerChanged;

        public event Action<ObserverAddedArgs> OnObserverAdded;

        public event Action<uint> OnDespawned;

        public Func<uint, bool> DespawnWithOwner { get; set; }

        public Action<uint> Despawner { get; set; }

        public Func<uint, ulong, bool> Observes { get; set; }

        public Func<uint, HashSet<ulong>, bool> CollectCandidates { get; set; }

        public Func<uint, bool> RebuildsPeriodically { get; set; }

        internal Func<uint, bool> HidesStateFromOthers { get; set; }

        internal bool SpawnShowsOwnerState { get; private set; } = true;

        internal bool OwnerEntered { get; private set; }

        internal Func<ulong, ObjectSpawn, bool, bool> PredictedSpawnRequested { get; set; }

        internal Func<ulong, uint, bool> OwnershipRequested { get; set; }

        public int PredictedSpawnIds
        {
            get => predictedSpawnIds;
            set => predictedSpawnIds = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), "the number of object ids kept for predicted spawns is not negative");
        }

        public int GrantedIdCount(ulong peerId) => grantedIds.TryGetValue(peerId, out HashSet<uint> ids) ? ids.Count : 0;

        public ServerScenes Scenes { get; }

        public ushort TickRate
        {
            get => tickRate;
            set => tickRate = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), "the tick rate is at least one tick per second");
        }

        public PhysicsBackend PhysicsBackend { get; set; } = PhysicsBackend.Rigidbody;

        public int ObserverInterval
        {
            get => observerInterval;
            set => observerInterval = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), "the observer interval is at least one tick");
        }

        public int Count => table.Count;

        internal uint NextObjectId { get; set; } = 1;

        public bool TryGet(uint objectId, out ObjectRow row) => table.TryGet(objectId, out row);

        public IReadOnlyList<uint> ChildrenOf(uint objectId) => table.ChildrenOf(objectId);

        public bool IsObserver(uint objectId, ulong peerId) =>
            observers.TryGetValue(objectId, out ObserverSet peerIds) && peerIds.Contains(peerId);

        public IReadOnlyList<ulong> ObserversOf(uint objectId) =>
            observers.TryGetValue(objectId, out ObserverSet peerIds) ? peerIds : (IReadOnlyList<ulong>)Array.Empty<ulong>();

        public int SendToObservers(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            observers.TryGetValue(objectId, out ObserverSet peerIds) ? session.BroadcastToObject(peerIds, messageId, objectId, behaviourIndex, body) : 0;

        internal int SendToObservers(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body, ulong exceptPeerId) =>
            observers.TryGetValue(objectId, out ObserverSet peerIds) ? session.BroadcastToObject(peerIds, exceptPeerId, messageId, objectId, behaviourIndex, body) : 0;

        internal int SendToObservers(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body, ulong exceptPeerId, ulong alsoExceptPeerId) =>
            observers.TryGetValue(objectId, out ObserverSet peerIds) ? session.BroadcastToObject(peerIds, exceptPeerId, alsoExceptPeerId, messageId, objectId, behaviourIndex, body) : 0;

        public SendResult SendToObserver(ulong peerId, uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body)
        {
            if (session.PeerState(peerId) == ConnectionState.Stopped)
            {
                return SendResult.NotConnected;
            }

            if (!IsObserver(objectId, peerId))
            {
                return SendResult.NotObserver;
            }

            return session.SendToObject(peerId, messageId, objectId, behaviourIndex, body);
        }

        public uint Spawn(uint prefabId, ulong ownerId) => Spawn(prefabId, ownerId, default);

        internal uint SpawnPredicted(uint objectId, uint prefabId, ulong ownerId, NetworkScene scene)
        {
            presetObjectId = objectId;
            try
            {
                return Spawn(prefabId, ownerId, scene);
            }
            finally
            {
                presetObjectId = 0;
            }
        }

        public uint Spawn(uint prefabId, ulong ownerId, NetworkScene scene)
        {
            EnsureNotDeciding();
            EnsureStarted();
            if (prefabId == 0)
            {
                throw new ArgumentException("prefab id 0 means no prefab", nameof(prefabId));
            }

            EnsureValidOwner(ownerId);
            EnsureNetworkScene(scene);
            uint objectId = AllocateObjectId();
            ObserverSet peerIds = DecideObservers(objectId, ownerId, scene);
            var row = new ObjectRow(objectId, prefabId, 0, ownerId, scene);
            EnqueueSpawn(row, peerIds);
            table.Add(row);
            observers.Add(objectId, peerIds);
            return objectId;
        }

        public uint SpawnScene(ulong sceneObjectId, ulong ownerId) => SpawnScene(sceneObjectId, ownerId, default);

        public uint SpawnScene(ulong sceneObjectId, ulong ownerId, NetworkScene scene) => SpawnScene(sceneObjectId, ownerId, scene, 0);

        public uint SpawnScene(ulong sceneObjectId, ulong ownerId, NetworkScene scene, uint parentId)
        {
            EnsureNotDeciding();
            EnsureStarted();
            if (sceneObjectId == 0)
            {
                throw new ArgumentException("scene object id 0 means no scene object", nameof(sceneObjectId));
            }

            if (sceneObjectIds.Contains((scene, sceneObjectId)))
            {
                throw new ArgumentException($"scene object 0x{sceneObjectId:X16} is already spawned in {scene}", nameof(sceneObjectId));
            }

            EnsureValidOwner(ownerId);
            EnsureNetworkScene(scene);
            EnsureNestedParent(parentId, scene);
            uint objectId = AllocateObjectId();
            ObserverSet peerIds = DecideObservers(objectId, ownerId, scene, parentId);
            var row = new ObjectRow(objectId, 0, sceneObjectId, ownerId, scene, parentId, parentId != 0, 0);
            EnqueueSpawn(row, peerIds);
            table.Add(row);
            sceneObjectIds.Add((scene, sceneObjectId));
            observers.Add(objectId, peerIds);
            return objectId;
        }

        public uint SpawnNested(uint parentId, ushort index, ulong ownerId)
        {
            EnsureNotDeciding();
            EnsureStarted();
            if (!table.TryGet(parentId, out ObjectRow parent))
            {
                throw new ArgumentException($"parent {parentId} of the nested object is not spawned on this server", nameof(parentId));
            }

            if (nestedSlots.Contains((parentId, index)))
            {
                throw new ArgumentException($"nested object {index} of object {parentId} is already spawned", nameof(index));
            }

            EnsureValidOwner(ownerId);
            NetworkScene scene = parent.Scene;
            uint objectId = AllocateObjectId();
            ObserverSet peerIds = DecideObservers(objectId, ownerId, scene, parentId);
            var row = new ObjectRow(objectId, 0, 0, ownerId, scene, parentId, true, index);
            EnqueueSpawn(row, peerIds);
            table.Add(row);
            nestedSlots.Add((parentId, index));
            observers.Add(objectId, peerIds);
            return objectId;
        }

        public bool Despawn(uint objectId)
        {
            EnsureNotDeciding();
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                return false;
            }

            DespawnChildren(objectId);
            table.Remove(objectId);
            sceneObjectIds.Remove((row.Scene, row.SceneObjectId));
            if (row.IsNested && row.SceneObjectId == 0)
            {
                nestedSlots.Remove((row.ParentId, row.NestedIndex));
            }
            observers.Remove(objectId, out ObserverSet peerIds);
            despawn.ObjectId = objectId;
            ReadOnlySpan<byte> payload = protocol.DespawnCodec.Encode(despawn).Span;
            foreach (ulong peerId in peerIds)
            {
                session.EnqueueObjectMessage(peerId, protocol.DespawnCodec.MessageId, payload);
            }

            OnDespawned?.Invoke(objectId);
            return true;
        }

        public bool ChangeOwner(uint objectId, ulong ownerId)
        {
            EnsureNotDeciding();
            if (!IsValidOwner(ownerId) || !table.SetOwner(objectId, ownerId, out ulong previousOwnerId))
            {
                return false;
            }

            if (previousOwnerId == ownerId)
            {
                return true;
            }

            ObserverSet peerIds = observers[objectId];
            table.TryGet(objectId, out ObjectRow changed);
            bool previousLeaves;
            try
            {
                previousLeaves = previousOwnerId != 0 && peerIds.Contains(previousOwnerId) && (!InScene(changed.Scene, previousOwnerId) || !ParentAllows(changed, previousOwnerId) || !Decide(objectId, previousOwnerId));
            }
            catch
            {
                table.SetOwner(objectId, previousOwnerId, out _);
                throw;
            }

            bool ownerEnters = ownerId != 0 && !peerIds.Contains(ownerId) && InScene(changed.Scene, ownerId) && ParentAllows(changed, ownerId);
            ownerChange.ObjectId = objectId;
            ownerChange.OwnerId = ownerId;
            ReadOnlySpan<byte> payload = protocol.OwnerChangeCodec.Encode(ownerChange).Span;
            foreach (ulong peerId in peerIds)
            {
                if (!previousLeaves || peerId != previousOwnerId)
                {
                    session.EnqueueObjectMessage(peerId, protocol.OwnerChangeCodec.MessageId, payload);
                }
            }

            if (previousLeaves)
            {
                LeaveSubtree(objectId, previousOwnerId);
            }

            if (ownerEnters)
            {
                entering.Clear();
                entering.Add(ownerId);
                Enter(changed, peerIds, entering);
                EnterChildren(objectId, entering);
            }

            OwnerEntered = ownerEnters;
            try
            {
                OnOwnerChanged?.Invoke(new ObjectOwnerChangedArgs(objectId, previousOwnerId, ownerId));
            }
            finally
            {
                OwnerEntered = false;
            }

            FinishEntries();
            return true;
        }

        public bool CanMoveToScene(uint objectId, NetworkScene scene, out NetworkScene previousScene)
        {
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                previousScene = default;
                return false;
            }

            if (row.SceneObjectId != 0)
            {
                throw new ArgumentException($"scene object 0x{row.SceneObjectId:X16} stays in the scene it belongs to; only prefab objects move between scenes", nameof(objectId));
            }

            if (row.ParentId != 0)
            {
                throw new ArgumentException($"object {objectId} has parent {row.ParentId}; it moves with its parent, or move it after setting no parent", nameof(objectId));
            }

            EnsureNetworkScene(scene);
            previousScene = row.Scene;
            return true;
        }

        public bool MoveToScene(uint objectId, NetworkScene scene, uint tick)
        {
            EnsureNotDeciding();
            if (!CanMoveToScene(objectId, scene, out NetworkScene previousScene))
            {
                return false;
            }

            if (previousScene == scene)
            {
                return true;
            }

            try
            {
                MoveOne(objectId, scene, previousScene, tick, true);
            }
            finally
            {
                FinishEntries();
            }

            return true;
        }

        public bool CanSetParent(uint objectId, uint parentId, out uint previousParentId)
        {
            if (!table.TryGet(objectId, out ObjectRow row))
            {
                previousParentId = 0;
                return false;
            }

            if (row.SceneObjectId != 0)
            {
                throw new ArgumentException($"scene object 0x{row.SceneObjectId:X16} cannot have a parent; only prefab objects do", nameof(objectId));
            }

            if (row.IsNested)
            {
                throw new ArgumentException($"object {objectId} is nested under object {row.ParentId} and stays there", nameof(objectId));
            }

            if (parentId != 0)
            {
                if (!table.TryGet(parentId, out ObjectRow parent))
                {
                    throw new ArgumentException($"parent {parentId} is not spawned on this server", nameof(parentId));
                }

                if (table.IsInSubtree(parentId, objectId))
                {
                    throw new ArgumentException($"parent {parentId} is object {objectId} or one of its children", nameof(parentId));
                }

                if (parent.Scene != row.Scene)
                {
                    throw new ArgumentException($"parent {parentId} is in {parent.Scene} and object {objectId} is in {row.Scene}; move the object into the parent's scene first", nameof(parentId));
                }
            }

            previousParentId = row.ParentId;
            return true;
        }

        public bool SetParent(uint objectId, uint parentId, uint tick)
        {
            EnsureNotDeciding();
            if (!CanSetParent(objectId, parentId, out uint previousParentId))
            {
                return false;
            }

            if (previousParentId == parentId)
            {
                return true;
            }

            table.SetParent(objectId, parentId, out _);
            table.TryGet(objectId, out ObjectRow row);
            ObserverSet peerIds = observers[objectId];
            entering.Clear();
            leaving.Clear();
            staying.Clear();
            if (session.State == ServerState.Started)
            {
                CollectStartedPeers();
                try
                {
                    foreach (ulong peerId in CandidatesOf(row, peerIds))
                    {
                        bool observes = Observed(row, peerId);
                        bool present = peerIds.Contains(peerId);
                        if (observes && present)
                        {
                            staying.Add(peerId);
                        }
                        else if (observes)
                        {
                            entering.Add(peerId);
                        }
                        else if (present)
                        {
                            leaving.Add(peerId);
                        }
                    }
                }
                catch
                {
                    table.SetParent(objectId, previousParentId, out _);
                    throw;
                }
            }

            parentChange.ObjectId = objectId;
            parentChange.ParentId = parentId;
            parentChange.Tick = tick;
            ReadOnlySpan<byte> payload = protocol.ParentChangeCodec.Encode(parentChange).Span;
            foreach (ulong peerId in staying)
            {
                session.EnqueueObjectMessage(peerId, protocol.ParentChangeCodec.MessageId, payload);
            }

            foreach (ulong peerId in leaving)
            {
                LeaveSubtree(objectId, peerId);
            }

            try
            {
                Enter(row, peerIds, entering);
                EnterChildren(objectId, entering);
            }
            finally
            {
                staying.Clear();
                FinishEntries();
            }

            return true;
        }

        public bool RebuildObservers(uint objectId)
        {
            EnsureNotDeciding();
            if (session.State != ServerState.Started || !table.TryGet(objectId, out ObjectRow row))
            {
                return false;
            }

            CollectStartedPeers();
            try
            {
                Rebuild(row, true);
            }
            finally
            {
                FinishEntries();
            }

            return true;
        }

        internal bool PeerStarted(ulong peerId) =>
            session.State == ServerState.Started && session.PeerState(peerId) == ConnectionState.Started;

        internal void RebuildPairs(List<uint> objectIds, ulong peerId)
        {
            EnsureNotDeciding();
            startedPeers.Clear();
            startedPeers.Add(peerId);
            try
            {
                foreach (uint objectId in objectIds)
                {
                    if (table.TryGet(objectId, out ObjectRow row))
                    {
                        Rebuild(row, false);
                    }
                }
            }
            finally
            {
                FinishEntries();
            }
        }

        public void RebuildObserversOfPeer(ulong peerId)
        {
            EnsureNotDeciding();
            if (session.State != ServerState.Started || session.PeerState(peerId) != ConnectionState.Started)
            {
                return;
            }

            startedPeers.Clear();
            startedPeers.Add(peerId);
            RebuildEvery(false);
        }

        public void RebuildObservers()
        {
            EnsureNotDeciding();
            if (session.State != ServerState.Started)
            {
                return;
            }

            CollectStartedPeers();
            RebuildEvery(true);
        }

        public void RebuildObserversRound()
        {
            EnsureNotDeciding();
            if (session.State != ServerState.Started)
            {
                return;
            }

            if (roundTick >= observerInterval)
            {
                roundTick = 0;
            }

            if (roundTick == 0)
            {
                roundObjectIds.Clear();
                table.CopyIdsTo(roundObjectIds);
                Func<uint, bool> periodic = RebuildsPeriodically;
                if (periodic != null)
                {
                    int kept = 0;
                    for (int index = 0; index < roundObjectIds.Count; index++)
                    {
                        if (periodic(roundObjectIds[index]))
                        {
                            roundObjectIds[kept++] = roundObjectIds[index];
                        }
                    }

                    roundObjectIds.RemoveRange(kept, roundObjectIds.Count - kept);
                }

                roundCursor = 0;
                roundShare = (roundObjectIds.Count + observerInterval - 1) / observerInterval;
            }

            roundTick++;
            if (roundCursor >= roundObjectIds.Count)
            {
                return;
            }

            CollectStartedPeers();
            int end = Math.Min(roundCursor + roundShare, roundObjectIds.Count);
            try
            {
                while (roundCursor < end)
                {
                    uint objectId = roundObjectIds[roundCursor++];
                    if (table.TryGet(objectId, out ObjectRow row))
                    {
                        Rebuild(row, true);
                    }
                }
            }
            finally
            {
                FinishEntries();
            }
        }

        internal void DespawnScene(NetworkScene scene)
        {
            var inScene = new List<uint>();
            foreach (ObjectRow row in table)
            {
                if (row.Scene == scene && row.ParentId == 0)
                {
                    inScene.Add(row.ObjectId);
                }
            }

            for (int index = inScene.Count - 1; index >= 0; index--)
            {
                uint objectId = inScene[index];
                if (!table.Contains(objectId))
                {
                    continue;
                }

                if (Despawner != null)
                {
                    Despawner(objectId);
                }
                else
                {
                    Despawn(objectId);
                }
            }
        }

        private void RebuildEvery(bool everyPeer)
        {
            everyObjectIds.Clear();
            table.CopyIdsTo(everyObjectIds);
            try
            {
                foreach (uint objectId in everyObjectIds)
                {
                    if (table.TryGet(objectId, out ObjectRow row))
                    {
                        Rebuild(row, everyPeer);
                    }
                }
            }
            finally
            {
                everyObjectIds.Clear();
                FinishEntries();
            }
        }

        private void Rebuild(ObjectRow row, bool everyPeer)
        {
            ObserverSet peerIds = observers[row.ObjectId];
            entering.Clear();
            leaving.Clear();
            foreach (ulong peerId in everyPeer ? CandidatesOf(row, peerIds) : startedPeers)
            {
                bool observes = Observed(row, peerId);
                bool present = peerIds.Contains(peerId);
                if (observes && !present)
                {
                    entering.Add(peerId);
                }
                else if (!observes && present)
                {
                    leaving.Add(peerId);
                }
            }

            foreach (ulong peerId in leaving)
            {
                LeaveSubtree(row.ObjectId, peerId);
            }

            Enter(row, peerIds, entering);
            EnterChildren(row.ObjectId, entering);
        }

        private void MoveOne(uint objectId, NetworkScene scene, NetworkScene previousScene, uint tick, bool root)
        {
            table.SetScene(objectId, scene, out _);
            table.TryGet(objectId, out ObjectRow moved);
            ObserverSet peerIds = observers[objectId];
            entering.Clear();
            leaving.Clear();
            staying.Clear();
            if (session.State == ServerState.Started)
            {
                CollectStartedPeers();
                try
                {
                    foreach (ulong peerId in CandidatesOf(moved, peerIds))
                    {
                        bool observes = Observed(moved, peerId);
                        bool present = peerIds.Contains(peerId);
                        if (observes && present)
                        {
                            staying.Add(peerId);
                        }
                        else if (observes)
                        {
                            entering.Add(peerId);
                        }
                        else if (present)
                        {
                            leaving.Add(peerId);
                        }
                    }
                }
                catch when (root)
                {
                    table.SetScene(objectId, previousScene, out _);
                    throw;
                }
            }

            sceneMove.ObjectId = objectId;
            sceneMove.Scene = scene.Id;
            sceneMove.Tick = tick;
            ReadOnlySpan<byte> payload = protocol.SceneMoveCodec.Encode(sceneMove).Span;
            foreach (ulong peerId in staying)
            {
                session.EnqueueObjectMessage(peerId, protocol.SceneMoveCodec.MessageId, payload);
            }

            foreach (ulong peerId in leaving)
            {
                LeaveSubtree(objectId, peerId);
            }

            Enter(moved, peerIds, entering);
            staying.Clear();
            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            if (children.Count == 0)
            {
                return;
            }

            foreach (uint childId in new List<uint>(children))
            {
                MoveOne(childId, scene, previousScene, tick, false);
            }
        }

        private bool Observed(ObjectRow row, ulong peerId) =>
            InScene(row.Scene, peerId) && ParentAllows(row, peerId) && (peerId == row.OwnerId || Decide(row.ObjectId, peerId));

        private bool ParentAllows(ObjectRow row, ulong peerId) => row.ParentId == 0 || IsObserver(row.ParentId, peerId);

        private void LeaveSubtree(uint objectId, ulong peerId)
        {
            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            if (children.Count > 0)
            {
                foreach (uint childId in new List<uint>(children))
                {
                    if (IsObserver(childId, peerId))
                    {
                        LeaveSubtree(childId, peerId);
                    }
                }
            }

            if (observers.TryGetValue(objectId, out ObserverSet peerIds) && peerIds.Contains(peerId))
            {
                peerIds.Remove(peerId);
                SendDespawn(objectId, peerId);
            }
        }

        private void EnterChildren(uint objectId, List<ulong> peers)
        {
            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            if (children.Count == 0 || peers.Count == 0)
            {
                return;
            }

            foreach (uint childId in new List<uint>(children))
            {
                if (!table.TryGet(childId, out ObjectRow child))
                {
                    continue;
                }

                ObserverSet childPeers = observers[childId];
                var childEntering = new List<ulong>();
                foreach (ulong peerId in peers)
                {
                    if (!childPeers.Contains(peerId) && Observed(child, peerId))
                    {
                        childEntering.Add(peerId);
                    }
                }

                Enter(child, childPeers, childEntering);
                childEntering.RemoveAll(peerId => !childPeers.Contains(peerId));
                EnterChildren(childId, childEntering);
            }
        }

        private void DespawnChildren(uint objectId)
        {
            IReadOnlyList<uint> children = table.ChildrenOf(objectId);
            if (children.Count == 0)
            {
                return;
            }

            List<uint> copy = new List<uint>(children);
            for (int index = copy.Count - 1; index >= 0; index--)
            {
                uint childId = copy[index];
                if (!table.Contains(childId))
                {
                    continue;
                }

                if (Despawner != null)
                {
                    Despawner(childId);
                }
                else
                {
                    Despawn(childId);
                }
            }
        }

        private void CollectOrderedRows()
        {
            orderedRows.Clear();
            foreach (ObjectRow row in table)
            {
                if (row.ParentId == 0)
                {
                    AddWithChildren(row);
                }
            }
        }

        private void AddWithChildren(ObjectRow row)
        {
            orderedRows.Add(row);
            foreach (uint childId in table.ChildrenOf(row.ObjectId))
            {
                if (table.TryGet(childId, out ObjectRow child))
                {
                    AddWithChildren(child);
                }
            }
        }

        private List<ulong> CandidatesOf(ObjectRow row, ObserverSet peerIds)
        {
            candidateSet.Clear();
            if (CollectCandidates == null || !CollectCandidates(row.ObjectId, candidateSet))
            {
                return startedPeers;
            }

            candidatePeers.Clear();
            foreach (ulong peerId in candidateSet)
            {
                if (session.PeerState(peerId) == ConnectionState.Started)
                {
                    candidatePeers.Add(peerId);
                }
            }

            if (row.OwnerId != 0 && !candidateSet.Contains(row.OwnerId) && session.PeerState(row.OwnerId) == ConnectionState.Started)
            {
                candidatePeers.Add(row.OwnerId);
            }

            foreach (ulong peerId in peerIds)
            {
                if (!candidateSet.Contains(peerId) && peerId != row.OwnerId)
                {
                    candidatePeers.Add(peerId);
                }
            }

            return candidatePeers;
        }

        private void Enter(ObjectRow row, ObserverSet peerIds, List<ulong> peers)
        {
            if (peers.Count == 0)
            {
                return;
            }

            uint messageId = SpawnMessageIdOf(row);
            bool hides = HidesState(row);
            try
            {
                if (hides && row.OwnerId != 0 && peers.Contains(row.OwnerId))
                {
                    session.EnqueueObjectMessage(row.OwnerId, messageId, EncodeSpawn(row, true));
                }

                ReadOnlySpan<byte> payload = EncodeSpawn(row, !hides);
                foreach (ulong peerId in peers)
                {
                    if (!hides || peerId != row.OwnerId)
                    {
                        session.EnqueueObjectMessage(peerId, messageId, payload);
                    }
                }
            }
            catch (Exception exception)
            {
                foreach (ulong peerId in peers)
                {
                    failedEntries.Add(new FailedEntry(peerId, messageId, exception));
                }

                return;
            }

            foreach (ulong peerId in peers)
            {
                peerIds.Add(peerId);
                added.Add(new ObserverAddedArgs(row.ObjectId, peerId));
            }
        }

        private void EnqueueSpawn(ObjectRow row, ObserverSet peerIds)
        {
            uint messageId = SpawnMessageIdOf(row);
            bool hides = HidesState(row);
            if (hides && row.OwnerId != 0 && peerIds.Contains(row.OwnerId))
            {
                session.EnqueueObjectMessage(row.OwnerId, messageId, EncodeSpawn(row, true));
            }

            ReadOnlySpan<byte> payload = EncodeSpawn(row, !hides);
            foreach (ulong peerId in peerIds)
            {
                if (!hides || peerId != row.OwnerId)
                {
                    session.EnqueueObjectMessage(peerId, messageId, payload);
                }
            }
        }

        private bool HidesState(ObjectRow row) => HidesStateFromOthers != null && HidesStateFromOthers(row.ObjectId);

        private ReadOnlySpan<byte> EncodeSpawn(ObjectRow row, bool showsOwnerState)
        {
            SpawnShowsOwnerState = showsOwnerState;
            try
            {
                return EncodeSpawn(row);
            }
            finally
            {
                SpawnShowsOwnerState = true;
            }
        }

        private void FinishEntries()
        {
            if (added.Count > 0 && OnObserverAdded != null)
            {
                foreach (ObserverAddedArgs args in added)
                {
                    OnObserverAdded(args);
                }
            }

            added.Clear();
            if (failedEntries.Count == 0)
            {
                return;
            }

            FailedEntry[] failures = failedEntries.ToArray();
            failedEntries.Clear();
            foreach (FailedEntry failure in failures)
            {
                session.EndPeerByHandler(failure.PeerId, failure.MessageId, failure.Exception);
            }
        }

        private uint SpawnMessageIdOf(ObjectRow row)
        {
            if (row.SceneObjectId != 0)
            {
                return protocol.SceneSpawnCodec.MessageId;
            }

            return row.IsNested ? protocol.NestedSpawnCodec.MessageId : protocol.SpawnCodec.MessageId;
        }

        private ReadOnlySpan<byte> EncodeSpawn(ObjectRow row)
        {
            if (row.IsNested && row.SceneObjectId == 0)
            {
                WriteNestedSpawn(row.ObjectId, row.ParentId, row.NestedIndex, row.OwnerId);
                return protocol.NestedSpawnCodec.Encode(nestedSpawn).Span;
            }

            if (row.SceneObjectId != 0)
            {
                WriteSceneSpawn(row.ObjectId, row.Scene, row.SceneObjectId, row.OwnerId, row.ParentId);
                return protocol.SceneSpawnCodec.Encode(sceneSpawn).Span;
            }

            WriteSpawn(row.ObjectId, row.PrefabId, row.OwnerId, row.Scene, row.ParentId);
            return protocol.SpawnCodec.Encode(spawn).Span;
        }

        private void SendDespawn(uint objectId, ulong peerId)
        {
            despawn.ObjectId = objectId;
            session.EnqueueObjectMessage(peerId, protocol.DespawnCodec.MessageId, protocol.DespawnCodec.Encode(despawn).Span);
        }

        private ObserverSet DecideObservers(uint objectId, ulong ownerId, NetworkScene scene) => DecideObservers(objectId, ownerId, scene, 0);

        private ObserverSet DecideObservers(uint objectId, ulong ownerId, NetworkScene scene, uint parentId)
        {
            CollectStartedPeers();
            var peerIds = new ObserverSet(startedPeers.Count);
            foreach (ulong peerId in startedPeers)
            {
                if (InScene(scene, peerId) && (parentId == 0 || IsObserver(parentId, peerId)) && (peerId == ownerId || Decide(objectId, peerId)))
                {
                    peerIds.Add(peerId);
                }
            }

            return peerIds;
        }

        internal bool PeerHasScene(NetworkScene scene, ulong peerId) => InScene(scene, peerId);

        private bool InScene(NetworkScene scene, ulong peerId) =>
            scene == default || (Scenes != null && Scenes.HasLoaded(peerId, scene));

        private void EnsureNestedParent(uint parentId, NetworkScene scene)
        {
            if (parentId == 0)
            {
                return;
            }

            if (!table.TryGet(parentId, out ObjectRow parent))
            {
                throw new ArgumentException($"parent {parentId} of the nested object is not spawned on this server", nameof(parentId));
            }

            if (parent.Scene != scene)
            {
                throw new ArgumentException($"parent {parentId} is in {parent.Scene}, not in {scene}", nameof(parentId));
            }
        }

        private void EnsureNetworkScene(NetworkScene scene)
        {
            if (scene != default && (Scenes == null || !Scenes.Contains(scene)))
            {
                throw new ArgumentException($"{scene} is not a network scene", nameof(scene));
            }
        }

        private bool Decide(uint objectId, ulong peerId)
        {
            Func<uint, ulong, bool> observes = Observes;
            if (observes == null)
            {
                return true;
            }

            deciding = true;
            try
            {
                return observes(objectId, peerId);
            }
            finally
            {
                deciding = false;
            }
        }

        private void CollectStartedPeers()
        {
            startedPeers.Clear();
            session.CopyStartedPeerIds(startedPeers);
        }

        private bool StartPeer(ulong peerId, out uint failedMessageId, out Exception exception)
        {
            localPeer.PeerId = peerId;
            localPeer.TickRate = tickRate;
            localPeer.PhysicsBackend = (byte)PhysicsBackend;
            session.EnqueueObjectMessage(peerId, protocol.LocalPeerCodec.MessageId, protocol.LocalPeerCodec.Encode(localPeer).Span);
            GrantIds(peerId, predictedSpawnIds);
            Scenes?.StartPeer(peerId);
            added.Clear();
            CollectOrderedRows();
            foreach (ObjectRow row in orderedRows)
            {
                bool observes;
                try
                {
                    observes = Observed(row, peerId);
                }
                catch
                {
                    added.Clear();
                    RemoveFromEverySet(peerId);
                    throw;
                }

                if (!observes)
                {
                    continue;
                }

                uint messageId = SpawnMessageIdOf(row);
                ReadOnlySpan<byte> payload;
                try
                {
                    payload = EncodeSpawn(row, !HidesState(row) || peerId == row.OwnerId);
                }
                catch (Exception thrown)
                {
                    added.Clear();
                    failedMessageId = messageId;
                    exception = thrown;
                    return false;
                }

                session.EnqueueObjectMessage(peerId, messageId, payload);
                observers[row.ObjectId].Add(peerId);
                added.Add(new ObserverAddedArgs(row.ObjectId, peerId));
            }

            FinishEntries();
            failedMessageId = 0;
            exception = null;
            return true;
        }

        private void WriteSpawn(uint objectId, uint prefabId, ulong ownerId, NetworkScene scene, uint parentId)
        {
            SpawnData data = source(objectId);
            spawn.ObjectId = objectId;
            spawn.PrefabId = prefabId;
            spawn.PrefabFingerprint = data.PrefabFingerprint;
            spawn.OwnerId = ownerId;
            spawn.Scene = scene.Id;
            spawn.ParentId = parentId;
            SpawnTransform.Pack(data, spawn);
        }

        private void WriteNestedSpawn(uint objectId, uint parentId, ushort index, ulong ownerId)
        {
            SpawnData data = source(objectId);
            nestedSpawn.ObjectId = objectId;
            nestedSpawn.ParentId = parentId;
            nestedSpawn.Index = index;
            nestedSpawn.OwnerId = ownerId;
            SpawnTransform.Pack(data, nestedSpawn);
        }

        private void WriteSceneSpawn(uint objectId, NetworkScene scene, ulong sceneObjectId, ulong ownerId, uint parentId)
        {
            SpawnData data = source(objectId);
            sceneSpawn.ObjectId = objectId;
            sceneSpawn.Scene = scene.Id;
            sceneSpawn.SceneObjectId = sceneObjectId;
            sceneSpawn.Fingerprint = data.PrefabFingerprint;
            sceneSpawn.OwnerId = ownerId;
            sceneSpawn.ParentId = parentId;
            SpawnTransform.Pack(data, sceneSpawn);
        }

        private bool IsValidOwner(ulong ownerId) =>
            ownerId == 0 || session.PeerState(ownerId) == ConnectionState.Started;

        private void EnsureValidOwner(ulong ownerId)
        {
            if (!IsValidOwner(ownerId))
            {
                throw new ArgumentException($"owner {ownerId} is not a started peer", nameof(ownerId));
            }
        }

        internal void EnsureNotDeciding()
        {
            if (deciding)
            {
                throw new InvalidOperationException("the observer rule is running; it cannot spawn, despawn, change owners or rebuild observers");
            }
        }

        private void OnPeerState(ConnectionStateArgs args)
        {
            if (args.State != ConnectionState.Stopped || session.State != ServerState.Started)
            {
                return;
            }

            RemoveFromEverySet(args.PeerId);
            ForgetGrantedIds(args.PeerId);
            ownedByLeavingPeer.Clear();
            foreach (ObjectRow row in table)
            {
                if (row.OwnerId == args.PeerId)
                {
                    ownedByLeavingPeer.Add(row.ObjectId);
                }
            }

            for (int index = ownedByLeavingPeer.Count - 1; index >= 0; index--)
            {
                uint objectId = ownedByLeavingPeer[index];
                if (!table.TryGet(objectId, out ObjectRow row) || row.OwnerId != args.PeerId || DespawnsWithLeavingAncestor(row, args.PeerId))
                {
                    continue;
                }

                if (DespawnWithOwner?.Invoke(objectId) ?? true)
                {
                    if (Despawner != null)
                    {
                        Despawner(objectId);
                    }
                    else
                    {
                        Despawn(objectId);
                    }
                }
                else
                {
                    ChangeOwner(objectId, 0);
                }
            }
        }

        private bool DespawnsWithLeavingAncestor(ObjectRow row, ulong peerId)
        {
            uint ancestorId = row.ParentId;
            for (int depth = 0; ancestorId != 0 && depth <= table.Count; depth++)
            {
                if (!table.TryGet(ancestorId, out ObjectRow ancestor))
                {
                    return false;
                }

                if (ancestor.OwnerId == peerId && (DespawnWithOwner?.Invoke(ancestorId) ?? true))
                {
                    return true;
                }

                ancestorId = ancestor.ParentId;
            }

            return false;
        }

        private void RemoveFromEverySet(ulong peerId)
        {
            foreach (ObserverSet peerIds in observers.Values)
            {
                peerIds.Remove(peerId);
            }
        }

        private void EnsureStarted()
        {
            if (session.State != ServerState.Started)
            {
                throw new InvalidOperationException("the server session is not started");
            }
        }

        private uint AllocateObjectId()
        {
            if (presetObjectId != 0)
            {
                uint preset = presetObjectId;
                presetObjectId = 0;
                return preset;
            }

            for (uint tried = 0; tried < uint.MaxValue; tried++)
            {
                uint candidate = NextObjectId;
                NextObjectId = candidate == uint.MaxValue ? 1 : candidate + 1;
                if (!table.Contains(candidate) && !reservedIds.Contains(candidate))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException("every object id is in use");
        }

        private void GrantIds(ulong peerId, int count)
        {
            if (!protocol.HasPrediction || count <= 0)
            {
                return;
            }

            if (!grantedIds.TryGetValue(peerId, out HashSet<uint> ids))
            {
                ids = new HashSet<uint>();
                grantedIds.Add(peerId, ids);
            }

            idGrant.Ids.Clear();
            for (int index = 0; index < count; index++)
            {
                uint objectId = AllocateObjectId();
                reservedIds.Add(objectId);
                ids.Add(objectId);
                idGrant.Ids.Add(objectId);
            }

            session.EnqueueObjectMessage(peerId, protocol.IdGrantCodec.MessageId, protocol.IdGrantCodec.Encode(idGrant).Span);
        }

        private void ForgetGrantedIds(ulong peerId)
        {
            if (!grantedIds.Remove(peerId, out HashSet<uint> ids))
            {
                return;
            }

            foreach (uint objectId in ids)
            {
                reservedIds.Remove(objectId);
            }
        }

        private void OnPredictedSpawn(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            try
            {
                protocol.SpawnCodec.Decode(payload, ref predictedSpawn);
            }
            catch (MessageDecodeException)
            {
                return;
            }

            uint objectId = predictedSpawn.ObjectId;
            bool granted = grantedIds.TryGetValue(peerId, out HashSet<uint> ids) && ids.Remove(objectId);
            if (granted)
            {
                reservedIds.Remove(objectId);
            }

            bool accepted = false;
            try
            {
                accepted = PredictedSpawnRequested != null && PredictedSpawnRequested(peerId, predictedSpawn, granted);
            }
            finally
            {
                if (!accepted)
                {
                    despawn.ObjectId = objectId;
                    session.EnqueueObjectMessage(peerId, protocol.DespawnCodec.MessageId, protocol.DespawnCodec.Encode(despawn).Span);
                }

                if (granted && session.PeerState(peerId) == ConnectionState.Started)
                {
                    GrantIds(peerId, 1);
                }
            }
        }

        private void OnOwnershipRequest(ulong peerId, ReadOnlyMemory<byte> payload)
        {
            try
            {
                protocol.OwnershipRequestCodec.Decode(payload, ref ownershipRequest);
            }
            catch (MessageDecodeException)
            {
                return;
            }

            uint objectId = ownershipRequest.ObjectId;
            bool accepted = false;
            try
            {
                accepted = OwnershipRequested != null && OwnershipRequested(peerId, objectId);
            }
            finally
            {
                if (session.PeerState(peerId) == ConnectionState.Started)
                {
                    ownershipAnswer.ObjectId = objectId;
                    ownershipAnswer.Accepted = accepted;
                    session.EnqueueObjectMessage(peerId, protocol.OwnershipAnswerCodec.MessageId, protocol.OwnershipAnswerCodec.Encode(ownershipAnswer).Span);
                }
            }
        }

        private void OnServerState(ServerConnectionStateArgs args)
        {
            if (args.State == ServerState.Stopped)
            {
                table.Clear();
                sceneObjectIds.Clear();
                nestedSlots.Clear();
                observers.Clear();
                roundObjectIds.Clear();
                roundTick = 0;
                roundCursor = 0;
                NextObjectId = 1;
                grantedIds.Clear();
                reservedIds.Clear();
            }
        }

        private readonly struct FailedEntry
        {
            public FailedEntry(ulong peerId, uint messageId, Exception exception)
            {
                PeerId = peerId;
                MessageId = messageId;
                Exception = exception;
            }

            public ulong PeerId { get; }

            public uint MessageId { get; }

            public Exception Exception { get; }
        }
    }
}
