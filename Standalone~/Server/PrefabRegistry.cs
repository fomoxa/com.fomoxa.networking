using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    public sealed class PrefabRegistry
    {
        private readonly Dictionary<uint, Entry> entries = new Dictionary<uint, Entry>();
        private readonly Dictionary<uint, Stack<NetworkObject>> pool = new Dictionary<uint, Stack<NetworkObject>>();
        private readonly NetworkManager manager;
        private bool poolRunning;

        internal PrefabRegistry(NetworkManager manager)
        {
            this.manager = manager;
            Behaviours.Represent = Represent;
            Standalone.Ended = Return;
        }

        internal StandalonePrefabs Standalone { get; } = new StandalonePrefabs();

        internal StandaloneBehaviours Behaviours { get; } = new StandaloneBehaviours();

        public void Register(uint prefabId, uint fingerprint, Func<NetworkBehaviour[]> createBehaviours, PrefabOptions options = null)
        {
            if (createBehaviours == null)
            {
                throw new ArgumentNullException(nameof(createBehaviours));
            }

            options ??= new PrefabOptions();
            if (options.WarmupCount < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(options), $"the warmup count of prefab 0x{prefabId:X8} is negative");
            }

            var entry = new Entry(prefabId, createBehaviours, options);
            Standalone.Register(prefabId, fingerprint, () => Create(entry).Entity);
            entries.Add(prefabId, entry);
        }

        public void RegisterSceneBehaviour<T>(Func<T> create)
            where T : NetworkBehaviour
        {
            if (create == null)
            {
                throw new ArgumentNullException(nameof(create));
            }

            string typeName = typeof(T).FullName;
            Behaviours.Register(typeName, site =>
            {
                T created = create() ?? throw new InvalidOperationException($"the factory of scene behaviour {typeName} returned no behaviour");
                if (created.Site.TryGetBody(out ChildBody placed))
                {
                    throw new InvalidOperationException($"scene behaviour {typeName} is placed on {placed} by OnBody, but a scene behaviour takes its place from the scene file");
                }

                created.Site = site;
                return created.Core;
            });
        }

        public NetworkObject Take(uint prefabId, Vector3 position, Quaternion rotation, NetworkScene scene = default)
        {
            if (!entries.TryGetValue(prefabId, out Entry entry))
            {
                throw new ArgumentException($"prefab id 0x{prefabId:X8} is not registered", nameof(prefabId));
            }

            if (scene != default && !manager.ServerManager.Scenes.Contains(scene))
            {
                throw new ArgumentException($"{scene} is not a network scene of this server", nameof(scene));
            }

            NetworkObject instance = entry.Options.Pooled && pool.TryGetValue(prefabId, out Stack<NetworkObject> waiting) && waiting.Count > 0
                ? waiting.Pop()
                : Create(entry);
            instance.PrepareTake(position, rotation, scene);
            return instance;
        }

        internal void StartPool()
        {
            pool.Clear();
            poolRunning = true;
            foreach (Entry entry in entries.Values)
            {
                if (!entry.Options.Pooled)
                {
                    continue;
                }

                Stack<NetworkObject> waiting = StackOf(entry.PrefabId);
                for (int count = 0; count < entry.Options.WarmupCount; count++)
                {
                    waiting.Push(Create(entry));
                }
            }
        }

        internal void StopPool()
        {
            poolRunning = false;
            pool.Clear();
        }

        internal int PooledCountOf(uint prefabId) => pool.TryGetValue(prefabId, out Stack<NetworkObject> waiting) ? waiting.Count : 0;

        private void Return(INetworkEntity entity)
        {
            if (poolRunning && entity is NetworkObject instance && entries.TryGetValue(instance.PrefabId, out Entry entry) && entry.Options.Pooled)
            {
                StackOf(entry.PrefabId).Push(instance);
            }
        }

        private Stack<NetworkObject> StackOf(uint prefabId)
        {
            if (!pool.TryGetValue(prefabId, out Stack<NetworkObject> waiting))
            {
                waiting = new Stack<NetworkObject>();
                pool.Add(prefabId, waiting);
            }

            return waiting;
        }

        private NetworkObject Create(Entry entry)
        {
            NetworkBehaviour[] behaviours = entry.CreateBehaviours()
                ?? throw new InvalidOperationException($"the behaviour factory of prefab 0x{entry.PrefabId:X8} returned no behaviours");
            var cores = new EntityBehaviour[behaviours.Length];
            for (int index = 0; index < behaviours.Length; index++)
            {
                NetworkBehaviour behaviour = behaviours[index]
                    ?? throw new InvalidOperationException($"the behaviour factory of prefab 0x{entry.PrefabId:X8} returned no behaviour at index {index}");
                if (behaviour.NetworkObject != null)
                {
                    throw new InvalidOperationException($"the behaviour factory of prefab 0x{entry.PrefabId:X8} returned a {behaviour.GetType().Name} that already belongs to an object");
                }

                if (behaviour.Site.TryGetBody(out ChildBody body) && body.Index >= ChildCount(entry.Options.Bodies, body))
                {
                    throw new InvalidOperationException($"behaviour {index} of prefab 0x{entry.PrefabId:X8}, a {behaviour.GetType().Name}, is on {body}, but the prefab has {ChildCount(entry.Options.Bodies, body)} such child bodies");
                }

                cores[index] = behaviour.Core;
            }

            var entity = new StandaloneEntity(entry.PrefabId, cores)
            {
                DespawnWithOwner = entry.Options.DespawnWithOwner,
                Visibility = entry.Options.Visibility,
                ObserverRules = entry.Options.ObserverRules,
                LagCompensated = entry.Options.LagCompensated,
                AllowPredictedSpawn = entry.Options.AllowPredictedSpawn,
                AllowTakeOwnership = entry.Options.AllowTakeOwnership,
                Described = entry.Options.Bodies,
            };
            return new NetworkObject(entity, behaviours, manager);
        }

        internal static IReadOnlyList<IObserverRule> CopyRules(IReadOnlyList<IObserverRule> rules)
        {
            if (rules == null || rules.Count == 0)
            {
                return Array.Empty<IObserverRule>();
            }

            var copy = new IObserverRule[rules.Count];
            for (int index = 0; index < copy.Length; index++)
            {
                copy[index] = rules[index];
            }

            return copy;
        }

        private static int ChildCount(PrefabBodies bodies, ChildBody body) => body.Is2D ? bodies.ChildBodies2D.Count : bodies.ChildBodies.Count;

        private void Represent(StandaloneEntity entity)
        {
            var behaviours = new NetworkBehaviour[entity.EntityBehaviours.Count];
            for (int index = 0; index < behaviours.Length; index++)
            {
                behaviours[index] = NetworkBehaviour.OwnerOf(entity.EntityBehaviours[index])
                    ?? throw new InvalidOperationException($"scene object 0x{entity.SceneObjectId:X16} has a behaviour that is not a NetworkBehaviour");
            }

            _ = new NetworkObject(entity, behaviours, manager);
        }

        private sealed class Entry
        {
            public Entry(uint prefabId, Func<NetworkBehaviour[]> createBehaviours, PrefabOptions options)
            {
                PrefabId = prefabId;
                CreateBehaviours = createBehaviours;
                Options = new PrefabOptions
                {
                    Bodies = options.Bodies ?? PrefabBodies.None,
                    Pooled = options.Pooled,
                    WarmupCount = options.WarmupCount,
                    DespawnWithOwner = options.DespawnWithOwner,
                    Visibility = options.Visibility,
                    ObserverRules = CopyRules(options.ObserverRules),
                    LagCompensated = options.LagCompensated,
                    AllowPredictedSpawn = options.AllowPredictedSpawn,
                    AllowTakeOwnership = options.AllowTakeOwnership,
                };
            }

            public uint PrefabId { get; }

            public Func<NetworkBehaviour[]> CreateBehaviours { get; }

            public PrefabOptions Options { get; }
        }
    }
}
