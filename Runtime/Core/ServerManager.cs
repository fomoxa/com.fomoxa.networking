using System;
using System.Collections.Generic;
using Fomoxa.Net;
using Fomoxa.Net.Transports;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking
{
    public sealed class ServerManager
    {
        private readonly ITransportFactory transport;
        private readonly int loopbackCapacity;
        private readonly ServerSession session;
        private readonly MessageChannels channels;
        private readonly StateProtocol stateProtocol;
        private readonly IServerSceneHost sceneHost;
        private readonly NetworkLog log;
        private IServerAuthenticator authenticator;

        internal ServerManager(
            Schema schema,
            SessionLimits limits,
            SessionConfig sessionConfig,
            SessionProtocol protocol,
            ObjectProtocol objectProtocol,
            StateProtocol stateProtocol,
            TransformProtocol transformProtocol,
            SceneProtocol sceneProtocol,
            ClockProtocol clockProtocol,
            InputProtocol inputProtocol,
            RpcMessageIds rpcIds,
            ITransportFactory transport,
            int loopbackCapacity,
            IServerEntityBackend entityBackend,
            IServerSceneHost sceneHost,
            NetworkLog log)
        {
            this.transport = transport;
            this.loopbackCapacity = loopbackCapacity;
            this.sceneHost = sceneHost;
            this.log = log;
            EntityBackend = entityBackend;
            channels = protocol.Channels;
            this.stateProtocol = stateProtocol;
            RpcIds = rpcIds;
            Dispatcher = new MessageDispatcher(schema);
            session = new ServerSession(schema, sessionConfig, limits, Dispatcher, protocol);
            session.OnHandlerException += RaiseHandlerException;
            Authentication = new ServerAuthentication(session);
            Objects = new ServerObjects(session, objectProtocol, objectId => Entities.ReadSpawnData(objectId), sceneProtocol);
            Clock = new ServerClock(session, clockProtocol);
            Inputs = new ServerInputs(session, Objects, inputProtocol, Clock);
            Entities = new ServerEntities(this, session, Objects, Inputs, Dispatcher, channels, stateProtocol, inputProtocol, transformProtocol, rpcIds, entityBackend, log);
            Inputs.OnInputRejected += RaiseInputRejected;
            Entities.OnServerRpcRejected += RaiseServerRpcRejected;
            Scenes = new NetworkScenes(this);
            SceneContent = new ServerSceneContent(session, Objects.Scenes, Entities, sceneHost, log);
            SceneContent.OnLoaded += scene => OnNetworkSceneReady?.Invoke(scene);
            SceneContent.OnLoaded += Scenes.RaiseLoaded;
            SceneContent.OnLoadFailed += (scene, exception) => OnNetworkSceneFailed?.Invoke(scene);
            SceneContent.OnLoadFailed += Scenes.RaiseLoadFailed;
            SceneContent.OnUnloaded += Scenes.RaiseUnloaded;
        }

        public event Action<ServerConnectionStateArgs> OnServerConnectionState
        {
            add => session.OnServerConnectionState += value;
            remove => session.OnServerConnectionState -= value;
        }

        public event Action<ConnectionStateArgs> OnRemoteConnectionState
        {
            add => session.OnRemoteConnectionState += value;
            remove => session.OnRemoteConnectionState -= value;
        }

        public event Action<SendDroppedArgs> OnSendDropped
        {
            add => session.OnSendDropped += value;
            remove => session.OnSendDropped -= value;
        }

        public event Action<ReceiveDroppedArgs> OnReceiveDropped
        {
            add => session.OnReceiveDropped += value;
            remove => session.OnReceiveDropped -= value;
        }

        public event Action<HandlerExceptionArgs> OnHandlerException;

        public event Action<InputRejectedArgs> OnInputRejected;

        public event Action<ServerRpcRejectedArgs> OnServerRpcRejected;

        public MessageDispatcher Dispatcher { get; }

        public ServerState State => session.State;

        public bool HasRtt(ulong peerId) => Clock.HasRtt(peerId);

        public TimeSpan RttOf(ulong peerId) => Clock.RttOf(peerId);

        public int DroppedInputsOf(ulong peerId) => Inputs.DroppedOf(peerId);

        public long DroppedInputs => Inputs.TotalDropped;

        public int PeerCount => session.PeerCount;

        public PeerIds StartedPeers => session.StartedPeers;

        public ServerTrafficStatistics Statistics => session.Statistics;

        public int FrameBudgetOf(ulong peerId) => session.FrameBudgetOf(peerId);

        public bool ArrivedOverWebSocket(ulong peerId) => session.ArrivedOverWebSocket(peerId);

        public ushort Port { get; private set; }

        public IReadOnlyDictionary<uint, INetworkEntity> Spawned => Entities.Representations;

        public IObserverRule ObserverRule
        {
            get => Entities.ObserverRule;
            set => Entities.ObserverRule = value;
        }

        public ObserverGroups Groups => Entities.Groups;

        public Func<ulong, INetworkEntity, bool> PredictedSpawnFilter
        {
            get => Entities.PredictedSpawnFilter;
            set => Entities.PredictedSpawnFilter = value;
        }

        public Func<ulong, INetworkEntity, bool> OwnershipRequestFilter
        {
            get => Entities.OwnershipRequestFilter;
            set => Entities.OwnershipRequestFilter = value;
        }

        public IServerAuthenticator Authenticator
        {
            get => authenticator;
            set
            {
                if (session.State != ServerState.Stopped)
                {
                    throw new InvalidOperationException("the authenticator can only change while the server is stopped");
                }

                Dispatcher.ClearAuthentication();
                authenticator = null;
                session.SetAuthenticatingHandler(null);
                if (value == null)
                {
                    return;
                }

                try
                {
                    value.RegisterServer(Authentication);
                }
                catch
                {
                    Dispatcher.ClearAuthentication();
                    throw;
                }

                authenticator = value;
                session.SetAuthenticatingHandler(value.OnServerAuthenticating);
            }
        }

        internal ServerAuthentication Authentication { get; }

        public NetworkScenes Scenes { get; }

        public int ObserverInterval
        {
            get => Objects.ObserverInterval;
            set => Objects.ObserverInterval = value;
        }

        internal LoopbackListener LocalListener { get; private set; }

        internal RpcMessageIds RpcIds { get; }

        internal ServerObjects Objects { get; }

        internal ServerClock Clock { get; }

        internal ServerInputs Inputs { get; }

        internal InputRules InputRules
        {
            get => Entities.InputRules;
            set => Entities.InputRules = value;
        }

        internal ServerEntities Entities { get; }

        internal ServerSceneContent SceneContent { get; }

        internal IServerEntityBackend EntityBackend { get; }

        internal IServerSceneHost SceneHost => sceneHost;

        internal event Action<NetworkScene> OnNetworkSceneReady;

        internal event Action<NetworkScene> OnNetworkSceneFailed;

        public ConnectionState PeerState(ulong peerId) => session.PeerState(peerId);

        public void StartConnection(ushort port)
        {
            if (session.State != ServerState.Stopped)
            {
                throw new InvalidOperationException("the server is already running");
            }

            IListenerTransport network = transport.CreateListener(port, out ushort boundPort);
            var localListener = new LoopbackListener(loopbackCapacity);
            LocalListener = localListener;
            Port = boundPort;
            var listener = new CompositeListener(new[] { network, localListener }, new[] { transport.FrameBudget, transport.FrameBudget });
            listener.LogIPv4Only(log);
            session.Start(listener);
            session.LocalListenerIndex = 1;
            SpawnSceneObjects();
        }

        public void StopConnection()
        {
            session.Stop();
            LocalListener = null;
            Port = 0;
        }

        public SendResult Send(ulong peerId, uint messageId, ReadOnlySpan<byte> payload) =>
            session.Send(peerId, messageId, payload);

        public SendResult Send<T>(ulong peerId, IMessageCodec<T> codec, T value)
        {
            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            return session.Send(peerId, codec.MessageId, codec.Encode(value).Span);
        }

        public SendResult SendToObject(ulong peerId, uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            session.SendToObject(peerId, messageId, objectId, behaviourIndex, body);

        public int Broadcast(uint messageId, ReadOnlySpan<byte> payload) => session.Broadcast(messageId, payload);

        public int Broadcast<T>(IMessageCodec<T> codec, T value)
        {
            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            return session.Broadcast(codec.MessageId, codec.Encode(value).Span);
        }

        public void Disconnect(ulong peerId) => session.Disconnect(peerId);

        public bool Kick(ulong peerId) => session.Kick(peerId);

        public bool Transfer(ulong peerId, string address, ushort port, ReadOnlyMemory<byte> ticket) =>
            session.Transfer(peerId, address, port, ticket, ReadOnlyMemory<byte>.Empty);

        public bool Transfer(ulong peerId, string address, ushort port, ReadOnlyMemory<byte> ticket, ReadOnlyMemory<byte> connection) =>
            session.Transfer(peerId, address, port, ticket, connection);

        public void Spawn(INetworkEntity networkObject, ulong ownerId = 0)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            Entities.Spawn(networkObject, ownerId);
        }

        public bool Despawn(INetworkEntity networkObject)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.Despawn(networkObject);
        }

        public bool ChangeOwner(INetworkEntity networkObject, ulong ownerId)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.ChangeOwner(networkObject, ownerId);
        }

        public bool MoveToScene(INetworkEntity networkObject, NetworkScene scene)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.MoveToScene(networkObject, scene);
        }

        public bool SetParent(INetworkEntity networkObject, INetworkEntity parent, bool worldPositionStays = true)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.SetParent(networkObject, parent, worldPositionStays);
        }

        public void Rewind(ulong peerId, double viewTick, Action callback)
        {
            if (State != ServerState.Started)
            {
                throw new InvalidOperationException("Rewind runs on a started server");
            }

            Entities.RewindHistory.Rewind(peerId, viewTick, callback);
        }

        public bool IsObserver(INetworkEntity networkObject, ulong peerId)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.IsObserver(networkObject, peerId);
        }

        public bool RebuildObservers(INetworkEntity networkObject)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            return Entities.RebuildObservers(networkObject);
        }

        public void RebuildObserversOfPeer(ulong peerId) => Entities.RebuildObserversOfPeer(peerId);

        public void RebuildObservers() => Entities.RebuildObservers();

        internal int BroadcastToObject(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            Objects.SendToObservers(messageId, objectId, behaviourIndex, body);

        internal int SendRpcToObservers(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options, ulong localClientPeerId) =>
            Entities.SendRpcToObservers(messageId, objectId, behaviourIndex, body, options, localClientPeerId);

        internal SendResult SendToObserver(ulong peerId, uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            Objects.SendToObserver(peerId, messageId, objectId, behaviourIndex, body);

        internal void RebuildObserversRound() => Entities.RebuildObserversRound();

        internal bool IsLoadingNetworkScene(NetworkScene scene) => SceneContent.IsLoading(scene);

        internal void Tick(TimeSpan now)
        {
            Entities.NextAnchorRound();
            session.Tick(now);
        }

        internal void Flush() => session.Flush();

        internal void ApplyInputs(uint tick, ulong hostPeerId) => Entities.ApplyInputs(tick, hostPeerId);

        internal void SendReconcileStates(uint tick) => Entities.SendReconcileStates(tick);

        internal void DespawnDestroyed(INetworkEntity entity) => Entities.DespawnDestroyed(entity);

        private void SpawnSceneObjects()
        {
            Entities.ResetSceneObjects();
            var found = new List<INetworkEntity>();
            sceneHost.PresentSceneObjects(found);
            Entities.SpawnSceneObjects(found);
        }

        internal void SyncStates(uint tick) => Entities.SyncStates(tick);

        internal void AdvanceTimelines(float delta) => Entities.AdvanceTimelines(delta);

        internal void CheckStateMarks(TimeSpan now) => Entities.CheckStateMarks(now);

        internal void SyncTransforms(uint tick) => Entities.SyncTransforms(tick);

        internal void RecordRewind(uint tick) => Entities.RewindHistory.Record(tick);

        internal void ApplyOwnerTransforms() => Entities.ApplyOwnerTransforms();

        private void RaiseHandlerException(HandlerExceptionArgs args)
        {
            Action<HandlerExceptionArgs> handlers = OnHandlerException;
            if (handlers == null)
            {
                log.Exception(args.Exception);
                return;
            }

            handlers(args);
        }

        private void RaiseInputRejected(InputRejectedArgs args)
        {
            Action<InputRejectedArgs> handlers = OnInputRejected;
            if (handlers == null)
            {
                log.Warning($"Fomoxa dropped input to object {args.ObjectId} from peer {args.PeerId}, which does not own the object");
                return;
            }

            handlers(args);
        }

        private void RaiseServerRpcRejected(ServerRpcRejectedArgs args)
        {
            Action<ServerRpcRejectedArgs> handlers = OnServerRpcRejected;
            if (handlers == null)
            {
                log.Warning($"Fomoxa dropped server RPC 0x{args.MessageId:X8} to object {args.ObjectId} from peer {args.PeerId}, which does not own the object");
                return;
            }

            handlers(args);
        }
    }
}
