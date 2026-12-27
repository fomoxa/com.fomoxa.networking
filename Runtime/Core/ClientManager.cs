using System;
using System.Collections.Generic;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking
{
    public sealed class ClientManager
    {
        private readonly ITransportFactory transport;
        private readonly ServerManager serverManager;
        private readonly ClientSession session;
        private readonly ClientReconnector reconnector;
        private readonly ISceneHost sceneHost;
        private readonly Func<TimeSpan> clockSource;
        private readonly NetworkLog log;
        private readonly Dictionary<NetworkScene, HostSceneWait> hostWaits = new Dictionary<NetworkScene, HostSceneWait>();
        private readonly MessageChannels channels;
        private readonly StateProtocol stateProtocol;
        private readonly TimeManager timeManager;
        private readonly ClientClock clock;
        private IClientAuthenticator authenticator;

        internal ClientManager(
            Schema schema,
            SessionLimits limits,
            SessionConfig sessionConfig,
            SessionProtocol protocol,
            ObjectProtocol objectProtocol,
            StateProtocol stateProtocol,
            TransformProtocol transformProtocol,
            SceneProtocol sceneProtocol,
            ClockProtocol clockProtocol,
            ClockSettings clockSettings,
            InputProtocol inputProtocol,
            TimeManager timeManager,
            RpcMessageIds rpcIds,
            ReconnectPolicy reconnectPolicy,
            ITransportFactory transport,
            ServerManager serverManager,
            IClientEntityBackend entityBackend,
            ISceneHost sceneHost,
            IClientPredictionBackend predictionBackend,
            Func<TimeSpan> clockSource,
            NetworkLog log)
        {
            this.transport = transport;
            this.serverManager = serverManager;
            this.sceneHost = sceneHost;
            this.clockSource = clockSource;
            this.log = log;
            EntityBackend = entityBackend;
            PredictionBackend = predictionBackend;
            channels = protocol.Channels;
            this.stateProtocol = stateProtocol;
            this.timeManager = timeManager;
            RpcIds = rpcIds;
            Dispatcher = new MessageDispatcher(schema);
            session = new ClientSession(schema, sessionConfig, limits, Dispatcher, protocol);
            session.OnHandlerException += RaiseHandlerException;
            session.OnTlsRejected += rejection => log.Error($"Fomoxa stopped the client: {rejection}");
            Authentication = new ClientAuthentication(session);
            Entities = new ClientEntities(this, session, Dispatcher, channels, stateProtocol, transformProtocol, rpcIds, serverManager.Entities, entityBackend, log);
            Prediction = new ClientPrediction(Entities, session, Dispatcher, inputProtocol, predictionBackend, log);
            session.OnClientConnectionState += PrepareSceneObjectsWhenStarted;
            session.OnClientConnectionState += EndHostVisibilityWhenStopped;
            reconnector = new ClientReconnector(session, reconnectPolicy);
            session.SetTransferringHandler(Transfer);
            Objects = new ClientObjects(session, objectProtocol, Entities, sceneProtocol, new HostAwareSceneHost(this));
            Entities.Attach(Objects);
            Entities.OnPredictedSpawnRejected += entity => OnPredictedSpawnRejected?.Invoke(entity);
            Entities.OnOwnershipRejected += entity => OnOwnershipRejected?.Invoke(entity);
            Scenes = new ClientScenes(this);
            Objects.OnObjectMismatch += RaiseObjectMismatch;
            Objects.OnLocalPeerAssigned += HideUnobservedOnHost;
            Objects.OnLocalPeerAssigned += FollowServerTickRate;
            clock = new ClientClock(session, clockProtocol, clockSettings);
            session.OnClientConnectionState += RestoreTickRateWhenStopped;
            serverManager.Entities.OnSpawned += HideIfUnobservedOnHost;
            serverManager.OnNetworkSceneReady += scene => FinishHostWait(scene, true);
            serverManager.OnNetworkSceneFailed += scene => FinishHostWait(scene, false);
            serverManager.OnServerConnectionState += FailHostWaitsWhenStopped;
        }

        public event Action<ConnectionStateArgs> OnClientConnectionState
        {
            add => reconnector.OnClientConnectionState += value;
            remove => reconnector.OnClientConnectionState -= value;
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

        public event Action<ObjectMismatchArgs> OnObjectMismatch;

        public event Action<TransferringArgs> OnTransferring;

        public event Action<INetworkEntity> OnPredictedSpawnRejected;

        public event Action<INetworkEntity> OnOwnershipRejected;

        public event Action<ulong> OnLocalPeerAssigned
        {
            add => Objects.OnLocalPeerAssigned += value;
            remove => Objects.OnLocalPeerAssigned -= value;
        }

        public MessageDispatcher Dispatcher { get; }

        public ConnectionState State => session.State;

        public ulong LocalPeerId => Objects.LocalPeerId;

        public bool IsReplaying => Prediction.IsReplaying;

        public IClientAuthenticator Authenticator
        {
            get => authenticator;
            set
            {
                if (session.State != ConnectionState.Stopped)
                {
                    throw new InvalidOperationException("the authenticator can only change while the client is stopped");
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
                    value.RegisterClient(Authentication);
                }
                catch
                {
                    Dispatcher.ClearAuthentication();
                    throw;
                }

                authenticator = value;
                session.SetAuthenticatingHandler(value.OnClientAuthenticating);
            }
        }

        internal ClientAuthentication Authentication { get; }

        public TimeSpan Rtt => connectedLocally ? TimeSpan.Zero : clock.Estimator.Rtt;

        public TrafficStatistics Statistics => session.Statistics;

        internal int TickRate => timeManager.TickRate;

        public IReadOnlyDictionary<uint, INetworkEntity> Spawned => Entities.Representations;

        public ClientScenes Scenes { get; }

        internal ClientObjects Objects { get; }

        internal ClockEstimator Clock => clock.Estimator;

        internal bool ConnectedLocally => connectedLocally;

        internal ServerManager Server => serverManager;

        internal ClientEntities Entities { get; }

        private bool connectedLocally => Entities.ConnectedLocally;

        internal InputRules InputRules
        {
            get => Entities.InputRules;
            set => Entities.InputRules = value;
        }

        internal IClientEntityBackend EntityBackend { get; }

        internal IClientPredictionBackend PredictionBackend { get; }

        internal bool SimulatesPhysics => Prediction.SimulatesPhysics;

        internal ClientPrediction Prediction { get; }

        internal bool RecordsContacts => !connectedLocally && session.State == ConnectionState.Started;

        internal RpcMessageIds RpcIds { get; }

        public void StartConnection(string address, ushort port)
        {
            if (session.State != ConnectionState.Stopped)
            {
                throw new InvalidOperationException("the client is already running");
            }

            session.ForgetTransferTicket();
            if (serverManager.State == ServerState.Started)
            {
                Entities.ConnectedLocally = true;
                reconnector.StartWithoutRetry(serverManager.LocalListener.Connect(), clockSource());
                return;
            }

            Entities.ConnectedLocally = false;
            if (transport is IConnectionTransportFactory connections && connections.RequiresConnection)
            {
                throw new InvalidOperationException("the transport encrypts and needs a connection from ConnectTokens.Issue; call StartConnection(address, port, connection)");
            }

            reconnector.Start(() => transport.CreateConnector(address, port), clockSource());
        }

        public void StartConnection(string address, ushort port, ReadOnlyMemory<byte> connection)
        {
            if (session.State != ConnectionState.Stopped)
            {
                throw new InvalidOperationException("the client is already running");
            }

            session.ForgetTransferTicket();
            if (serverManager.State == ServerState.Started)
            {
                Entities.ConnectedLocally = true;
                reconnector.StartWithoutRetry(serverManager.LocalListener.Connect(), clockSource());
                return;
            }

            if (!(transport is IConnectionTransportFactory connections) || !connections.CanUseConnection(connection))
            {
                throw new ArgumentException("the transport does not take this connection; a connection is for an encrypted transport and comes from ConnectTokens.Issue", nameof(connection));
            }

            Entities.ConnectedLocally = false;
            byte[] kept = connection.ToArray();
            reconnector.Start(() => connections.CreateConnector(address, port, kept), clockSource());
        }

        public void StopConnection() => reconnector.Stop();

        public int PredictedSpawnIdsLeft => Objects.PredictedSpawnIdsLeft;

        public void Spawn(INetworkEntity networkObject)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            if (connectedLocally)
            {
                if (!serverManager.Entities.SpawnPredictedOnHost(networkObject, LocalPeerId))
                {
                    OnPredictedSpawnRejected?.Invoke(networkObject);
                }

                return;
            }

            EntityRecord record = Entities.SpawnPredicted(networkObject);
            Prediction.StartPredicting(record);
        }

        public void TakeOwnership(INetworkEntity networkObject)
        {
            if (networkObject == null)
            {
                throw new ArgumentNullException(nameof(networkObject));
            }

            EntityRecord record = networkObject.Record;
            if (record == null || record.Client != Entities || !Objects.TryGet(record.ObjectId, out _))
            {
                throw new InvalidOperationException($"{serverManager.Entities.NameOf(networkObject)} is not spawned on this client");
            }

            if (!serverManager.Entities.AllowsTakeOwnership(networkObject))
            {
                throw new InvalidOperationException($"{serverManager.Entities.NameOf(networkObject)} does not allow taking ownership; turn on AllowTakeOwnership on its prefab");
            }

            if (connectedLocally)
            {
                if (!serverManager.Entities.TakeOwnershipOnHost(networkObject, LocalPeerId))
                {
                    OnOwnershipRejected?.Invoke(networkObject);
                }

                return;
            }

            Objects.ClaimOwnership(record.ObjectId);
            Prediction.StartPredicting(record);
        }

        public SendResult Send(uint messageId, ReadOnlySpan<byte> payload) => session.Send(messageId, payload);

        public SendResult Send<T>(IMessageCodec<T> codec, T value)
        {
            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            return session.Send(codec.MessageId, codec.Encode(value).Span);
        }

        public SendResult SendToObject(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            session.SendToObject(messageId, objectId, behaviourIndex, body);

        internal void Tick(TimeSpan now) => reconnector.Tick(now);

        internal void DisposeClosing() => session.DisposeClosing();

        internal void PlaceProxies() => Prediction.PlaceProxies();

        internal void EndProxies() => Prediction.EndProxies();

        internal void SyncOwnerTransforms() => Entities.SyncOwnerTransforms();

        internal void SyncOwnerStates() => Entities.SyncOwnerStates();

        internal void Predict(uint predictionTick) => Prediction.Predict(predictionTick, timeManager.ClockSynced, (float)timeManager.TickDelta);

        internal void CapturePredicted(uint predictionTick) => Prediction.CapturePredicted(predictionTick);

        internal void UpdateClock(TimeSpan now)
        {
            if (!connectedLocally)
            {
                clock.Update(now);
            }
        }

        internal void Flush() => session.Flush();

        internal void EndShared(INetworkEntity shared) => Entities.EndShared(shared.Record);

        internal bool ForgetDestroyed(INetworkEntity entity) => Entities.ForgetDestroyed(entity);

        private void PrepareSceneObjectsWhenStarted(ConnectionStateArgs args)
        {
            if (args.State != ConnectionState.Started || connectedLocally)
            {
                return;
            }

            EntityBackend.PrepareSceneObjects();
        }

        private bool LoadScene(NetworkScene scene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed)
        {
            if (!connectedLocally)
            {
                return sceneHost.TryLoad(scene, sceneId, physics, progress, loaded, failed);
            }

            if (serverManager.SceneContent.IsLoaded(scene))
            {
                loaded();
            }
            else if (serverManager.IsLoadingNetworkScene(scene))
            {
                hostWaits[scene] = new HostSceneWait(loaded, failed);
            }
            else
            {
                failed();
            }

            return true;
        }

        private void UnloadScene(NetworkScene scene, Action unloaded)
        {
            if (connectedLocally)
            {
                unloaded();
                return;
            }

            sceneHost.Unload(scene, unloaded);
        }

        private void FinishHostWait(NetworkScene scene, bool succeeded)
        {
            if (!hostWaits.Remove(scene, out HostSceneWait wait))
            {
                return;
            }

            if (succeeded)
            {
                wait.Loaded();
            }
            else
            {
                wait.Failed();
            }
        }

        private void FailHostWaitsWhenStopped(ServerConnectionStateArgs args)
        {
            if (args.State != ServerState.Stopped || hostWaits.Count == 0)
            {
                return;
            }

            var waits = new List<HostSceneWait>(hostWaits.Values);
            hostWaits.Clear();
            foreach (HostSceneWait wait in waits)
            {
                wait.Failed();
            }
        }

        private void HideUnobservedOnHost(ulong localPeerId)
        {
            if (!connectedLocally)
            {
                return;
            }

            foreach (EntityRecord record in serverManager.Entities.InSpawnOrder)
            {
                if (!serverManager.Objects.IsObserver(record.ObjectId, localPeerId))
                {
                    EntityBackend.HideOnHost(record.Representation);
                }
            }
        }

        private void HideIfUnobservedOnHost(EntityRecord record)
        {
            if (connectedLocally
                && session.State == ConnectionState.Started
                && Objects.LocalPeerId != 0
                && record.Server == serverManager.Entities
                && !serverManager.Objects.IsObserver(record.ObjectId, Objects.LocalPeerId))
            {
                EntityBackend.HideOnHost(record.Representation);
            }
        }

        private void FollowServerTickRate(ulong localPeerId)
        {
            if (connectedLocally)
            {
                return;
            }

            timeManager.UseTickRate(Objects.ServerTickRate);
            clock.Estimator.SetTickRate(Objects.ServerTickRate);
        }

        private void Transfer(string address, ushort port, ReadOnlyMemory<byte> connection)
        {
            OnTransferring?.Invoke(new TransferringArgs(address, port));
            var connections = transport as IConnectionTransportFactory;
            if (connection.IsEmpty && connections != null && connections.RequiresConnection)
            {
                log.Error($"Fomoxa did not follow the transfer to {address}:{port}: the transport encrypts and the server sent no connection");
                reconnector.Abandon();
                return;
            }

            if (connection.IsEmpty)
            {
                reconnector.Redirect(() => transport.CreateConnector(address, port));
                return;
            }

            if (connections == null || !connections.CanUseConnection(connection))
            {
                log.Error($"Fomoxa did not follow the transfer to {address}:{port}: the transport does not take the connection the server sent");
                reconnector.Abandon();
                return;
            }

            byte[] kept = connection.ToArray();
            reconnector.Redirect(() => connections.CreateConnector(address, port, kept));
        }

        private void RestoreTickRateWhenStopped(ConnectionStateArgs args)
        {
            if (args.State == ConnectionState.Stopped)
            {
                timeManager.RestoreTickRate();
            }
        }

        private void EndHostVisibilityWhenStopped(ConnectionStateArgs args)
        {
            if (args.State != ConnectionState.Stopped || !connectedLocally)
            {
                return;
            }

            Objects.ForgetLoadedScenes();

            Entities.DespawnHiddenOnHost();
            foreach (EntityRecord record in serverManager.Entities.InSpawnOrder)
            {
                EntityBackend.ShowOnHost(record.Representation);
            }
        }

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

        private void RaiseObjectMismatch(ObjectMismatchArgs args)
        {
            Action<ObjectMismatchArgs> handlers = OnObjectMismatch;
            if (handlers == null)
            {
                log.Error($"Fomoxa stopped the client: object mismatch {args.Kind}, object {args.ObjectId}, prefab 0x{args.PrefabId:X8}, scene object 0x{args.SceneObjectId:X16}");
                return;
            }

            handlers(args);
        }

        private readonly struct HostSceneWait
        {
            public HostSceneWait(Action loaded, Action failed)
            {
                Loaded = loaded;
                Failed = failed;
            }

            public Action Loaded { get; }

            public Action Failed { get; }
        }

        private sealed class HostAwareSceneHost : ISceneHost
        {
            private readonly ClientManager owner;

            public HostAwareSceneHost(ClientManager owner)
            {
                this.owner = owner;
            }

            public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed) => owner.LoadScene(scene, sceneId, physics, progress, loaded, failed);

            public void Unload(NetworkScene scene, Action unloaded) => owner.UnloadScene(scene, unloaded);
        }
    }
}
