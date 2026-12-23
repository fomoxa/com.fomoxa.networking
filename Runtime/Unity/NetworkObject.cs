using System.Collections.Generic;
using System;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [DisallowMultipleComponent]
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkObject : MonoBehaviour, IBehaviourLink, INetworkEntity, IEntityBehaviours, IRewindTargets, IEntityObserverRules, IEntityPrediction
    {
        [SerializeField] private uint prefabId;
        [SerializeField] private bool explicitPrefabId;
        [SerializeField] private ulong sceneObjectId;
        [SerializeField] private bool despawnWithOwner = true;
        [SerializeField] private NetworkVisibility visibility = NetworkVisibility.Rule;
        [SerializeField] private ObserverRule[] observerRules = Array.Empty<ObserverRule>();
        [SerializeField] private bool pooled;
        [SerializeField, Min(0)] private int warmupCount;
        [SerializeField] private bool lagCompensated;
        [SerializeField] private bool allowPredictedSpawn;
        [SerializeField] private bool allowTakeOwnership;

        private IObserverRule[] assignedRules;
        private readonly List<Renderer> hiddenRenderers = new List<Renderer>();
        private NetworkBehaviour[] behaviours = Array.Empty<NetworkBehaviour>();
        private readonly NetworkBodyList bodies = new NetworkBodyList();
        private readonly NetworkBody2DList bodies2D = new NetworkBody2DList();
        private EntityBehaviour[] entityBehaviours = Array.Empty<EntityBehaviour>();
        private EntityRecord record;
        private readonly List<NetworkObject> nestedChildren = new List<NetworkObject>();
        private NetworkObject nestedParent;
        private ushort nestedIndex;
        private bool nestedMarked;
        private readonly BodyRewindTargets bodyTargets = new BodyRewindTargets();

        public uint ObjectId => record != null ? record.ObjectId : 0;

        public uint PrefabId => prefabId;

        public ulong SceneObjectId => sceneObjectId;

        public ulong OwnerId
        {
            get
            {
                if (Server != null && Server.Objects.TryGet(ObjectId, out ObjectRow row))
                {
                    return row.OwnerId;
                }

                if (Client != null && Client.Objects.TryGet(ObjectId, out row))
                {
                    return row.OwnerId;
                }

                return 0;
            }
        }

        public bool IsOwner => Client != null && Client.Objects.IsOwner(ObjectId);

        public bool IsSpawned => Server != null || Client != null;

        public void TakeOwnership()
        {
            ClientManager client = Client ?? throw new InvalidOperationException($"{name} is not spawned on a client");
            client.TakeOwnership(this);
        }

        public NetworkManager NetworkManager =>
            (Server?.EntityBackend as UnityServerEntityBackend)?.Manager ?? (Client?.EntityBackend as UnityClientEntityBackend)?.Manager;

        public bool DespawnWithOwner
        {
            get => despawnWithOwner;
            set => despawnWithOwner = value;
        }

        public NetworkVisibility Visibility
        {
            get => visibility;
            set => visibility = value;
        }

        public IReadOnlyList<IObserverRule> ObserverRules
        {
            get => assignedRules ?? observerRules ?? Array.Empty<ObserverRule>();
            set
            {
                assignedRules = CopyRules(value);
                Server?.RebuildObservers(this);
            }
        }

        public bool LagCompensated
        {
            get => lagCompensated;
            set => lagCompensated = value;
        }

        public bool AllowPredictedSpawn
        {
            get => allowPredictedSpawn;
            set => allowPredictedSpawn = value;
        }

        public bool AllowTakeOwnership
        {
            get => allowTakeOwnership;
            set => allowTakeOwnership = value;
        }

        public bool Pooled => pooled;

        public int WarmupCount => warmupCount;

        public IReadOnlyList<NetworkBehaviour> Behaviours => behaviours;

        internal bool ExplicitPrefabId => explicitPrefabId;

        internal ServerManager Server => record?.Server?.Owner as ServerManager;

        public NetworkBody Body => new NetworkBody(PhysicsWorlds?.BodyOf(this) ?? default);

        public NetworkBody2D Body2D => new NetworkBody2D(PhysicsWorlds?.Body2DOf(this) ?? default);

        public IReadOnlyList<NetworkBody> Bodies => bodies.Over(PhysicsWorlds?.BodiesOf(this));

        public IReadOnlyList<NetworkBody2D> Bodies2D => bodies2D.Over(PhysicsWorlds?.Bodies2DOf(this));

        public PhysicsBody PhysicsBody => PhysicsWorlds?.BodyOf(this) ?? default;

        public PhysicsBody2D PhysicsBody2D => PhysicsWorlds?.Body2DOf(this) ?? default;

        public IReadOnlyList<PhysicsBody> PhysicsBodies => PhysicsWorlds?.BodiesOf(this) ?? Array.Empty<PhysicsBody>();

        public IReadOnlyList<PhysicsBody2D> PhysicsBodies2D => PhysicsWorlds?.Bodies2DOf(this) ?? Array.Empty<PhysicsBody2D>();

        public IPhysicsWorld PhysicsWorld => PhysicsWorlds?.WorldOf(gameObject.scene);

        public IPhysicsWorld2D PhysicsWorld2D => PhysicsWorlds?.WorldOf2D(gameObject.scene);

        public System.Numerics.Vector3 Position
        {
            get => transform.position.ToNumerics();
            set => transform.position = value.ToUnity();
        }

        public System.Numerics.Quaternion Rotation
        {
            get => transform.rotation.ToNumerics();
            set => transform.rotation = value.ToUnity();
        }

        public System.Numerics.Vector3 LocalPosition
        {
            get => transform.localPosition.ToNumerics();
            set => transform.localPosition = value.ToUnity();
        }

        public System.Numerics.Quaternion LocalRotation
        {
            get => transform.localRotation.ToNumerics();
            set => transform.localRotation = value.ToUnity();
        }

        public System.Numerics.Vector3 LocalScale
        {
            get => transform.localScale.ToNumerics();
            set => transform.localScale = value.ToUnity();
        }

        public NetworkObject Parent => ParentObjectOf(this);

        public bool Active
        {
            get => gameObject.activeSelf;
            set => gameObject.SetActive(value);
        }

        public bool ActiveInTree => gameObject.activeInHierarchy;

        public NetworkScene Scene
        {
            get
            {
                if (Server != null && Server.Objects.TryGet(ObjectId, out ObjectRow row))
                {
                    return row.Scene;
                }

                if (Client != null && Client.Objects.TryGet(ObjectId, out row))
                {
                    return row.Scene;
                }

                return TakenScene;
            }
        }

        internal ClientManager Client => record?.Client?.Owner as ClientManager;

        internal NetworkPhysics PhysicsWorlds => (Server?.EntityBackend as UnityServerEntityBackend)?.Physics ?? (Client?.PredictionBackend as UnityPredictionBackend)?.Physics;

        internal uint Fingerprint { get; set; }

        internal bool HiddenOnHost { get; private set; }

        internal ObserverRange Range { get; private set; }

        internal void SetPrefabId(uint value) => prefabId = value;

        internal void SetSceneObjectId(ulong value) => sceneObjectId = value;

        internal void CollectBehaviours()
        {
            NetworkBehaviour[] found = OwnComponents<NetworkBehaviour>().ToArray();
            if (found.Length > PrefabHash.MaxBehaviours)
            {
                throw new InvalidOperationException($"{name}: {found.Length} NetworkBehaviours exceed the limit of {PrefabHash.MaxBehaviours}");
            }

            var cores = new EntityBehaviour[found.Length];
            for (int index = 0; index < found.Length; index++)
            {
                found[index].Attach(this, (byte)index);
                cores[index] = found[index].Core;
            }

            behaviours = found;
            entityBehaviours = cores;
            Range = GetComponent<ObserverRange>();
        }

        internal bool IsPredicting
        {
            get
            {
                foreach (NetworkBehaviour behaviour in behaviours)
                {
                    if (behaviour.IsPredicting)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        internal void HideOnHost()
        {
            if (HiddenOnHost)
            {
                return;
            }

            HiddenOnHost = true;
            foreach (Renderer renderer in OwnComponents<Renderer>())
            {
                if (renderer.enabled)
                {
                    renderer.enabled = false;
                    hiddenRenderers.Add(renderer);
                }
            }

            NotifyHostVisibility(false);
        }

        internal void ShowOnHost()
        {
            if (!RestoreRenderers())
            {
                return;
            }

            NotifyHostVisibility(true);
        }

        internal bool RestoreRenderers()
        {
            if (!HiddenOnHost)
            {
                return false;
            }

            HiddenOnHost = false;
            foreach (Renderer renderer in hiddenRenderers)
            {
                if (renderer != null)
                {
                    renderer.enabled = true;
                }
            }

            hiddenRenderers.Clear();
            return true;
        }

        internal bool TakenFromPool { get; set; }

        internal NetworkScene TakenScene { get; set; }

        internal bool DespawnedAlone { get; set; }

        internal NetworkObject NestedParent
        {
            get
            {
                MarkNested();
                return nestedParent;
            }
        }

        internal ushort NestedIndex
        {
            get
            {
                MarkNested();
                return nestedIndex;
            }
        }

        internal IReadOnlyList<NetworkObject> NestedChildren
        {
            get
            {
                MarkNested();
                return nestedChildren;
            }
        }

        internal void MarkNested()
        {
            if (nestedMarked)
            {
                return;
            }

            NetworkObject top = this;
            for (NetworkObject above = ParentObjectOf(top); above != null && !above.nestedMarked; above = ParentObjectOf(top))
            {
                top = above;
            }

            top.nestedMarked = true;
            top.nestedParent = null;
            foreach (NetworkObject below in top.GetComponentsInChildren<NetworkObject>(true))
            {
                if (below.nestedMarked)
                {
                    continue;
                }

                NetworkObject parent = ParentObjectOf(below);
                if (parent.nestedChildren.Count > ushort.MaxValue)
                {
                    throw new InvalidOperationException($"{parent.name} has more than {ushort.MaxValue + 1} nested NetworkObjects");
                }

                below.nestedMarked = true;
                below.nestedParent = parent;
                below.nestedIndex = (ushort)parent.nestedChildren.Count;
                parent.nestedChildren.Add(below);
            }
        }

        internal bool LostNested()
        {
            foreach (NetworkObject child in NestedChildren)
            {
                if (child == null || child.LostNested())
                {
                    return true;
                }
            }

            return false;
        }

        internal void ShowNestedDespawnedAlone()
        {
            foreach (NetworkObject child in NestedChildren)
            {
                if (child == null)
                {
                    continue;
                }

                if (child.DespawnedAlone)
                {
                    child.DespawnedAlone = false;
                    child.gameObject.SetActive(true);
                }

                child.ShowNestedDespawnedAlone();
            }
        }

        internal void HideNested()
        {
            foreach (NetworkObject child in NestedChildren)
            {
                if (child != null)
                {
                    child.gameObject.SetActive(false);
                    child.HideNested();
                }
            }
        }

        internal void PlaceInHierarchy(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            Transform placed = transform;
            Transform parent = placed.parent;
            if (parent == null)
            {
                placed.SetPositionAndRotation(position, rotation);
                placed.localScale = scale;
                return;
            }

            int sibling = placed.GetSiblingIndex();
            placed.SetParent(null, false);
            placed.SetPositionAndRotation(position, rotation);
            placed.localScale = scale;
            placed.SetParent(parent, true);
            placed.SetSiblingIndex(sibling);
        }

        public void SetParent(NetworkObject parent, bool keepWorldPose = true)
        {
            ServerManager server = Server;
            if (server == null || !server.SetParent(this, parent, keepWorldPose))
            {
                throw new InvalidOperationException($"{name}: the NetworkObject is not spawned on this server; spawn it before SetParent");
            }
        }

        public void SetLocalPose(System.Numerics.Vector3 position, System.Numerics.Quaternion rotation) =>
            transform.SetLocalPositionAndRotation(position.ToUnity(), rotation.ToUnity());

        public T GetBehaviour<T>()
            where T : class
        {
            foreach (NetworkBehaviour behaviour in behaviours)
            {
                if (behaviour is T found)
                {
                    return found;
                }
            }

            return null;
        }

        public bool TryGetBehaviour<T>(out T behaviour)
            where T : class
        {
            behaviour = GetBehaviour<T>();
            return behaviour != null;
        }

        public void GetBehaviours<T>(List<T> into)
            where T : class
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            foreach (NetworkBehaviour behaviour in behaviours)
            {
                if (behaviour is T found)
                {
                    into.Add(found);
                }
            }
        }

        private static IObserverRule[] CopyRules(IReadOnlyList<IObserverRule> rules)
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

        private static NetworkObject ParentObjectOf(NetworkObject networkObject)
        {
            Transform parent = networkObject.transform.parent;
            return parent != null ? parent.GetComponentInParent<NetworkObject>(true) : null;
        }

        internal void PrepareReuse(Vector3 position, Quaternion rotation, Vector3 scale)
        {
            transform.SetPositionAndRotation(position, rotation);
            transform.localScale = scale;
            foreach (NetworkBehaviour behaviour in OwnComponents<NetworkBehaviour>())
            {
                behaviour.ResetForReuse();
            }
        }

        internal void SettleBodies()
        {
            foreach (Rigidbody body in OwnComponents<Rigidbody>())
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }

                body.position = body.transform.position;
                body.rotation = body.transform.rotation;
            }

            foreach (Rigidbody2D body in OwnComponents<Rigidbody2D>())
            {
                if (body.bodyType != RigidbodyType2D.Static)
                {
                    body.linearVelocity = Vector2.zero;
                    body.angularVelocity = 0f;
                }

                body.position = body.transform.position;
                body.rotation = body.transform.eulerAngles.z;
            }
        }

        internal List<T> OwnComponents<T>() where T : Component
        {
            var found = new List<T>();
            GetComponentsInChildren(true, found);
            found.RemoveAll(component => !Owns(component));
            return found;
        }

        internal bool Owns(Component component) => component.GetComponentInParent<NetworkObject>(true) == this;

        internal void DestroyGameObject()
        {
            if (Application.isPlaying)
            {
                Destroy(gameObject);
                return;
            }

            DestroyImmediate(gameObject);
        }

        internal void HandleDestroy()
        {
            if (Server != null)
            {
                Server.DespawnDestroyed(this);
                return;
            }

            ClientManager client = Client;
            if (client != null && client.ForgetDestroyed(this))
            {
                (client.EntityBackend as UnityClientEntityBackend)?.ForgetDestroyed(this);
            }
        }

        private void NotifyHostVisibility(bool visible)
        {
            foreach (NetworkBehaviour behaviour in behaviours)
            {
                try
                {
                    behaviour.HostVisibility(visible);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
        }

        private void OnDestroy()
        {
            HandleDestroy();
        }

        INetworkEntity IBehaviourLink.Entity => this;

        bool IBehaviourLink.SpawnedOnServer => Server != null;

        bool IBehaviourLink.SpawnedOnClient => Client != null;

        bool IBehaviourLink.IsReplaying => Client != null && Client.IsReplaying;

        RpcMessageIds IBehaviourLink.RpcIds(bool server) => server ? Server.RpcIds : Client.RpcIds;

        SendResult IBehaviourLink.SendToServer(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            Client.SendToObject(messageId, ObjectId, behaviourIndex, body);

        ulong IBehaviourLink.LocalClientPeerId => Client?.LocalPeerId ?? 0;

        int IBehaviourLink.SendToObservers(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options) =>
            Server.SendRpcToObservers(messageId, ObjectId, behaviourIndex, body, options, Client?.LocalPeerId ?? 0);

        SendResult IBehaviourLink.SendToObserver(ulong peerId, uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body) =>
            Server.SendToObserver(peerId, messageId, ObjectId, behaviourIndex, body);

        IReadOnlyList<EntityBehaviour> IEntityBehaviours.EntityBehaviours => entityBehaviours;

        EntityRecord INetworkEntity.Record => record;

        void IRewindTargets.CollectRewindTargets(List<IRewindTarget> targets)
        {
            if (TryGetComponent(out NetworkHitboxes hitboxes))
            {
                hitboxes.CollectTargets(targets);
                return;
            }

            NetworkPhysics physics = PhysicsWorlds;
            if (physics != null)
            {
                bodyTargets.CollectInto(targets, physics.BodiesOf(this), physics.Bodies2DOf(this));
            }
        }

        System.Numerics.Vector3 INetworkEntity.ReadWorldPosition() => transform.position.ToNumerics();

        void INetworkEntity.ReadRootPose(out System.Numerics.Vector3 worldPosition, out System.Numerics.Quaternion worldRotation, out System.Numerics.Vector3 localScale)
        {
            Transform root = transform;
            worldPosition = root.position.ToNumerics();
            worldRotation = root.rotation.ToNumerics();
            localScale = (root.parent == null ? root.localScale : root.lossyScale).ToNumerics();
        }

        void INetworkEntity.Bind(EntityRecord bound) => record = bound;

        void INetworkEntity.Unbind(EntityRecord bound)
        {
            if (record == bound)
            {
                record = null;
            }
        }
    }
}
