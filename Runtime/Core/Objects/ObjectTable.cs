using System;
using System.Collections.Generic;

namespace Fomoxa.Networking.Objects
{
    internal readonly struct ObjectRow
    {
        public ObjectRow(uint objectId, uint prefabId, ulong ownerId)
            : this(objectId, prefabId, 0, ownerId)
        {
        }

        public ObjectRow(uint objectId, uint prefabId, ulong sceneObjectId, ulong ownerId)
            : this(objectId, prefabId, sceneObjectId, ownerId, default)
        {
        }

        public ObjectRow(uint objectId, uint prefabId, ulong sceneObjectId, ulong ownerId, NetworkScene scene)
            : this(objectId, prefabId, sceneObjectId, ownerId, scene, 0)
        {
        }

        public ObjectRow(uint objectId, uint prefabId, ulong sceneObjectId, ulong ownerId, NetworkScene scene, uint parentId)
            : this(objectId, prefabId, sceneObjectId, ownerId, scene, parentId, false, 0)
        {
        }

        public ObjectRow(uint objectId, uint prefabId, ulong sceneObjectId, ulong ownerId, NetworkScene scene, uint parentId, bool isNested, ushort nestedIndex)
        {
            ObjectId = objectId;
            PrefabId = prefabId;
            SceneObjectId = sceneObjectId;
            OwnerId = ownerId;
            Scene = scene;
            ParentId = parentId;
            IsNested = isNested;
            NestedIndex = nestedIndex;
        }

        public uint ObjectId { get; }

        public uint PrefabId { get; }

        public ulong SceneObjectId { get; }

        public ulong OwnerId { get; }

        public NetworkScene Scene { get; }

        public uint ParentId { get; }

        public bool IsNested { get; }

        public ushort NestedIndex { get; }

        internal ObjectRow With(ulong ownerId, NetworkScene scene, uint parentId) =>
            new ObjectRow(ObjectId, PrefabId, SceneObjectId, ownerId, scene, parentId, IsNested, NestedIndex);
    }

    internal sealed class ObjectTable
    {
        private readonly Dictionary<uint, LinkedListNode<ObjectRow>> index = new Dictionary<uint, LinkedListNode<ObjectRow>>();
        private readonly LinkedList<ObjectRow> spawnOrder = new LinkedList<ObjectRow>();
        private readonly Dictionary<uint, List<uint>> children = new Dictionary<uint, List<uint>>();

        public int Count => index.Count;

        public bool Contains(uint objectId) => index.ContainsKey(objectId);

        public bool TryGet(uint objectId, out ObjectRow row)
        {
            if (index.TryGetValue(objectId, out LinkedListNode<ObjectRow> node))
            {
                row = node.Value;
                return true;
            }

            row = default;
            return false;
        }

        public bool TryAdd(ObjectRow row)
        {
            var node = new LinkedListNode<ObjectRow>(row);
            if (!index.TryAdd(row.ObjectId, node))
            {
                return false;
            }

            spawnOrder.AddLast(node);
            AddChild(row.ParentId, row.ObjectId);
            return true;
        }

        public void Add(ObjectRow row)
        {
            if (!TryAdd(row))
            {
                throw new ArgumentException($"object id {row.ObjectId} is already in the table", nameof(row));
            }
        }

        public bool Remove(uint objectId)
        {
            if (!index.Remove(objectId, out LinkedListNode<ObjectRow> node))
            {
                return false;
            }

            spawnOrder.Remove(node);
            RemoveChild(node.Value.ParentId, objectId);
            return true;
        }

        public IReadOnlyList<uint> ChildrenOf(uint objectId) =>
            children.TryGetValue(objectId, out List<uint> found) ? found : (IReadOnlyList<uint>)Array.Empty<uint>();

        public bool SetParent(uint objectId, uint parentId, out uint previousParentId)
        {
            if (!index.TryGetValue(objectId, out LinkedListNode<ObjectRow> node))
            {
                previousParentId = 0;
                return false;
            }

            ObjectRow row = node.Value;
            previousParentId = row.ParentId;
            if (previousParentId == parentId)
            {
                return true;
            }

            RemoveChild(previousParentId, objectId);
            node.Value = row.With(row.OwnerId, row.Scene, parentId);
            AddChild(parentId, objectId);
            return true;
        }

        public bool IsInSubtree(uint objectId, uint rootId)
        {
            uint current = objectId;
            for (int depth = 0; current != 0 && depth <= index.Count; depth++)
            {
                if (current == rootId)
                {
                    return true;
                }

                current = index.TryGetValue(current, out LinkedListNode<ObjectRow> node) ? node.Value.ParentId : 0;
            }

            return false;
        }

        public bool SetOwner(uint objectId, ulong ownerId, out ulong previousOwnerId)
        {
            if (!index.TryGetValue(objectId, out LinkedListNode<ObjectRow> node))
            {
                previousOwnerId = 0;
                return false;
            }

            ObjectRow row = node.Value;
            previousOwnerId = row.OwnerId;
            node.Value = row.With(ownerId, row.Scene, row.ParentId);
            return true;
        }

        public bool SetScene(uint objectId, NetworkScene scene, out NetworkScene previousScene)
        {
            if (!index.TryGetValue(objectId, out LinkedListNode<ObjectRow> node))
            {
                previousScene = default;
                return false;
            }

            ObjectRow row = node.Value;
            previousScene = row.Scene;
            node.Value = row.With(row.OwnerId, scene, row.ParentId);
            return true;
        }

        public void Clear()
        {
            index.Clear();
            spawnOrder.Clear();
            children.Clear();
        }

        public void CopyIdsTo(List<uint> objectIds)
        {
            foreach (ObjectRow row in spawnOrder)
            {
                objectIds.Add(row.ObjectId);
            }
        }

        public LinkedList<ObjectRow>.Enumerator GetEnumerator() => spawnOrder.GetEnumerator();

        private void AddChild(uint parentId, uint objectId)
        {
            if (parentId == 0)
            {
                return;
            }

            if (!children.TryGetValue(parentId, out List<uint> found))
            {
                found = new List<uint>();
                children.Add(parentId, found);
            }

            found.Add(objectId);
        }

        private void RemoveChild(uint parentId, uint objectId)
        {
            if (parentId == 0 || !children.TryGetValue(parentId, out List<uint> found))
            {
                return;
            }

            found.Remove(objectId);
            if (found.Count == 0)
            {
                children.Remove(parentId);
            }
        }
    }
}
