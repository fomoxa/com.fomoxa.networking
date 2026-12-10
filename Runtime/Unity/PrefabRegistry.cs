using System;
using System.Collections.Generic;
using Fomoxa.Unity;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Networking
{
    public sealed class PrefabRegistry
    {
        private readonly Dictionary<uint, PrefabEntry> entries = new Dictionary<uint, PrefabEntry>();
        private readonly PoolRoot poolRoot = new PoolRoot();
        private NetworkManager manager;
        private UnityServerSceneHost serverScenes;

        public PrefabRegistry()
        {
            ServerPool = new PrefabPool(poolRoot);
            ClientPool = new PrefabPool(poolRoot);
        }

        internal PrefabPool ServerPool { get; }

        internal PrefabPool ClientPool { get; }

        public int Count => entries.Count;

        public bool Contains(uint prefabId) => entries.ContainsKey(prefabId);

        public void Register(NetworkObject prefab)
        {
            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            uint prefabId = prefab.PrefabId;
            if (prefabId == 0)
            {
                throw new ArgumentException($"{prefab.name} has no prefab id; the Fomoxa Editor step assigns one when the prefab is saved", nameof(prefab));
            }

            if (entries.TryGetValue(prefabId, out PrefabEntry existing))
            {
                if (existing.Prefab == prefab)
                {
                    return;
                }

                throw new ArgumentException($"prefab id 0x{prefabId:X8} of {prefab.name} is already registered to {existing.Name}", nameof(prefab));
            }

            if (!PrefabHash.TryDescribe(prefab, out uint fingerprint, out string error))
            {
                throw new ArgumentException($"{prefab.name}: {error}", nameof(prefab));
            }

            entries.Add(prefabId, new PrefabEntry(prefabId, fingerprint, prefab, null, null, prefab.Pooled, prefab.WarmupCount));
        }

        public void Register(uint prefabId, uint fingerprint, Func<Vector3, Quaternion, NetworkObject> create, Action<NetworkObject> release = null)
        {
            if (prefabId == 0)
            {
                throw new ArgumentException("prefab id 0 means no prefab", nameof(prefabId));
            }

            if (create == null)
            {
                throw new ArgumentNullException(nameof(create));
            }

            if (entries.TryGetValue(prefabId, out PrefabEntry existing))
            {
                if (existing.Fingerprint == fingerprint && existing.Create == create && existing.Release == release)
                {
                    return;
                }

                throw new ArgumentException($"prefab id 0x{prefabId:X8} is already registered to {existing.Name}", nameof(prefabId));
            }

            entries.Add(prefabId, new PrefabEntry(prefabId, fingerprint, null, create, release, false, 0));
        }

        public void SetFactory(NetworkObject prefab, Func<Vector3, Quaternion, NetworkObject> create, Action<NetworkObject> release = null)
        {
            if (create == null)
            {
                throw new ArgumentNullException(nameof(create));
            }

            if (prefab != null && prefab.Pooled)
            {
                throw new ArgumentException($"{prefab.name} is pooled; a prefab uses either the pool or a factory", nameof(prefab));
            }

            Register(prefab);
            PrefabEntry existing = entries[prefab.PrefabId];
            if (existing.Create != null)
            {
                if (existing.Create == create && existing.Release == release)
                {
                    return;
                }

                throw new ArgumentException($"{prefab.name} already has a factory", nameof(prefab));
            }

            entries[prefab.PrefabId] = new PrefabEntry(existing.PrefabId, existing.Fingerprint, prefab, create, release, false, 0);
        }

        public NetworkObject Take(NetworkObject prefab, Vector3 position, Quaternion rotation, NetworkScene scene = default)
        {
            if (prefab == null)
            {
                throw new ArgumentNullException(nameof(prefab));
            }

            PrefabEntry entry = PooledEntryOf(prefab, nameof(prefab));
            if (entry.Prefab != prefab)
            {
                throw new ArgumentException($"{prefab.name} is not the registered prefab of id 0x{entry.PrefabId:X8}", nameof(prefab));
            }

            return TakeOf(entry, position, rotation, scene);
        }

        public NetworkObject Take(uint prefabId, System.Numerics.Vector3 position, System.Numerics.Quaternion rotation, NetworkScene scene = default)
        {
            if (!entries.TryGetValue(prefabId, out PrefabEntry entry))
            {
                throw new ArgumentException($"prefab id 0x{prefabId:X8} is not registered", nameof(prefabId));
            }

            if (entry.Prefab == null)
            {
                throw new ArgumentException($"prefab id 0x{prefabId:X8} is registered with a factory, not a prefab", nameof(prefabId));
            }

            return TakeOf(entry, position.ToUnity(), rotation.ToUnity(), scene);
        }

        public void Return(NetworkObject instance)
        {
            if (instance == null)
            {
                throw new ArgumentNullException(nameof(instance));
            }

            if (instance.IsSpawned)
            {
                throw new InvalidOperationException($"{instance.name} is spawned; despawn it instead of returning it");
            }

            ServerPool.Put(PooledEntryOf(instance, nameof(instance)), instance);
        }

        internal bool TryGet(uint prefabId, out PrefabEntry entry) => entries.TryGetValue(prefabId, out entry);

        internal IEnumerable<PrefabEntry> Entries => entries.Values;

        internal void Attach(NetworkManager owner, UnityServerSceneHost scenes)
        {
            manager = owner;
            serverScenes = scenes;
            poolRoot.Parent = owner.transform;
        }

        private PrefabEntry PooledEntryOf(NetworkObject networkObject, string parameter)
        {
            if (!entries.TryGetValue(networkObject.PrefabId, out PrefabEntry entry))
            {
                throw new ArgumentException($"prefab id 0x{networkObject.PrefabId:X8} of {networkObject.name} is not registered", parameter);
            }

            if (!entry.Pooled)
            {
                throw new ArgumentException($"{entry.Name} is not pooled; turn on Pooled on its NetworkObject", parameter);
            }

            return entry;
        }

        private NetworkObject TakeOf(PrefabEntry entry, Vector3 position, Quaternion rotation, NetworkScene scene)
        {
            Scene target = TargetOf(scene, entry.Prefab);
            NetworkObject instance = ServerPool.Take(entry);
            instance.transform.SetParent(null, false);
            if (instance.gameObject.scene != target)
            {
                SceneManager.MoveGameObjectToScene(instance.gameObject, target);
            }

            instance.PrepareReuse(position, rotation, entry.Prefab.transform.localScale);
            instance.ShowNestedDespawnedAlone();
            instance.TakenFromPool = true;
            instance.TakenScene = scene;
            instance.CollectBehaviours();
            return instance;
        }

        private Scene TargetOf(NetworkScene scene, NetworkObject prefab)
        {
            if (scene == default)
            {
                return SceneManager.GetActiveScene();
            }

            if (manager == null || manager.ServerManager == null || !manager.ServerManager.Scenes.Contains(scene))
            {
                throw new ArgumentException($"{scene} is not a network scene of this server", nameof(scene));
            }

            if (!serverScenes.TryGetScene(scene, out Scene target))
            {
                throw new InvalidOperationException($"{scene} is still loading; take {prefab.name} into it once it has loaded");
            }

            return target;
        }

        internal uint FingerprintOf(uint prefabId) =>
            entries.TryGetValue(prefabId, out PrefabEntry entry)
                ? entry.Fingerprint
                : throw new InvalidOperationException($"prefab id 0x{prefabId:X8} is not registered");
    }

    internal sealed class PrefabEntry
    {
        public PrefabEntry(uint prefabId, uint fingerprint, NetworkObject prefab, Func<Vector3, Quaternion, NetworkObject> create, Action<NetworkObject> release, bool pooled, int warmupCount)
        {
            PrefabId = prefabId;
            Fingerprint = fingerprint;
            Prefab = prefab;
            Create = create;
            Release = release;
            Pooled = pooled;
            WarmupCount = warmupCount;
        }

        public uint PrefabId { get; }

        public uint Fingerprint { get; }

        public NetworkObject Prefab { get; }

        public Func<Vector3, Quaternion, NetworkObject> Create { get; }

        public Action<NetworkObject> Release { get; }

        public bool Pooled { get; }

        public int WarmupCount { get; }

        public string Name => Prefab != null ? Prefab.name : "a factory";
    }
}
