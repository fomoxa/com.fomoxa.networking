using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    public sealed class NetworkObject : INetworkEntity, IEntityBehaviours, IPoseSignals, IChildBodyPoses, IEntityPoseTarget, IRewindTargets, IStandaloneRepresentation, IObserverRadius, IEntityObserverRules, IEntityPrediction
    {
        private readonly StandaloneEntity entity;
        private readonly NetworkBehaviour[] behaviours;
        private readonly NetworkManager manager;

        internal NetworkObject(StandaloneEntity entity, NetworkBehaviour[] behaviours, NetworkManager manager)
        {
            this.entity = entity;
            this.behaviours = behaviours;
            this.manager = manager;
            entity.Representation = this;
            foreach (NetworkBehaviour behaviour in behaviours)
            {
                behaviour.Attach(this);
            }
        }

        public uint ObjectId => entity.Record != null ? entity.Record.ObjectId : 0;

        public uint PrefabId => entity.PrefabId;

        public ulong SceneObjectId => entity.SceneObjectId;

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

        public NetworkManager NetworkManager => IsSpawned ? manager : null;

        public bool DespawnWithOwner
        {
            get => entity.DespawnWithOwner;
            set => entity.DespawnWithOwner = value;
        }

        public NetworkVisibility Visibility
        {
            get => entity.Visibility;
            set => entity.Visibility = value;
        }

        public IReadOnlyList<IObserverRule> ObserverRules
        {
            get => entity.ObserverRules;
            set
            {
                entity.ObserverRules = PrefabRegistry.CopyRules(value);
                Server?.RebuildObservers(this);
            }
        }

        public bool LagCompensated
        {
            get => entity.LagCompensated;
            set => entity.LagCompensated = value;
        }

        public bool AllowPredictedSpawn
        {
            get => entity.AllowPredictedSpawn;
            set => entity.AllowPredictedSpawn = value;
        }

        public bool AllowTakeOwnership
        {
            get => entity.AllowTakeOwnership;
            set => entity.AllowTakeOwnership = value;
        }

        public IReadOnlyList<NetworkBehaviour> Behaviours => behaviours;

        public Vector3 Position
        {
            get => entity.Position;
            set => entity.Position = value;
        }

        public Quaternion Rotation
        {
            get => entity.Rotation;
            set => entity.Rotation = value;
        }

        public Vector3 LocalPosition
        {
            get => entity.LocalPosition;
            set => entity.LocalPosition = value;
        }

        public Quaternion LocalRotation
        {
            get => entity.LocalRotation;
            set => entity.LocalRotation = value;
        }

        public Vector3 LocalScale
        {
            get => entity.Scale;
            set => entity.Scale = value;
        }

        public NetworkObject Parent => entity.Parent?.Representation as NetworkObject;

        public bool Active
        {
            get => entity.Active;
            set => entity.Active = value;
        }

        public bool ActiveInTree
        {
            get
            {
                for (StandaloneEntity current = entity; current != null; current = current.Parent)
                {
                    if (!current.Active)
                    {
                        return false;
                    }
                }

                return true;
            }
        }

        public NetworkScene Scene => entity.Scene;

        public PhysicsBody PhysicsBody => entity.Body;

        public PhysicsBody2D PhysicsBody2D => entity.Body2D;

        public IReadOnlyList<PhysicsBody> PhysicsBodies => entity.Bodies;

        public IReadOnlyList<PhysicsBody2D> PhysicsBodies2D => entity.Bodies2D;

        public IPhysicsWorld PhysicsWorld => manager.Physics?.WorldOf(Scene);

        public IPhysicsWorld2D PhysicsWorld2D => manager.Physics?.WorldOf2D(Scene);

        StandaloneEntity IStandaloneRepresentation.Entity => entity;

        IReadOnlyList<EntityBehaviour> IEntityBehaviours.EntityBehaviours => entity.EntityBehaviours;

        EntityRecord INetworkEntity.Record => entity.Record;

        bool IPoseSignals.SignalsPose => ((IPoseSignals)entity).SignalsPose;

        bool IPoseSignals.HasBody => ((IPoseSignals)entity).HasBody;

        internal ServerManager Server => entity.Record?.Server?.Owner as ServerManager;

        internal ClientManager Client => entity.Record?.Client?.Owner as ClientManager;

        internal StandaloneEntity Entity => entity;

        internal NetworkManager Manager => manager;

        public void SetParent(NetworkObject parent, bool keepWorldPose = true)
        {
            if (!manager.ServerManager.SetParent(this, parent, keepWorldPose))
            {
                throw new InvalidOperationException($"the NetworkObject of prefab {PrefabId} is not spawned on this server; spawn it before SetParent");
            }
        }

        public void SetLocalPose(Vector3 position, Quaternion rotation)
        {
            entity.LocalPosition = position;
            entity.LocalRotation = rotation;
        }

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

        internal void PrepareTake(Vector3 position, Quaternion rotation, NetworkScene scene)
        {
            entity.Active = false;
            entity.ActivateOnSpawn = true;
            entity.Scene = scene;
            entity.Scale = Vector3.One;
            entity.Position = position;
            entity.Rotation = rotation;
            foreach (NetworkBehaviour behaviour in behaviours)
            {
                behaviour.ResetForReuse();
            }
        }

        bool IObserverRadius.TryGetObserverRadius(out float radius)
        {
            ObserverRange range = GetBehaviour<ObserverRange>();
            radius = range != null ? range.Radius : 0f;
            return range != null;
        }

        Vector3 INetworkEntity.ReadWorldPosition() => ((INetworkEntity)entity).ReadWorldPosition();

        void INetworkEntity.ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale) =>
            ((INetworkEntity)entity).ReadRootPose(out worldPosition, out worldRotation, out localScale);

        void INetworkEntity.Bind(EntityRecord record) => ((INetworkEntity)entity).Bind(record);

        void INetworkEntity.Unbind(EntityRecord record) => ((INetworkEntity)entity).Unbind(record);

        void IChildBodyPoses.ReadChildPose(ChildBody body, out Vector3 localPosition, out Quaternion localRotation) =>
            ((IChildBodyPoses)entity).ReadChildPose(body, out localPosition, out localRotation);

        void IEntityPoseTarget.ReadLocalPose(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale) =>
            ((IEntityPoseTarget)entity).ReadLocalPose(out localPosition, out localRotation, out localScale);

        void IEntityPoseTarget.WriteLocalPose(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale) =>
            ((IEntityPoseTarget)entity).WriteLocalPose(localPosition, localRotation, localScale);

        void IEntityPoseTarget.WriteChildPose(ChildBody body, in Vector3 localPosition, in Quaternion localRotation) =>
            ((IEntityPoseTarget)entity).WriteChildPose(body, localPosition, localRotation);

        void IEntityPoseTarget.CollectRootBodies(List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D) =>
            ((IEntityPoseTarget)entity).CollectRootBodies(bodies, bodies2D);

        void IEntityPoseTarget.CollectChildBody(ChildBody body, List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D) =>
            ((IEntityPoseTarget)entity).CollectChildBody(body, bodies, bodies2D);

        void IRewindTargets.CollectRewindTargets(List<IRewindTarget> targets) => ((IRewindTargets)entity).CollectRewindTargets(targets);
    }
}
