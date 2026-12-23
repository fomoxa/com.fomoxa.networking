using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Standalone
{
    internal sealed class StandaloneServerEntityBackend : IServerEntityBackend
    {
        private readonly StandalonePrefabs prefabs;

        private readonly IPhysicsScenes physics;
        private readonly HashSet<StandaloneEntity> parented = new HashSet<StandaloneEntity>();

        public StandaloneServerEntityBackend(StandalonePrefabs prefabs, IPhysicsScenes physics)
        {
            this.physics = physics;
            this.prefabs = prefabs;
        }

        public string NameOf(INetworkEntity entity) =>
            entity.SceneObjectId != 0 ? $"scene object 0x{entity.SceneObjectId:X16}" : $"prefab 0x{entity.PrefabId:X8}";

        public void ValidateSpawn(INetworkEntity entity)
        {
            if (StandaloneEntity.Of(entity) == null)
            {
                throw new ArgumentException($"{entity.GetType().Name} is not a NetworkObject; the console backend spawns NetworkObject", nameof(entity));
            }
        }

        public uint FingerprintOf(INetworkEntity entity, bool isSceneObject)
        {
            if (isSceneObject)
            {
                return StandaloneEntity.Of(entity).SceneFingerprint;
            }

            if (prefabs.TryGet(entity.PrefabId, out uint fingerprint, out Func<StandaloneEntity> _))
            {
                return fingerprint;
            }

            throw new ArgumentException($"prefab id 0x{entity.PrefabId:X8} is not registered; register it with Prefabs.Register", nameof(entity));
        }

        public NetworkScene SceneOf(INetworkEntity entity) => StandaloneEntity.Of(entity).Scene;

        public Func<NetworkScene, bool> HasScene { get; set; }

        public void MoveToScene(INetworkEntity entity, NetworkScene scene)
        {
            if (scene != default && (HasScene == null || !HasScene(scene)))
            {
                throw new InvalidOperationException($"{scene} is still loading; move objects into it once it has loaded");
            }

            StandaloneEntity.Of(entity).MoveTo(scene, physics);
        }

        public bool HasDynamicBody(INetworkEntity entity) => StandaloneEntity.Of(entity).HasDynamicBody();

        public void SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays)
        {
            var standalone = StandaloneEntity.Of(entity);
            standalone.SetParent(StandaloneEntity.Of(parent), worldPositionStays);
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

        public void PrepareSpawn(INetworkEntity entity)
        {
            var standalone = StandaloneEntity.Of(entity);
            if (standalone.ActivateOnSpawn)
            {
                standalone.ActivateOnSpawn = false;
                standalone.Active = true;
            }

            if (standalone.NestedParent != null)
            {
                parented.Add(standalone);
            }

            if (physics != null)
            {
                standalone.AttachBodies(physics);
            }
        }

        public void Activate(INetworkEntity entity) => StandaloneEntity.Of(entity).Active = true;

        public void End(INetworkEntity entity, bool isSceneObject)
        {
            var standalone = StandaloneEntity.Of(entity);
            if (parented.Remove(standalone))
            {
                standalone.SetParent(null);
            }

            if (physics != null)
            {
                StandaloneEntity.Of(entity).DetachBodies(physics);
            }

            if (!isSceneObject)
            {
                prefabs.Ended?.Invoke(entity);
            }
        }

        public INetworkEntity CreatePredicted(uint prefabId, uint fingerprint, Vector3 position, Quaternion rotation, Vector3 scale, NetworkScene scene)
        {
            if (!prefabs.TryGet(prefabId, out uint registered, out Func<StandaloneEntity> create) || registered != fingerprint)
            {
                return null;
            }

            StandaloneEntity instance = create()
                ?? throw new InvalidOperationException($"the factory of prefab 0x{prefabId:X8} returned no NetworkObject");
            if (instance.Record != null)
            {
                throw new InvalidOperationException($"the factory of prefab 0x{prefabId:X8} returned an entity that is already spawned");
            }

            instance.Scene = scene;
            instance.Position = position;
            instance.Rotation = rotation;
            instance.Scale = scale;
            return instance.Representation;
        }

        public INetworkEntity NestedParentOf(INetworkEntity entity, out ushort index)
        {
            var standalone = StandaloneEntity.Of(entity);
            index = standalone.NestedIndex;
            return standalone.NestedParent?.Representation;
        }

        public void CollectNestedToSpawn(INetworkEntity entity, List<INetworkEntity> nested)
        {
            foreach (StandaloneEntity child in StandaloneEntity.Of(entity).Nested)
            {
                if (child.Active)
                {
                    nested.Add(child.Representation);
                }
            }
        }

        public void EndNested(INetworkEntity entity, bool alone)
        {
            var standalone = StandaloneEntity.Of(entity);
            parented.Remove(standalone);
            if (alone)
            {
                standalone.Active = false;
            }

            if (physics != null)
            {
                standalone.DetachBodies(physics);
            }
        }
    }

    internal sealed class StandaloneServerSceneHost : IServerSceneHost
    {
        private readonly FomoxaRegistry registry;
        private readonly ISceneFiles files;
        private readonly StandaloneBehaviours behaviours;
        private readonly Dictionary<NetworkScene, List<StandaloneEntity>> scenes = new Dictionary<NetworkScene, List<StandaloneEntity>>();
        private readonly List<SceneFile> bootFiles = new List<SceneFile>();
        private readonly List<StandaloneEntity> bootObjects = new List<StandaloneEntity>();

        private readonly IPhysicsScenes physics;

        public StandaloneServerSceneHost(FomoxaRegistry registry, ISceneFiles files, StandaloneBehaviours behaviours, IPhysicsScenes physics, IReadOnlyList<SceneFile> bootScenes)
        {
            this.physics = physics;
            this.registry = registry;
            this.files = files;
            this.behaviours = behaviours;
            bootFiles.AddRange(bootScenes);
        }

        public bool Knows(uint sceneId) => files.Knows(sceneId);

        public void PresentSceneObjects(List<INetworkEntity> found)
        {
            bootObjects.Clear();
            foreach (SceneFile file in bootFiles)
            {
                List<StandaloneEntity> sceneObjects = StandaloneSceneObjects.Build(file, behaviours);
                bootObjects.AddRange(sceneObjects);
                foreach (StandaloneEntity sceneObject in sceneObjects)
                {
                    found.Add(sceneObject.Representation);
                }
            }
        }

        public bool Has(NetworkScene scene) => scenes.ContainsKey(scene);

        public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics scenePhysics, Func<bool> accept, Action loaded, Action<Exception> failed)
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
                failed(exception);
                return true;
            }

            foreach (StandaloneEntity sceneObject in sceneObjects)
            {
                sceneObject.Scene = scene;
            }

            if (!accept())
            {
                return true;
            }

            scenes.Add(scene, sceneObjects);
            physics?.LoadScene(scene, file);
            loaded();
            return true;
        }

        public void Unload(NetworkScene scene, Action unloaded)
        {
            if (scenes.Remove(scene))
            {
                physics?.UnloadScene(scene);
            }

            unloaded();
        }

        public void SceneObjectsOf(NetworkScene scene, List<INetworkEntity> found)
        {
            if (scenes.TryGetValue(scene, out List<StandaloneEntity> sceneObjects))
            {
                foreach (StandaloneEntity sceneObject in sceneObjects)
                {
                    found.Add(sceneObject.Representation);
                }
            }
        }

        public bool Holds(NetworkScene scene, INetworkEntity entity) =>
            StandaloneEntity.Of(entity) is StandaloneEntity standalone
            && scenes.TryGetValue(scene, out List<StandaloneEntity> sceneObjects)
            && sceneObjects.Contains(standalone);
    }
}
