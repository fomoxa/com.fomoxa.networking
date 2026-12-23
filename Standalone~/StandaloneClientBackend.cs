using System;
using System.Collections.Generic;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Standalone
{
    internal sealed class StandaloneClientEntityBackend : IClientEntityBackend
    {
        private readonly StandalonePrefabs prefabs;
        private readonly Dictionary<(NetworkScene, ulong), StandaloneEntity> sceneObjects = new Dictionary<(NetworkScene, ulong), StandaloneEntity>();
        private readonly Dictionary<NetworkScene, List<StandaloneEntity>> scenes = new Dictionary<NetworkScene, List<StandaloneEntity>>();

        private readonly IPhysicsScenes physics;
        private readonly HashSet<StandaloneEntity> parented = new HashSet<StandaloneEntity>();

        public StandaloneClientEntityBackend(StandalonePrefabs prefabs, IPhysicsScenes physics)
        {
            this.prefabs = prefabs;
            this.physics = physics;
        }

        public SpawnResult CheckPrefab(in SpawnedObject spawned)
        {
            if (!prefabs.TryGet(spawned.PrefabId, out uint fingerprint, out Func<StandaloneEntity> _))
            {
                return SpawnResult.UnknownPrefab;
            }

            return fingerprint == spawned.PrefabFingerprint ? SpawnResult.Spawned : SpawnResult.IncompatiblePrefab;
        }

        public INetworkEntity Create(in SpawnedObject spawned)
        {
            prefabs.TryGet(spawned.PrefabId, out uint _, out Func<StandaloneEntity> create);
            StandaloneEntity instance = create()
                ?? throw new InvalidOperationException($"the factory of prefab 0x{spawned.PrefabId:X8} returned no NetworkObject");
            if (instance.Record != null)
            {
                throw new InvalidOperationException($"the factory of prefab 0x{spawned.PrefabId:X8} returned an entity that is already spawned");
            }

            instance.Scene = spawned.Scene;
            Place(instance, spawned);
            Deactivate(instance.Nested);
            Attach(instance);
            return instance;
        }

        public SpawnResult PlaceNested(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
        {
            var owner = StandaloneEntity.Of(parent);
            if (spawned.NestedIndex >= owner.Nested.Count)
            {
                entity = null;
                return SpawnResult.InvalidSpawn;
            }

            StandaloneEntity instance = owner.Nested[spawned.NestedIndex];
            entity = instance;
            instance.Scene = owner.Scene;
            PlaceUnder(instance, owner, spawned);
            instance.Active = true;
            parented.Add(instance);
            Attach(instance);
            return SpawnResult.Spawned;
        }

        public SpawnResult PlaceSceneObject(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
        {
            if (!sceneObjects.TryGetValue((spawned.Scene, spawned.SceneObjectId), out StandaloneEntity instance))
            {
                entity = null;
                return SpawnResult.UnknownSceneObject;
            }

            entity = instance;
            if (instance.SceneFingerprint != spawned.PrefabFingerprint)
            {
                return SpawnResult.IncompatibleSceneObject;
            }

            if (instance.NestedParent != parent)
            {
                return SpawnResult.InvalidSpawn;
            }

            if (instance.NestedParent != null)
            {
                PlaceUnder(instance, instance.NestedParent, spawned);
                parented.Add(instance);
            }
            else
            {
                Place(instance, spawned);
            }

            Attach(instance);
            return SpawnResult.Spawned;
        }

        public void End(INetworkEntity entity)
        {
            var standalone = StandaloneEntity.Of(entity);
            if (standalone.NestedParent != null)
            {
                parented.Remove(standalone);
                standalone.Active = false;
                if (physics != null)
                {
                    standalone.DetachBodies(physics);
                }

                return;
            }

            if (parented.Remove(standalone))
            {
                standalone.SetParent(null);
            }

            if (physics != null)
            {
                StandaloneEntity.Of(entity).DetachBodies(physics);
            }
        }

        public void SetParent(INetworkEntity entity, INetworkEntity parent)
        {
            var standalone = StandaloneEntity.Of(entity);
            standalone.SetParent(StandaloneEntity.Of(parent));
            if (parent != null)
            {
                parented.Add(standalone);
            }
            else
            {
                parented.Remove(standalone);
            }
        }

        public void FollowParents()
        {
            foreach (StandaloneEntity entity in parented)
            {
                entity.FollowParent();
            }
        }

        public void HideOnHost(INetworkEntity entity)
        {
        }

        public void ShowOnHost(INetworkEntity entity)
        {
        }

        public void PrepareSceneObjects()
        {
        }

        public void AddBootScene(List<StandaloneEntity> loaded)
        {
            foreach (StandaloneEntity sceneObject in loaded)
            {
                sceneObjects.TryAdd((default, sceneObject.SceneObjectId), sceneObject);
            }
        }

        public void MoveToScene(INetworkEntity entity, NetworkScene scene)
        {
            if (scene != default && !scenes.ContainsKey(scene))
            {
                throw new InvalidOperationException($"{scene} is not loaded on this client");
            }

            StandaloneEntity.Of(entity).MoveTo(scene, physics);
        }

        public void AddScene(NetworkScene scene, List<StandaloneEntity> loaded)
        {
            var added = new List<StandaloneEntity>(loaded.Count);
            foreach (StandaloneEntity sceneObject in loaded)
            {
                sceneObject.Scene = scene;
                if (sceneObjects.TryAdd((scene, sceneObject.SceneObjectId), sceneObject))
                {
                    added.Add(sceneObject);
                }
            }

            scenes[scene] = added;
        }

        public bool RemoveScene(NetworkScene scene)
        {
            if (!scenes.Remove(scene, out List<StandaloneEntity> removed))
            {
                return false;
            }

            foreach (StandaloneEntity sceneObject in removed)
            {
                sceneObjects.Remove((scene, sceneObject.SceneObjectId));
            }

            return true;
        }

        public void PreparePredicted(INetworkEntity entity) => Attach(StandaloneEntity.Of(entity));

        private void Attach(StandaloneEntity instance)
        {
            if (physics != null)
            {
                instance.AttachBodies(physics);
            }
        }

        private static void Deactivate(IReadOnlyList<StandaloneEntity> nested)
        {
            foreach (StandaloneEntity child in nested)
            {
                child.Active = false;
                Deactivate(child.Nested);
            }
        }

        private static void PlaceUnder(StandaloneEntity instance, StandaloneEntity parent, in SpawnedObject spawned)
        {
            instance.SetParent(null);
            Place(instance, spawned);
            instance.SetParent(parent);
        }

        private static void Place(StandaloneEntity instance, in SpawnedObject spawned)
        {
            instance.Position = spawned.Position;
            instance.Rotation = spawned.Rotation;
            instance.Scale = spawned.Scale;
        }
    }

    internal sealed class StandaloneClientSceneHost : ISceneHost
    {
        private readonly FomoxaRegistry registry;
        private readonly ISceneFiles files;
        private readonly StandaloneBehaviours behaviours;
        private readonly StandaloneClientEntityBackend entities;
        private readonly NetworkLog log;

        private readonly IPhysicsScenes physics;

        public StandaloneClientSceneHost(FomoxaRegistry registry, ISceneFiles files, StandaloneBehaviours behaviours, StandaloneClientEntityBackend entities, NetworkLog log, IPhysicsScenes physics, IReadOnlyList<SceneFile> bootScenes)
        {
            this.physics = physics;
            this.registry = registry;
            this.files = files;
            this.behaviours = behaviours;
            this.entities = entities;
            this.log = log;
            foreach (SceneFile file in bootScenes)
            {
                entities.AddBootScene(StandaloneSceneObjects.Build(file, behaviours));
            }
        }

        public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics scenePhysics, Action<float> progress, Action loaded, Action failed)
        {
            if (!files.Knows(sceneId))
            {
                return false;
            }

            SceneFile file;
            List<StandaloneEntity> sceneObjects;
            try
            {
                file = StandaloneSceneObjects.Read(registry, files, sceneId);
                sceneObjects = StandaloneSceneObjects.Build(file, behaviours);
            }
            catch (Exception exception)
            {
                log.Exception(exception);
                failed();
                return true;
            }

            entities.AddScene(scene, sceneObjects);
            physics?.LoadScene(scene, file);
            loaded();
            return true;
        }

        public void Unload(NetworkScene scene, Action unloaded)
        {
            if (entities.RemoveScene(scene))
            {
                physics?.UnloadScene(scene);
            }

            unloaded();
        }
    }

    internal sealed class StandalonePredictionBackend : IClientPredictionBackend
    {
        private readonly IPhysicsScenes physics;

        public StandalonePredictionBackend(IPhysicsScenes physics)
        {
            this.physics = physics;
        }

        public void WorldsOf(INetworkEntity entity, List<IPhysicsSimulation> worlds) => physics?.WorldsOf(entity, worlds);

        public PhysicsHistory HistoryOf(IPhysicsSimulation world, int capacity) =>
            physics != null ? physics.HistoryOf(world, capacity) : throw new NotSupportedException("the standalone backend has no physics worlds");

        public void PlaceProxy(INetworkEntity entity)
        {
            if (physics != null)
            {
                StandaloneEntity.Of(entity).PlaceProxies(physics);
            }
        }

        public void EndProxy(INetworkEntity entity) => physics?.EndProxy(entity);

        public void ForgetDestroyedProxies()
        {
        }

        public void BeginCorrection(INetworkEntity entity)
        {
        }

        public void EndCorrection(INetworkEntity entity, uint tick)
        {
        }
    }
}
