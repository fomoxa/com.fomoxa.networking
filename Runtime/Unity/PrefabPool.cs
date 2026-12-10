using Fomoxa.Networking;
using System.Collections.Generic;
using UnityEngine;

namespace Fomoxa.Unity
{
    internal sealed class PrefabPool
    {
        private readonly Dictionary<uint, Stack<NetworkObject>> waiting = new Dictionary<uint, Stack<NetworkObject>>();
        private readonly PoolRoot root;

        public PrefabPool(PoolRoot root)
        {
            this.root = root;
        }

        public bool Running { get; private set; }

        public int CountOf(uint prefabId) => waiting.TryGetValue(prefabId, out Stack<NetworkObject> instances) ? instances.Count : 0;

        public void Start(IEnumerable<PrefabEntry> entries)
        {
            Clear();
            Running = true;
            foreach (PrefabEntry entry in entries)
            {
                if (!entry.Pooled)
                {
                    continue;
                }

                for (int count = 0; count < entry.WarmupCount; count++)
                {
                    StackOf(entry.PrefabId).Push(Create(entry));
                }
            }
        }

        public void Stop()
        {
            Running = false;
            Clear();
        }

        public NetworkObject Take(PrefabEntry entry)
        {
            if (waiting.TryGetValue(entry.PrefabId, out Stack<NetworkObject> instances))
            {
                while (instances.Count > 0)
                {
                    NetworkObject instance = instances.Pop();
                    if (instance != null)
                    {
                        return instance;
                    }
                }
            }

            return Create(entry);
        }

        public void Put(PrefabEntry entry, NetworkObject instance)
        {
            instance.TakenFromPool = false;
            if (!Running)
            {
                instance.DestroyGameObject();
                return;
            }

            instance.gameObject.SetActive(false);
            instance.transform.SetParent(root.Transform, false);
            StackOf(entry.PrefabId).Push(instance);
        }

        private NetworkObject Create(PrefabEntry entry)
        {
            NetworkObject instance = Object.Instantiate(entry.Prefab, root.Transform, false);
            instance.gameObject.SetActive(false);
            instance.SetPrefabId(entry.PrefabId);
            return instance;
        }

        private Stack<NetworkObject> StackOf(uint prefabId)
        {
            if (!waiting.TryGetValue(prefabId, out Stack<NetworkObject> instances))
            {
                instances = new Stack<NetworkObject>();
                waiting.Add(prefabId, instances);
            }

            return instances;
        }

        private void Clear()
        {
            foreach (Stack<NetworkObject> instances in waiting.Values)
            {
                foreach (NetworkObject instance in instances)
                {
                    if (instance != null)
                    {
                        instance.DestroyGameObject();
                    }
                }
            }

            waiting.Clear();
        }
    }

    internal sealed class PoolRoot
    {
        private Transform transform;

        public Transform Parent { get; set; }

        public Transform Transform
        {
            get
            {
                if (transform == null)
                {
                    var gameObject = new GameObject("Fomoxa Pool");
                    gameObject.SetActive(false);
                    transform = gameObject.transform;
                    transform.SetParent(Parent, false);
                }

                return transform;
            }
        }
    }
}
