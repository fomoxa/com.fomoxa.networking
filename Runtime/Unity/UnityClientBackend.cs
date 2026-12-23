using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    internal sealed class UnityClientEntityBackend : IClientEntityBackend
    {
        private readonly PrefabRegistry prefabs;
        private readonly Dictionary<(NetworkScene, ulong), NetworkObject> sceneObjects = new Dictionary<(NetworkScene, ulong), NetworkObject>();
        private readonly Dictionary<NetworkScene, Scene> clientScenes = new Dictionary<NetworkScene, Scene>();
        private readonly Dictionary<Scene, NetworkScene> instancesByScene = new Dictionary<Scene, NetworkScene>();

        public UnityClientEntityBackend(NetworkManager manager, PrefabRegistry prefabs)
        {
            Manager = manager;
            this.prefabs = prefabs;
        }

        public NetworkManager Manager { get; }

        public NetworkPhysics Physics { get; set; }

        public Func<IReadOnlyList<NetworkObject>> FindSceneObjects { get; set; } = SceneObjects.InLoadedScenes;

        public bool TryGetScene(NetworkScene networkScene, out Scene scene) => clientScenes.TryGetValue(networkScene, out scene);

        public NetworkScene SceneOf(Scene scene) =>
            scene.IsValid() && instancesByScene.TryGetValue(scene, out NetworkScene networkScene) ? networkScene : default;

        public void AddScene(NetworkScene networkScene, Scene scene)
        {
            clientScenes[networkScene] = scene;
            instancesByScene[scene] = networkScene;
            Prepare(scene);
        }

        public bool RemoveScene(NetworkScene networkScene, out Scene scene)
        {
            if (!clientScenes.Remove(networkScene, out scene))
            {
                return false;
            }

            instancesByScene.Remove(scene);
            ForgetSceneObjectsOf(networkScene);
            return true;
        }

        public void PreparePredicted(INetworkEntity entity)
        {
            var networkObject = (NetworkObject)entity;
            if (networkObject.TakenFromPool)
            {
                networkObject.TakenFromPool = false;
                networkObject.gameObject.SetActive(true);
                networkObject.SettleBodies();
            }

            networkObject.CollectBehaviours();
        }

        public SpawnResult CheckPrefab(in SpawnedObject spawned)
        {
            if (!prefabs.TryGet(spawned.PrefabId, out PrefabEntry entry))
            {
                return SpawnResult.UnknownPrefab;
            }

            return entry.Fingerprint == spawned.PrefabFingerprint ? SpawnResult.Spawned : SpawnResult.IncompatiblePrefab;
        }

        public INetworkEntity Create(in SpawnedObject spawned)
        {
            prefabs.TryGet(spawned.PrefabId, out PrefabEntry entry);
            NetworkObject instance = entry.Pooled ? TakePooled(entry, spawned) : Create(entry, spawned);
            instance.MarkNested();
            instance.HideNested();
            if (spawned.Scene != default && clientScenes.TryGetValue(spawned.Scene, out Scene scene))
            {
                SceneManager.MoveGameObjectToScene(instance.gameObject, scene);
            }

            return instance;
        }

        public SpawnResult PlaceNested(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
        {
            IReadOnlyList<NetworkObject> nested = ((NetworkObject)parent).NestedChildren;
            NetworkObject instance = spawned.NestedIndex < nested.Count ? nested[spawned.NestedIndex] : null;
            entity = instance;
            if (instance == null || instance.IsSpawned)
            {
                return SpawnResult.InvalidSpawn;
            }

            instance.PlaceInHierarchy(spawned.Position.ToUnity(), spawned.Rotation.ToUnity(), spawned.Scale.ToUnity());
            instance.CollectBehaviours();
            instance.gameObject.SetActive(true);
            return SpawnResult.Spawned;
        }

        public SpawnResult PlaceSceneObject(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity)
        {
            if (!sceneObjects.TryGetValue((spawned.Scene, spawned.SceneObjectId), out NetworkObject instance) || instance == null)
            {
                entity = null;
                return SpawnResult.UnknownSceneObject;
            }

            entity = instance;
            if (!PrefabHash.TryDescribeSceneObject(instance, out uint fingerprint, out string _) || fingerprint != spawned.PrefabFingerprint)
            {
                return SpawnResult.IncompatibleSceneObject;
            }

            if (instance.NestedParent != (NetworkObject)parent)
            {
                return SpawnResult.InvalidSpawn;
            }

            instance.PlaceInHierarchy(spawned.Position.ToUnity(), spawned.Rotation.ToUnity(), spawned.Scale.ToUnity());
            instance.CollectBehaviours();
            instance.Fingerprint = fingerprint;
            instance.gameObject.SetActive(true);
            return SpawnResult.Spawned;
        }

        public void End(INetworkEntity entity)
        {
            var instance = (NetworkObject)entity;
            if (sceneObjects.TryGetValue(KeyOf(instance), out NetworkObject sceneObject) && sceneObject == instance)
            {
                instance.gameObject.SetActive(false);
                return;
            }

            if (instance.NestedParent != null)
            {
                instance.gameObject.SetActive(false);
                return;
            }

            if (prefabs.TryGet(instance.PrefabId, out PrefabEntry entry))
            {
                Release(entry, instance);
                return;
            }

            instance.DestroyGameObject();
        }

        public void MoveToScene(INetworkEntity entity, NetworkScene scene)
        {
            var networkObject = (NetworkObject)entity;
            Scene target;
            if (scene == default)
            {
                target = SceneManager.GetActiveScene();
                if (SceneOf(target) != default)
                {
                    throw new InvalidOperationException($"the active scene {target.name} is a network scene instance; {networkObject.name} moves out of network scenes into the active scene");
                }
            }
            else if (!clientScenes.TryGetValue(scene, out target))
            {
                throw new InvalidOperationException($"{scene} is not loaded on this client");
            }

            if (networkObject.transform.parent == null)
            {
                if (networkObject.gameObject.scene == target)
                {
                    return;
                }

                SceneManager.MoveGameObjectToScene(networkObject.gameObject, target);
            }

            Physics?.MoveBodies(networkObject);
        }

        public void SetParent(INetworkEntity entity, INetworkEntity parent) =>
            ((NetworkObject)entity).transform.SetParent(parent != null ? ((NetworkObject)parent).transform : null, true);

        public void HideOnHost(INetworkEntity entity) => ((NetworkObject)entity).HideOnHost();

        public void ShowOnHost(INetworkEntity entity) => ((NetworkObject)entity).ShowOnHost();

        public void PrepareSceneObjects()
        {
            sceneObjects.Clear();
            Prepare(FindSceneObjects());
            foreach (Scene scene in clientScenes.Values)
            {
                Prepare(scene);
            }
        }

        private void Prepare(Scene scene)
        {
            var found = new List<NetworkObject>();
            SceneObjects.AddFrom(scene, found);
            Prepare(found);
        }

        public void ForgetDestroyed(NetworkObject networkObject)
        {
            (NetworkScene, ulong) key = KeyOf(networkObject);
            if (sceneObjects.TryGetValue(key, out NetworkObject sceneObject) && sceneObject == networkObject)
            {
                sceneObjects.Remove(key);
            }
        }

        private void ForgetSceneObjectsOf(NetworkScene networkScene)
        {
            var leaving = new List<(NetworkScene, ulong)>();
            foreach (KeyValuePair<(NetworkScene, ulong), NetworkObject> entry in sceneObjects)
            {
                if (entry.Value == null || entry.Key.Item1 == networkScene)
                {
                    leaving.Add(entry.Key);
                }
            }

            foreach ((NetworkScene, ulong) key in leaving)
            {
                sceneObjects.Remove(key);
            }
        }

        private (NetworkScene, ulong) KeyOf(NetworkObject networkObject) =>
            (instancesByScene.TryGetValue(networkObject.gameObject.scene, out NetworkScene networkScene) ? networkScene : default, networkObject.SceneObjectId);

        private void Prepare(IReadOnlyList<NetworkObject> found)
        {
            foreach (NetworkObject sceneObject in found)
            {
                if (sceneObject.IsSpawned || !sceneObjects.TryAdd(KeyOf(sceneObject), sceneObject))
                {
                    continue;
                }

                sceneObject.MarkNested();

                sceneObject.gameObject.SetActive(false);
            }
        }

        private NetworkObject TakePooled(PrefabEntry entry, in SpawnedObject spawnedObject)
        {
            NetworkObject instance = prefabs.ClientPool.Take(entry);
            try
            {
                instance.transform.SetParent(null, false);
                Scene activeScene = SceneManager.GetActiveScene();
                if (instance.gameObject.scene != activeScene)
                {
                    SceneManager.MoveGameObjectToScene(instance.gameObject, activeScene);
                }

                instance.PrepareReuse(spawnedObject.Position.ToUnity(), spawnedObject.Rotation.ToUnity(), spawnedObject.Scale.ToUnity());
                instance.CollectBehaviours();
                instance.gameObject.SetActive(true);
                instance.SettleBodies();
            }
            catch
            {
                Release(entry, instance);
                throw;
            }

            return instance;
        }

        private NetworkObject Create(PrefabEntry entry, in SpawnedObject spawnedObject)
        {
            Vector3 position = spawnedObject.Position.ToUnity();
            Quaternion rotation = spawnedObject.Rotation.ToUnity();
            NetworkObject instance;
            if (entry.Create == null)
            {
                instance = UnityEngine.Object.Instantiate(entry.Prefab, position, rotation);
            }
            else
            {
                instance = entry.Create(position, rotation);
                if (instance == null)
                {
                    throw new InvalidOperationException($"the factory of prefab 0x{entry.PrefabId:X8} returned no NetworkObject");
                }

                if (instance.IsSpawned)
                {
                    throw new InvalidOperationException($"the factory of prefab 0x{entry.PrefabId:X8} returned {instance.name}, which is already spawned");
                }
            }

            try
            {
                instance.transform.localScale = spawnedObject.Scale.ToUnity();
                instance.SetPrefabId(entry.PrefabId);
                instance.CollectBehaviours();
            }
            catch
            {
                Release(entry, instance);
                throw;
            }

            return instance;
        }

        private void Release(PrefabEntry entry, NetworkObject instance)
        {
            if (entry.Pooled && !instance.LostNested())
            {
                Physics?.ForgetBodies(instance);
                prefabs.ClientPool.Put(entry, instance);
                return;
            }

            if (entry.Release != null)
            {
                entry.Release(instance);
                return;
            }

            instance.DestroyGameObject();
        }
    }

    internal sealed class UnityClientSceneHost : ISceneHost
    {
        private readonly SceneRegistry registry;
        private readonly UnityClientEntityBackend entities;
        private readonly Dictionary<NetworkScene, ISceneLoader> loaders = new Dictionary<NetworkScene, ISceneLoader>();
        private readonly OwnSceneWorlds ownWorlds;

        public UnityClientSceneHost(SceneRegistry registry, UnityClientEntityBackend entities, OwnSceneWorlds ownWorlds)
        {
            this.registry = registry;
            this.entities = entities;
            this.ownWorlds = ownWorlds;
        }

        public bool TryLoad(NetworkScene networkScene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed)
        {
            if (!registry.TryGet(sceneId, out ISceneLoader loader))
            {
                return false;
            }

            loader.Load(
                SceneLoadRequest.Of(networkScene, sceneId, physics),
                progress,
                scene =>
                {
                    loaders[networkScene] = loader;
                    entities.AddScene(networkScene, scene);
                    if (physics == ScenePhysics.Own)
                    {
                        ownWorlds.Add(scene);
                    }

                    loaded();
                },
                exception =>
                {
                    Debug.LogException(exception);
                    failed();
                });
            return true;
        }

        public void Unload(NetworkScene networkScene, Action unloaded)
        {
            if (!loaders.Remove(networkScene, out ISceneLoader loader) || !entities.RemoveScene(networkScene, out Scene scene))
            {
                unloaded();
                return;
            }

            ownWorlds.Remove(scene);
            loader.Unload(scene, unloaded);
        }
    }

    internal sealed class UnityPredictionBackend : IClientPredictionBackend
    {
        public NetworkPhysics Physics { get; set; }

        public void WorldsOf(INetworkEntity entity, List<IPhysicsSimulation> worlds)
        {
            Physics?.WorldsOf(((NetworkObject)entity).gameObject.scene, worlds);
        }

        public PhysicsHistory HistoryOf(IPhysicsSimulation world, int capacity) => Physics.HistoryOf(world, capacity);

        public void PlaceProxy(INetworkEntity entity) => Physics?.PlaceProxy((NetworkObject)entity);

        public void EndProxy(INetworkEntity entity) => Physics?.EndProxy((NetworkObject)entity);

        public void ForgetDestroyedProxies() => Physics?.ForgetDestroyedProxies();

        public void BeginCorrection(INetworkEntity entity)
        {
            foreach (NetworkBehaviour behaviour in ((NetworkObject)entity).Behaviours)
            {
                (behaviour as NetworkTransform)?.BeginCorrection();
            }
        }

        public void EndCorrection(INetworkEntity entity, uint tick)
        {
            foreach (NetworkBehaviour behaviour in ((NetworkObject)entity).Behaviours)
            {
                (behaviour as NetworkTransform)?.EndCorrection(tick);
            }
        }
    }
}
