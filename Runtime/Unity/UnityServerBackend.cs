using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    internal sealed class UnityServerEntityBackend : IServerEntityBackend
    {
        private readonly PrefabRegistry prefabs;
        private readonly UnityServerSceneHost scenes;

        public UnityServerEntityBackend(NetworkManager manager, PrefabRegistry prefabs, UnityServerSceneHost scenes)
        {
            Manager = manager;
            this.prefabs = prefabs;
            this.scenes = scenes;
        }

        public NetworkManager Manager { get; }

        public NetworkPhysics Physics { get; set; }

        public string NameOf(INetworkEntity entity) => ((NetworkObject)entity).name;

        public void ValidateSpawn(INetworkEntity entity)
        {
            var networkObject = (NetworkObject)entity;
            if (!networkObject.gameObject.scene.IsValid())
            {
                throw new ArgumentException($"{networkObject.name} is a prefab asset; spawn an instance of it", nameof(networkObject));
            }
        }

        public uint FingerprintOf(INetworkEntity entity, bool isSceneObject)
        {
            var networkObject = (NetworkObject)entity;
            if (isSceneObject)
            {
                if (!PrefabHash.TryDescribeSceneObject(networkObject, out uint fingerprint, out string error))
                {
                    throw new ArgumentException($"{networkObject.name}: {error}", nameof(networkObject));
                }

                return fingerprint;
            }

            if (prefabs.TryGet(networkObject.PrefabId, out PrefabEntry entry))
            {
                return entry.Fingerprint;
            }

            throw new ArgumentException($"prefab id 0x{networkObject.PrefabId:X8} of {networkObject.name} is not registered", nameof(networkObject));
        }

        public NetworkScene SceneOf(INetworkEntity entity) => scenes.SceneOf(((NetworkObject)entity).gameObject.scene);

        public void MoveToScene(INetworkEntity entity, NetworkScene scene)
        {
            var networkObject = (NetworkObject)entity;
            Scene target;
            if (scene == default)
            {
                target = SceneManager.GetActiveScene();
                if (scenes.SceneOf(target) != default)
                {
                    throw new InvalidOperationException($"the active scene {target.name} is a network scene instance; make a scene outside network scenes active before moving {networkObject.name} out of network scenes");
                }
            }
            else if (!scenes.TryGetScene(scene, out target))
            {
                throw new InvalidOperationException($"{scene} is still loading; move {networkObject.name} into it once it has loaded");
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

        public bool HasDynamicBody(INetworkEntity entity)
        {
            var networkObject = (NetworkObject)entity;
            foreach (Rigidbody body in networkObject.OwnComponents<Rigidbody>())
            {
                if (!body.isKinematic || (Physics as RigidbodyPhysics)?.Worlds.IsDisabledDynamic(body) == true)
                {
                    return true;
                }
            }

            foreach (Rigidbody2D body in networkObject.OwnComponents<Rigidbody2D>())
            {
                if ((body.simulated || (Physics as RigidbodyPhysics)?.Worlds.IsDisabled2D(body) == true) && body.bodyType == RigidbodyType2D.Dynamic)
                {
                    return true;
                }
            }

            if (Physics == null || Physics.Backend == PhysicsBackend.Rigidbody)
            {
                return false;
            }

            foreach (PhysicsBody body in Physics.BodiesOf(networkObject))
            {
                if (body.IsValid && body.Kind == BodyKind.Dynamic)
                {
                    return true;
                }
            }

            foreach (PhysicsBody2D body in Physics.Bodies2DOf(networkObject))
            {
                if (body.IsValid && body.Kind == BodyKind.Dynamic)
                {
                    return true;
                }
            }

            return false;
        }

        public void SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays) =>
            ((NetworkObject)entity).transform.SetParent(parent != null ? ((NetworkObject)parent).transform : null, worldPositionStays);

        public void PrepareSpawn(INetworkEntity entity)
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

        public void Activate(INetworkEntity entity)
        {
            var networkObject = (NetworkObject)entity;
            networkObject.DespawnedAlone = false;
            networkObject.gameObject.SetActive(true);
        }

        public void End(INetworkEntity entity, bool isSceneObject)
        {
            var networkObject = (NetworkObject)entity;
            if (isSceneObject)
            {
                networkObject.gameObject.SetActive(false);
                return;
            }

            if (prefabs.TryGet(networkObject.PrefabId, out PrefabEntry entry) && entry.Pooled && !networkObject.LostNested())
            {
                Physics?.ForgetBodies(networkObject);
                prefabs.ServerPool.Put(entry, networkObject);
                return;
            }

            networkObject.DestroyGameObject();
        }

        public INetworkEntity CreatePredicted(uint prefabId, uint fingerprint, System.Numerics.Vector3 position, System.Numerics.Quaternion rotation, System.Numerics.Vector3 scale, NetworkScene scene)
        {
            if (!prefabs.TryGet(prefabId, out PrefabEntry entry) || entry.Fingerprint != fingerprint)
            {
                return null;
            }

            Scene target = SceneManager.GetActiveScene();
            if (scene != default && !scenes.TryGetScene(scene, out target))
            {
                return null;
            }

            NetworkObject instance;
            if (entry.Pooled && entry.Prefab != null)
            {
                instance = prefabs.Take(prefabId, position, rotation, scene);
            }
            else
            {
                instance = entry.Create == null
                    ? UnityEngine.Object.Instantiate(entry.Prefab, position.ToUnity(), rotation.ToUnity())
                    : entry.Create(position.ToUnity(), rotation.ToUnity());
                if (instance == null)
                {
                    throw new InvalidOperationException($"the factory of prefab 0x{prefabId:X8} returned no NetworkObject");
                }

                if (instance.IsSpawned)
                {
                    throw new InvalidOperationException($"the factory of prefab 0x{prefabId:X8} returned {instance.name}, which is already spawned");
                }

                instance.SetPrefabId(entry.PrefabId);
                if (instance.gameObject.scene != target)
                {
                    SceneManager.MoveGameObjectToScene(instance.gameObject, target);
                }
            }

            instance.transform.localScale = scale.ToUnity();
            instance.CollectBehaviours();
            return instance;
        }

        public INetworkEntity NestedParentOf(INetworkEntity entity, out ushort index)
        {
            var networkObject = (NetworkObject)entity;
            NetworkObject parent = networkObject.NestedParent;
            index = parent != null ? networkObject.NestedIndex : (ushort)0;
            return parent;
        }

        public void CollectNestedToSpawn(INetworkEntity entity, List<INetworkEntity> nested)
        {
            foreach (NetworkObject child in ((NetworkObject)entity).NestedChildren)
            {
                if (child != null && child.gameObject.activeSelf)
                {
                    nested.Add(child);
                }
            }
        }

        public void EndNested(INetworkEntity entity, bool alone)
        {
            if (!alone)
            {
                return;
            }

            var networkObject = (NetworkObject)entity;
            networkObject.DespawnedAlone = true;
            networkObject.gameObject.SetActive(false);
        }
    }

    internal sealed class UnityServerSceneHost : IServerSceneHost
    {
        private readonly SceneRegistry registry;
        private readonly Dictionary<NetworkScene, LoadedScene> scenes = new Dictionary<NetworkScene, LoadedScene>();
        private readonly Dictionary<Scene, NetworkScene> instancesByScene = new Dictionary<Scene, NetworkScene>();
        private readonly HashSet<Scene> unloadingScenes = new HashSet<Scene>();
        private readonly OwnSceneWorlds ownWorlds;

        public UnityServerSceneHost(SceneRegistry registry, OwnSceneWorlds ownWorlds)
        {
            this.registry = registry;
            this.ownWorlds = ownWorlds;
        }

        public Func<IReadOnlyList<NetworkObject>> FindSceneObjects { get; set; } = SceneObjects.InLoadedScenes;

        public bool Knows(uint sceneId) => registry.Contains(sceneId);

        public void PresentSceneObjects(List<INetworkEntity> found)
        {
            foreach (NetworkObject sceneObject in FindSceneObjects())
            {
                if (!unloadingScenes.Contains(sceneObject.gameObject.scene))
                {
                    found.Add(sceneObject);
                }
            }
        }

        public bool TryLoad(NetworkScene networkScene, uint sceneId, ScenePhysics physics, Func<bool> accept, Action loaded, Action<Exception> failed)
        {
            if (!registry.TryGet(sceneId, out ISceneLoader loader))
            {
                return false;
            }

            loader.Load(SceneLoadRequest.Of(networkScene, sceneId, physics), IgnoreProgress, scene => Arrive(networkScene, scene, physics, loader, accept, loaded), failed);
            return true;
        }

        public void Unload(NetworkScene networkScene, Action unloaded)
        {
            if (!scenes.Remove(networkScene, out LoadedScene loaded))
            {
                unloaded();
                return;
            }

            Scene scene = loaded.Scene;
            instancesByScene.Remove(scene);
            ownWorlds.Remove(scene);
            unloadingScenes.Add(scene);
            loaded.Loader.Unload(scene, () =>
            {
                unloadingScenes.Remove(scene);
                unloaded();
            });
        }

        public void SceneObjectsOf(NetworkScene networkScene, List<INetworkEntity> found)
        {
            if (!scenes.TryGetValue(networkScene, out LoadedScene loaded))
            {
                return;
            }

            var objects = new List<NetworkObject>();
            SceneObjects.AddFrom(loaded.Scene, objects);
            found.AddRange(objects);
        }

        public bool Holds(NetworkScene networkScene, INetworkEntity entity)
        {
            var networkObject = (NetworkObject)entity;
            return networkObject == null || (scenes.TryGetValue(networkScene, out LoadedScene loaded) && networkObject.gameObject.scene == loaded.Scene);
        }

        public bool TryGetScene(NetworkScene networkScene, out Scene scene)
        {
            if (scenes.TryGetValue(networkScene, out LoadedScene loaded))
            {
                scene = loaded.Scene;
                return true;
            }

            scene = default;
            return false;
        }

        public NetworkScene SceneOf(Scene scene) =>
            scene.IsValid() && instancesByScene.TryGetValue(scene, out NetworkScene networkScene) ? networkScene : default;

        public bool IsUnloading(Scene scene) => unloadingScenes.Contains(scene);

        private static void IgnoreProgress(float progress)
        {
        }

        private void Arrive(NetworkScene networkScene, Scene scene, ScenePhysics physics, ISceneLoader loader, Func<bool> accept, Action loaded)
        {
            if (!accept())
            {
                loader.Unload(scene, () => { });
                return;
            }

            scenes.Add(networkScene, new LoadedScene(scene, loader));
            instancesByScene[scene] = networkScene;
            if (physics == ScenePhysics.Own)
            {
                ownWorlds.Add(scene);
            }

            loaded();
        }

        private readonly struct LoadedScene
        {
            public LoadedScene(Scene scene, ISceneLoader loader)
            {
                Scene = scene;
                Loader = loader;
            }

            public Scene Scene { get; }

            public ISceneLoader Loader { get; }
        }
    }
}
