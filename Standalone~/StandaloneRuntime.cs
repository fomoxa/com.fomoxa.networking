using System;
using System.Collections.Generic;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking.Standalone
{
    internal static class StandaloneRuntime
    {
        public static NetworkRuntime Create(FomoxaRegistry registry, NetworkSettings settings, ITransportFactory transport, StandalonePrefabs prefabs, StandaloneBehaviours behaviours, ISceneFiles scenes, Func<TimeSpan> clock, NetworkLog log, IPhysicsScenes physics = null, IReadOnlyList<uint> bootScenes = null) =>
            Create(registry, settings, transport, prefabs, behaviours, scenes, clock, log, physics, bootScenes, false);

        internal static NetworkRuntime Create(FomoxaRegistry registry, NetworkSettings settings, ITransportFactory transport, StandalonePrefabs prefabs, StandaloneBehaviours behaviours, ISceneFiles scenes, Func<TimeSpan> clock, NetworkLog log, IPhysicsScenes physics, IReadOnlyList<uint> bootScenes, bool serverOnly)
        {
            if (prefabs == null)
            {
                throw new ArgumentNullException(nameof(prefabs));
            }

            if (behaviours == null)
            {
                throw new ArgumentNullException(nameof(behaviours));
            }

            if (scenes == null)
            {
                throw new ArgumentNullException(nameof(scenes));
            }

            if (log == null)
            {
                throw new ArgumentNullException(nameof(log));
            }

            var boot = new List<SceneFile>();
            foreach (uint sceneId in bootScenes ?? Array.Empty<uint>())
            {
                if (!scenes.Knows(sceneId))
                {
                    throw new ArgumentException($"boot scene 0x{sceneId:X8} has no scene file", nameof(bootScenes));
                }

                boot.Add(StandaloneSceneObjects.Read(registry, scenes, sceneId));
            }

            foreach (SceneFile file in boot)
            {
                physics?.LoadScene(default, file);
            }

            var clientEntities = new StandaloneClientEntityBackend(prefabs, physics);
            var serverEntities = new StandaloneServerEntityBackend(prefabs, physics);
            var serverScenes = new StandaloneServerSceneHost(registry, scenes, behaviours, physics, boot);
            serverEntities.HasScene = serverScenes.Has;
            var backends = new NetworkBackends(
                serverEntities,
                serverScenes,
                clientEntities,
                new StandaloneClientSceneHost(registry, scenes, behaviours, clientEntities, log, physics, serverOnly ? new List<SceneFile>() : boot),
                new StandalonePredictionBackend(physics));
            var runtime = new NetworkRuntime(registry, settings, transport, backends, clock, log);
            if (physics != null)
            {
                runtime.Physics = physics;
                runtime.BeforeStep = () =>
                {
                    serverEntities.FollowParents();
                    clientEntities.FollowParents();
                };
            }

            return runtime;
        }
    }
}
