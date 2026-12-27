using System.Collections.Generic;
using System;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Timing;
using Fomoxa.Unity;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine;

namespace Fomoxa.Networking
{
    [DisallowMultipleComponent]
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkManager : MonoBehaviour
    {
        [SerializeField] private NetworkTransport transport;
        [SerializeField] private int tickRate = 30;
        [SerializeField] private TimingMode timingMode = TimingMode.Tick;
        [SerializeField] private int maxTicksPerFrame = 3;
        [SerializeField] private int messageCapacity = 1024;
        [SerializeField] private int byteCapacity = 1024 * 1024;
        [SerializeField] private int reliableWindow = 1024;
        [SerializeField] private float closeTimeoutSeconds = 1f;
        [SerializeField] private float authenticationTimeoutSeconds = 30f;
        [SerializeField] private NetworkAuthenticator authenticator;
        [SerializeField] private bool logSendDropped = true;
        [SerializeField] private bool logReceiveDropped = true;
        [SerializeField] private bool collectStatistics;
        [SerializeField] private float stateMarkWarningSeconds = 2f;
        [SerializeField] private int maxReconnectRetries = -1;
        [SerializeField] private float reconnectIntervalSeconds = 0.5f;
        [SerializeField] private float handshakeTimeoutSeconds = 5f;
        [SerializeField] private float heartbeatIntervalSeconds = 5f;
        [SerializeField] private float heartbeatTimeoutSeconds = 15f;
        [SerializeField] private bool runInBackground = true;
        [SerializeField] private bool collectPrefabs = true;
        [SerializeField] private NetworkPrefabList collectedPrefabs;
        [SerializeField] private NetworkSceneList collectedScenes;
        [SerializeField] private List<NetworkObject> prefabs = new List<NetworkObject>();
        [SerializeField] private ObserverRule observerRule;
        [SerializeField] private int observerInterval = 15;
        [SerializeField] private float clockPingIntervalSeconds = 1f;
        [SerializeField] private int inputBuffer = 2;
        [SerializeField] private float maxTickSpeedAdjust = 0.1f;
        [SerializeField] private int clockResetTicks = 10;
        [SerializeField] private int inputRedundancy = 3;
        [SerializeField] private int maxInputLead = 30;
        [SerializeField, Min(0)] private int predictedSpawnIds;
        [SerializeField] private int predictionHistory = 64;
        [SerializeField] private int reconcileInterval = 1;
        [SerializeField, Min(0.05f)] private float lagCompensationHistorySeconds = 1f;
        [SerializeField] private NetworkPhysics physics;

        private PlayerLoopSystem.UpdateFunction frameStart;

        internal static bool? DebugBuildOverride { get; set; }

        private static bool StateMarkCheckRuns => DebugBuildOverride ?? Debug.isDebugBuild;
        private UnityServerSceneHost serverScenes;
        private UnityServerEntityBackend serverBackend;
        private UnityClientEntityBackend clientBackend;
        private UnityPredictionBackend predictionBackend;
        private NetworkRuntime runtime;
        private PlayerLoopSystem.UpdateFunction frameEnd;
        private PlayerLoopSystem.UpdateFunction ownFixedStep;
        private PlayerLoopSystem.UpdateFunction ownFrameStep;
        private readonly OwnSceneWorlds ownWorlds = new OwnSceneWorlds();
        private readonly List<uint> objectIds = new List<uint>();

        public FomoxaRegistry Registry { get; set; } = FomoxaRegistry.Default;

        public ServerManager ServerManager => runtime?.ServerManager;

        public ClientManager ClientManager => runtime?.ClientManager;

        public TimeManager TimeManager => runtime?.TimeManager;

        public TransportManager TransportManager { get; private set; }

        public PrefabRegistry Prefabs { get; } = new PrefabRegistry();

        public SceneRegistry Scenes { get; } = new SceneRegistry();

        public NetworkLog Log => UnityNetworkLog.Instance;

        public bool TryGetObject(IPhysicsWorld world, BodyHandle body, out NetworkObject networkObject) => TryGetObjectIn(world, body, out networkObject);

        public bool TryGetObject(IPhysicsWorld2D world, BodyHandle body, out NetworkObject networkObject) => TryGetObjectIn(world, body, out networkObject);

        public void FindBehaviours<T>(List<T> into)
            where T : class
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            ServerManager server = ServerManager;
            if (server == null)
            {
                return;
            }

            objectIds.Clear();
            objectIds.AddRange(server.Spawned.Keys);
            objectIds.Sort();
            foreach (uint objectId in objectIds)
            {
                if (!(server.Spawned[objectId] is NetworkObject networkObject))
                {
                    continue;
                }

                foreach (NetworkBehaviour behaviour in networkObject.Behaviours)
                {
                    if (behaviour is T found)
                    {
                        into.Add(found);
                    }
                }
            }

            objectIds.Clear();
        }

        private bool TryGetObjectIn(IPhysicsSimulation world, BodyHandle body, out NetworkObject networkObject)
        {
            ServerManager server = ServerManager;
            ClientManager client = ClientManager;
            networkObject = SpawnedOwner(server?.Spawned, (server?.EntityBackend as UnityServerEntityBackend)?.Physics, world, body)
                ?? SpawnedOwner(client?.Spawned, (client?.PredictionBackend as UnityPredictionBackend)?.Physics, world, body);
            return networkObject != null;
        }

        private static NetworkObject SpawnedOwner(IReadOnlyDictionary<uint, INetworkEntity> spawned, NetworkPhysics physics, IPhysicsSimulation world, BodyHandle body)
        {
            if (spawned == null || physics == null || world == null || !body.IsValid)
            {
                return null;
            }

            NetworkObject owner = physics.ObjectOf(world, body);
            return owner != null && spawned.TryGetValue(owner.ObjectId, out INetworkEntity entity) && ReferenceEquals(entity, owner) ? owner : null;
        }

        internal bool CollectPrefabs => collectPrefabs;

        internal Func<IReadOnlyList<NetworkObject>> FindServerSceneObjects
        {
            get => serverScenes.FindSceneObjects;
            set => serverScenes.FindSceneObjects = value;
        }

        internal Func<IReadOnlyList<NetworkObject>> FindClientSceneObjects
        {
            get => clientBackend.FindSceneObjects;
            set => clientBackend.FindSceneObjects = value;
        }

        internal NetworkPhysics Physics => physics;

        internal OwnSceneWorlds OwnWorlds => ownWorlds;

        internal bool StepsOwnWorlds => physics != null && !(physics.Backend == PhysicsBackend.Rigidbody && physics.Simulates);

        internal NetworkPrefabList CollectedPrefabs
        {
            get => collectedPrefabs;
            set => collectedPrefabs = value;
        }

        internal NetworkSceneList CollectedScenes
        {
            get => collectedScenes;
            set => collectedScenes = value;
        }

        internal void Initialize()
        {
            if (runtime != null)
            {
                return;
            }

            if (physics == null)
            {
                physics = gameObject.AddComponent<RigidbodyPhysics>();
            }

            var settings = new NetworkSettings
            {
                TickRate = tickRate,
                MaxTicksPerFrame = maxTicksPerFrame,
                TimingMode = timingMode,
                MessageCapacity = messageCapacity,
                ByteCapacity = byteCapacity,
                ReliableWindow = reliableWindow,
                CloseTimeout = TimeSpan.FromSeconds(closeTimeoutSeconds),
                AuthenticationTimeout = TimeSpan.FromSeconds(authenticationTimeoutSeconds),
                LogSendDropped = logSendDropped,
                LogReceiveDropped = logReceiveDropped,
                CollectStatistics = collectStatistics,
                StateMarkWarning = TimeSpan.FromSeconds(StateMarkCheckRuns ? Math.Max(0f, stateMarkWarningSeconds) : 0f),
                MaxReconnectRetries = maxReconnectRetries,
                ReconnectInterval = TimeSpan.FromSeconds(reconnectIntervalSeconds),
                HandshakeTimeout = TimeSpan.FromSeconds(handshakeTimeoutSeconds),
                HeartbeatInterval = TimeSpan.FromSeconds(heartbeatIntervalSeconds),
                HeartbeatTimeout = TimeSpan.FromSeconds(heartbeatTimeoutSeconds),
                ObserverInterval = observerInterval,
                ClockPingInterval = TimeSpan.FromSeconds(clockPingIntervalSeconds),
                InputBuffer = inputBuffer,
                MaxTickSpeedAdjust = maxTickSpeedAdjust,
                ClockResetTicks = clockResetTicks,
                InputRedundancy = inputRedundancy,
                MaxInputLead = maxInputLead,
                PredictedSpawnIds = Math.Max(0, predictedSpawnIds),
                PredictionHistory = predictionHistory,
                ReconcileInterval = reconcileInterval,
                PhysicsBackend = physics.Backend,
                LagCompensationHistory = TimeSpan.FromSeconds(Math.Max(0.05f, lagCompensationHistorySeconds)),
            };
            if (collectPrefabs && collectedPrefabs != null)
            {
                RegisterPrefabs(collectedPrefabs.Prefabs);
            }

            RegisterPrefabs(prefabs);
            if (collectedScenes != null)
            {
                Scenes.RegisterBuildScenes(collectedScenes);
            }

            if (transport == null)
            {
                transport = gameObject.AddComponent<UdpNetworkTransport>();
            }

            TransportManager = new TransportManager(transport);
            serverScenes = new UnityServerSceneHost(Scenes, ownWorlds);
            serverBackend = new UnityServerEntityBackend(this, Prefabs, serverScenes);
            clientBackend = new UnityClientEntityBackend(this, Prefabs);
            predictionBackend = new UnityPredictionBackend();
            var backends = new NetworkBackends(serverBackend, serverScenes, clientBackend, new UnityClientSceneHost(Scenes, clientBackend, ownWorlds), predictionBackend);
            runtime = new NetworkRuntime(Registry, settings, TransportManager.Factory, backends, () => MonotonicClock.Now, UnityNetworkLog.Instance);
            ServerManager.ObserverRule = observerRule != null ? observerRule : null;
            ServerManager.Entities.RewindHistory.Posed = SyncRewoundTransforms;
            if (authenticator != null)
            {
                ServerManager.Authenticator = authenticator;
                ClientManager.Authenticator = authenticator;
            }
            ServerManager.Entities.OnUnspawning += EndHostShare;
            Prefabs.Attach(this, serverScenes);
            ServerManager.OnServerConnectionState += RunServerPool;
            ClientManager.OnClientConnectionState += RunClientPool;
            ServerManager.OnServerConnectionState += KeepServerRunningInBackground;
            ClientManager.OnClientConnectionState += KeepClientRunningInBackground;
            serverBackend.Physics = physics;
            clientBackend.Physics = physics;
            predictionBackend.Physics = physics;
            if (physics.Simulates)
            {
                physics.Begin();
                runtime.Physics = physics;
            }

            Application.quitting += StopConnections;
        }

        internal void RunFrameStart(double unscaledDeltaSeconds, TimeSpan now) => runtime.BeginFrame(now, unscaledDeltaSeconds);

        internal void RunFrameEnd() => runtime.EndFrame();

        private void Awake()
        {
            Initialize();
        }

        private void OnEnable()
        {
            if (runtime == null)
            {
                return;
            }

            frameStart = OnFrameStart;
            frameEnd = OnFrameEnd;
            NetworkPlayerLoop.InsertFirst(typeof(EarlyUpdate), frameStart);
            NetworkPlayerLoop.InsertLast(typeof(PostLateUpdate), frameEnd);
            if (StepsOwnWorlds)
            {
                ownFixedStep = ownWorlds.StepFixed;
                ownFrameStep = ownWorlds.StepFrame;
                NetworkPlayerLoop.InsertLast(typeof(FixedUpdate), ownFixedStep);
                NetworkPlayerLoop.InsertLast(typeof(Update), ownFrameStep);
            }
        }

        private void OnDisable()
        {
            if (frameStart == null)
            {
                return;
            }

            NetworkPlayerLoop.Remove(frameStart);
            NetworkPlayerLoop.Remove(frameEnd);
            frameStart = null;
            frameEnd = null;
            if (ownFixedStep != null)
            {
                NetworkPlayerLoop.Remove(ownFixedStep);
                NetworkPlayerLoop.Remove(ownFrameStep);
                ownFixedStep = null;
                ownFrameStep = null;
            }
        }

        private void OnDestroy()
        {
            if (runtime == null)
            {
                return;
            }

            Application.quitting -= StopConnections;
            StopConnections();
            ReleasePhysicsSimulation();
        }

        private void StopConnections()
        {
            try
            {
                ClientManager.StopConnection();
            }
            finally
            {
                ClientManager.DisposeClosing();
                ServerManager.StopConnection();
            }
        }

        internal void ReleasePhysicsSimulation()
        {
            if (runtime?.Physics != null)
            {
                runtime.Physics = null;
                ClientManager.EndProxies();
                physics.Release();
            }
        }

        private void OnFrameStart()
        {
            RunFrameStart(Time.unscaledDeltaTime, MonotonicClock.Now);
        }

        private void OnFrameEnd()
        {
            RunFrameEnd();
        }

        private void RegisterPrefabs(IReadOnlyList<NetworkObject> list)
        {
            foreach (NetworkObject prefab in list)
            {
                if (prefab != null)
                {
                    Prefabs.Register(prefab);
                }
            }
        }

        private void RunServerPool(ServerConnectionStateArgs args)
        {
            if (args.State == ServerState.Started)
            {
                Prefabs.ServerPool.Start(Prefabs.Entries);
            }
            else if (args.State == ServerState.Stopped)
            {
                Prefabs.ServerPool.Stop();
            }
        }

        private void RunClientPool(ConnectionStateArgs args)
        {
            if (args.State == ConnectionState.Started)
            {
                Prefabs.ClientPool.Start(Prefabs.Entries);
            }
            else if (args.State == ConnectionState.Stopped)
            {
                Prefabs.ClientPool.Stop();
            }
        }

        private void KeepServerRunningInBackground(ServerConnectionStateArgs args)
        {
            if (args.State == ServerState.Starting)
            {
                KeepRunningInBackground();
            }
        }

        private void KeepClientRunningInBackground(ConnectionStateArgs args)
        {
            if (args.State == ConnectionState.Starting)
            {
                KeepRunningInBackground();
            }
        }

        private void KeepRunningInBackground()
        {
            if (runInBackground)
            {
                Application.runInBackground = true;
            }
        }

        private static void EndHostShare(EntityRecord record)
        {
            var networkObject = (NetworkObject)record.Representation;
            networkObject.Client?.EndShared(networkObject);
            networkObject.RestoreRenderers();
        }

        private static void SyncRewoundTransforms()
        {
            UnityEngine.Physics.SyncTransforms();
            Physics2D.SyncTransforms();
        }
    }
}
