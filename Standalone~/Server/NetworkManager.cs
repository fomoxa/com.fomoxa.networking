using System;
using System.Collections.Generic;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Standalone;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking
{
    public sealed class NetworkManager
    {
        private readonly List<uint> objectIds = new List<uint>();

        internal NetworkManager(FomoxaRegistry registry, NetworkSettings settings, ITransportFactory transport, ISceneFiles scenes, Func<TimeSpan> clock, NetworkLog log, IPhysicsScenes physics = null, IReadOnlyList<uint> bootScenes = null)
        {
            Log = log ?? throw new ArgumentNullException(nameof(log));
            Physics = physics;
            Prefabs = new PrefabRegistry(this);
            Runtime = StandaloneRuntime.Create(registry, settings, transport, Prefabs.Standalone, Prefabs.Behaviours, scenes, clock, log, physics, bootScenes, true);
            ServerManager.OnServerConnectionState += RunPool;
        }

        public ServerManager ServerManager => Runtime.ServerManager;

        public TimeManager TimeManager => Runtime.TimeManager;

        public PrefabRegistry Prefabs { get; }

        public NetworkLog Log { get; }

        internal NetworkRuntime Runtime { get; }

        internal IPhysicsScenes Physics { get; }

        public void FindBehaviours<T>(List<T> into)
            where T : class
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            objectIds.Clear();
            objectIds.AddRange(ServerManager.Spawned.Keys);
            objectIds.Sort();
            foreach (uint objectId in objectIds)
            {
                if (!(ServerManager.Spawned[objectId] is NetworkObject networkObject))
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

        public bool TryGetObject(IPhysicsWorld world, BodyHandle body, out NetworkObject networkObject) => TryGetObjectIn(world, body, out networkObject);

        public bool TryGetObject(IPhysicsWorld2D world, BodyHandle body, out NetworkObject networkObject) => TryGetObjectIn(world, body, out networkObject);

        private bool TryGetObjectIn(IPhysicsSimulation world, BodyHandle body, out NetworkObject networkObject)
        {
            networkObject = world == null ? null : Physics?.EntityOf(world, body) as NetworkObject;
            if (networkObject != null && networkObject.Server == ServerManager)
            {
                return true;
            }

            networkObject = null;
            return false;
        }

        private void RunPool(ServerConnectionStateArgs args)
        {
            if (args.State == ServerState.Started)
            {
                Prefabs.StartPool();
            }
            else if (args.State == ServerState.Stopped)
            {
                Prefabs.StopPool();
            }
        }
    }
}
