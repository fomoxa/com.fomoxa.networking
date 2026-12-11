using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using System.Reflection;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking.Standalone
{
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)]
    internal class StandaloneEntity : INetworkEntity, IEntityBehaviours, IPoseSignals, IChildBodyPoses, IEntityPoseTarget, IRewindTargets
    {
        private static readonly Dictionary<Type, bool> PoseOverrides = new Dictionary<Type, bool>();
        private readonly EntityBehaviour[] behaviours;
        private readonly List<ChildBodyDesc> childDescs = new List<ChildBodyDesc>();
        private readonly List<ChildBodyDesc2D> childDescs2D = new List<ChildBodyDesc2D>();
        private readonly List<ChildBodyDesc> fileChildren = new List<ChildBodyDesc>();
        private readonly List<ChildBodyDesc2D> fileChildren2D = new List<ChildBodyDesc2D>();
        private readonly List<PhysicsBody> childBodies = new List<PhysicsBody>();
        private readonly List<PhysicsBody2D> childBodies2D = new List<PhysicsBody2D>();
        private readonly List<PhysicsBody> bodies = new List<PhysicsBody>();
        private readonly List<PhysicsBody2D> bodies2D = new List<PhysicsBody2D>();
        private readonly BodyRewindTargets rewindTargets = new BodyRewindTargets();
        private readonly List<(BodyState State, BodyKind Kind, bool Enabled)> movedStates = new List<(BodyState State, BodyKind Kind, bool Enabled)>();
        private readonly List<(BodyState2D State, BodyKind Kind, bool Enabled)> movedStates2D = new List<(BodyState2D State, BodyKind Kind, bool Enabled)>();
        private bool childrenRead;
        private Vector3 position;
        private Quaternion rotation = Quaternion.Identity;
        private Vector3 scale = Vector3.One;
        private BodyDesc? fileBody;
        private BodyDesc2D? fileBody2D;
        private float? fileAngle;
        private bool attached;
        private readonly bool signalsPose;
        private StandaloneEntity parent;
        private readonly List<StandaloneEntity> nested = new List<StandaloneEntity>();
        private Vector3 placedPosition;
        private Quaternion placedRotation = Quaternion.Identity;

        public StandaloneEntity(uint prefabId, IReadOnlyList<EntityBehaviour> behaviours)
            : this(prefabId, 0, 0, behaviours)
        {
        }

        internal StandaloneEntity(uint prefabId, ulong sceneObjectId, uint sceneFingerprint, IReadOnlyList<EntityBehaviour> behaviours)
        {
            if (behaviours == null)
            {
                throw new ArgumentNullException(nameof(behaviours));
            }

            PrefabId = prefabId;
            SceneObjectId = sceneObjectId;
            SceneFingerprint = sceneFingerprint;
            this.behaviours = new EntityBehaviour[behaviours.Count];
            for (int index = 0; index < behaviours.Count; index++)
            {
                this.behaviours[index] = behaviours[index];
            }

            signalsPose = !OverridesPose(GetType());
            Representation = this;
            EntityBehaviour.Attach(this);
        }

        internal INetworkEntity Representation { get; set; }

        internal bool ActivateOnSpawn { get; set; }

        internal static StandaloneEntity Of(INetworkEntity entity) => entity as StandaloneEntity ?? (entity as IStandaloneRepresentation)?.Entity;

        public uint PrefabId { get; }

        public ulong SceneObjectId { get; }

        public NetworkScene Scene { get; set; }

        public bool DespawnWithOwner { get; set; } = true;

        public bool LagCompensated { get; set; }

        public NetworkVisibility Visibility { get; set; } = NetworkVisibility.Rule;

        public IReadOnlyList<EntityBehaviour> EntityBehaviours => behaviours;

        public EntityRecord Record { get; private set; }

        public PhysicsBody Body { get; private set; }

        public PhysicsBody2D Body2D { get; private set; }

        public IReadOnlyList<PhysicsBody> Bodies => bodies;

        public IReadOnlyList<PhysicsBody2D> Bodies2D => bodies2D;

        void IRewindTargets.CollectRewindTargets(List<IRewindTarget> targets) => rewindTargets.CollectInto(targets, bodies, bodies2D);

        public StandaloneEntity Parent => parent;

        public IReadOnlyList<StandaloneEntity> Nested => nested;

        public bool Active { get; set; } = true;

        internal StandaloneEntity NestedParent { get; private set; }

        internal ushort NestedIndex { get; private set; }

        public Vector3 LocalPosition
        {
            get => parent == null ? Position : position;
            set
            {
                if (parent == null)
                {
                    Position = value;
                    return;
                }

                position = value;
                FollowParent();
                SignalPose();
            }
        }

        public Quaternion LocalRotation
        {
            get => parent == null ? Rotation : rotation;
            set
            {
                if (parent == null)
                {
                    Rotation = value;
                    return;
                }

                rotation = value;
                fileAngle = null;
                FollowParent();
                SignalPose();
            }
        }

        public virtual Vector3 Position
        {
            get
            {
                if (parent != null)
                {
                    ComposeWorld(out Vector3 worldPosition, out _);
                    return worldPosition;
                }

                if (Body.IsValid)
                {
                    return Body.Position;
                }

                if (Body2D.IsValid)
                {
                    Vector2 planar = Body2D.Position;
                    return new Vector3(planar.X, planar.Y, position.Z);
                }

                return position;
            }

            set
            {
                if (parent != null)
                {
                    position = Vector3.Transform(value - parent.Position, Quaternion.Inverse(parent.Rotation)) / parent.LossyScale;
                    FollowParent();
                    SignalPose();
                    return;
                }

                position = value;
                if (Body.IsValid)
                {
                    PhysicsBody body = Body;
                    body.Position = value;
                }
                else if (Body2D.IsValid)
                {
                    PhysicsBody2D body = Body2D;
                    body.Position = new Vector2(value.X, value.Y);
                }

                SignalPose();
            }
        }

        public virtual Quaternion Rotation
        {
            get
            {
                if (parent != null)
                {
                    ComposeWorld(out _, out Quaternion worldRotation);
                    return worldRotation;
                }

                if (Body.IsValid)
                {
                    return Body.Rotation;
                }

                if (Body2D.IsValid)
                {
                    return Quaternion.CreateFromAxisAngle(Vector3.UnitZ, Body2D.Rotation);
                }

                return rotation;
            }

            set
            {
                fileAngle = null;
                if (parent != null)
                {
                    rotation = Quaternion.Normalize(Quaternion.Inverse(parent.Rotation) * value);
                    FollowParent();
                    SignalPose();
                    return;
                }

                rotation = value;
                if (Body.IsValid)
                {
                    PhysicsBody body = Body;
                    body.Rotation = value;
                }
                else if (Body2D.IsValid)
                {
                    PhysicsBody2D body = Body2D;
                    body.Rotation = AngleOf(value);
                }

                SignalPose();
            }
        }

        public virtual Vector3 Scale
        {
            get => scale;
            set
            {
                scale = value;
                SignalPose();
            }
        }

        internal uint SceneFingerprint { get; }

        private Vector3 LossyScale => parent == null ? Scale : parent.LossyScale * Scale;

        public void AddNested(StandaloneEntity child) => AddNested(child, false);

        internal void AddNested(StandaloneEntity child, bool worldPositionStays)
        {
            if (child == null)
            {
                throw new ArgumentNullException(nameof(child));
            }

            if (Record != null || child.Record != null)
            {
                throw new InvalidOperationException("nested entities are added while the factory builds the entity, before it is spawned");
            }

            if (child.NestedParent != null || child.parent != null)
            {
                throw new ArgumentException($"{child.GetType().FullName} already has a parent", nameof(child));
            }

            if (nested.Count > ushort.MaxValue)
            {
                throw new InvalidOperationException($"an entity has at most {ushort.MaxValue + 1} nested entities");
            }

            child.SetParent(this, worldPositionStays);
            child.NestedParent = this;
            child.NestedIndex = (ushort)nested.Count;
            nested.Add(child);
        }

        public void SetParent(StandaloneEntity newParent, bool worldPositionStays = true)
        {
            for (StandaloneEntity ancestor = newParent; ancestor != null; ancestor = ancestor.parent)
            {
                if (ancestor == this)
                {
                    throw new ArgumentException($"{GetType().FullName} cannot be a parent of itself or of its own parent", nameof(newParent));
                }
            }

            if (newParent == parent)
            {
                return;
            }

            Vector3 worldPosition = Position;
            Quaternion worldRotation = Rotation;
            Vector3 worldScale = LossyScale;
            Vector3 localPosition = LocalPosition;
            Quaternion localRotation = LocalRotation;
            placedPosition = worldPosition;
            placedRotation = worldRotation;
            parent = newParent;
            if (worldPositionStays)
            {
                if (parent == null)
                {
                    position = worldPosition;
                    rotation = worldRotation;
                    scale = worldScale;
                }
                else
                {
                    Quaternion inverse = Quaternion.Inverse(parent.Rotation);
                    Vector3 parentScale = parent.LossyScale;
                    position = Vector3.Transform(worldPosition - parent.Position, inverse) / parentScale;
                    rotation = Quaternion.Normalize(inverse * worldRotation);
                    scale = worldScale / parentScale;
                }
            }
            else
            {
                position = localPosition;
                rotation = localRotation;
            }

            if (parent == null)
            {
                if (!worldPositionStays)
                {
                    MoveBodiesTo(localPosition, localRotation);
                }
            }
            else
            {
                FollowParent();
            }

            SignalPose();
        }

        internal void FollowParent()
        {
            if (parent == null || !attached)
            {
                return;
            }

            ComposeWorld(out Vector3 worldPosition, out Quaternion worldRotation);
            MoveBodiesTo(worldPosition, worldRotation);
        }

        internal bool HasDynamicBody()
        {
            foreach (PhysicsBody body in bodies)
            {
                if (body.IsValid && body.Kind == BodyKind.Dynamic)
                {
                    return true;
                }
            }

            foreach (PhysicsBody2D body in bodies2D)
            {
                if (body.IsValid && body.Kind == BodyKind.Dynamic)
                {
                    return true;
                }
            }

            return false;
        }

        private void ComposeWorld(out Vector3 worldPosition, out Quaternion worldRotation)
        {
            Quaternion parentRotation = parent.Rotation;
            worldPosition = parent.Position + Vector3.Transform(position * parent.LossyScale, parentRotation);
            worldRotation = Quaternion.Normalize(parentRotation * rotation);
        }

        private void MoveBodiesTo(Vector3 worldPosition, Quaternion worldRotation)
        {
            if (!attached)
            {
                return;
            }

            Quaternion turn = Quaternion.Normalize(worldRotation * Quaternion.Inverse(placedRotation));
            float turnAngle = AngleOf(turn);
            foreach (PhysicsBody child in childBodies)
            {
                if (child.IsValid)
                {
                    PhysicsBody moved = child;
                    moved.Position = worldPosition + Vector3.Transform(child.Position - placedPosition, turn);
                    moved.Rotation = Quaternion.Normalize(turn * child.Rotation);
                }
            }

            foreach (PhysicsBody2D child in childBodies2D)
            {
                if (child.IsValid)
                {
                    PhysicsBody2D moved = child;
                    Vector2 offset = child.Position - new Vector2(placedPosition.X, placedPosition.Y);
                    moved.Position = new Vector2(worldPosition.X, worldPosition.Y) + Rotate(offset, turnAngle);
                    moved.Rotation = child.Rotation + turnAngle;
                }
            }

            if (Body.IsValid)
            {
                PhysicsBody body = Body;
                body.Position = worldPosition;
                body.Rotation = worldRotation;
            }

            if (Body2D.IsValid)
            {
                PhysicsBody2D body = Body2D;
                body.Position = new Vector2(worldPosition.X, worldPosition.Y);
                body.Rotation = AngleOf(worldRotation);
            }

            placedPosition = worldPosition;
            placedRotation = worldRotation;
        }

        bool IPoseSignals.SignalsPose => signalsPose;

        bool IPoseSignals.HasBody => Body.IsValid || Body2D.IsValid;

        public virtual bool TryGetBody(out BodyDesc body)
        {
            body = fileBody.GetValueOrDefault();
            return fileBody.HasValue;
        }

        public virtual bool TryGetBody2D(out BodyDesc2D body)
        {
            body = fileBody2D.GetValueOrDefault();
            return fileBody2D.HasValue;
        }

        public virtual void GetChildBodies(List<ChildBodyDesc> into)
        {
            into.AddRange(fileChildren);
        }

        public virtual void GetChildBodies2D(List<ChildBodyDesc2D> into)
        {
            into.AddRange(fileChildren2D);
        }

        internal void SetFileBodies(BodyDesc? body, BodyDesc2D? body2D, List<ChildBodyDesc> children, List<ChildBodyDesc2D> children2D)
        {
            fileBody = body;
            fileBody2D = body2D;
            fileAngle = body2D?.Rotation;
            fileChildren.Clear();
            fileChildren.AddRange(children);
            fileChildren2D.Clear();
            fileChildren2D.AddRange(children2D);
        }

        internal void AttachBodies(IPhysicsScenes physics)
        {
            Vector3 at = Position;
            Quaternion facing = Rotation;
            float angle = fileAngle ?? AngleOf(facing);
            ReadChildren();
            if (TryGetBody(out BodyDesc body))
            {
                Body = physics.AddBody(Representation, Scene, new BodyDesc(body.Kind, body.Colliders, at, facing, body.Mass, body.Motion));
                bodies.Add(Body);
            }

            if (TryGetBody2D(out BodyDesc2D body2D))
            {
                Body2D = physics.AddBody2D(Representation, Scene, new BodyDesc2D(body2D.Kind, body2D.Colliders, new Vector2(at.X, at.Y), angle, body2D.Mass, body2D.Motion));
                bodies2D.Add(Body2D);
            }

            foreach (ChildBodyDesc child in childDescs)
            {
                BodyDesc described = child.Body;
                Vector3 childPosition = at + Vector3.Transform(child.LocalPosition, facing);
                Quaternion childRotation = Quaternion.Normalize(facing * child.LocalRotation);
                PhysicsBody created = physics.AddBody(Representation, Scene, new BodyDesc(described.Kind, described.Colliders, childPosition, childRotation, described.Mass, described.Motion));
                childBodies.Add(created);
                bodies.Add(created);
            }

            foreach (ChildBodyDesc2D child in childDescs2D)
            {
                BodyDesc2D described = child.Body;
                Vector2 childPosition = new Vector2(at.X, at.Y) + Rotate(child.LocalPosition, angle);
                PhysicsBody2D created = physics.AddBody2D(Representation, Scene, new BodyDesc2D(described.Kind, described.Colliders, childPosition, angle + child.LocalRotation, described.Mass, described.Motion));
                childBodies2D.Add(created);
                bodies2D.Add(created);
            }

            placedPosition = at;
            placedRotation = facing;
            attached = true;
        }

        internal void DetachBodies(IPhysicsScenes physics)
        {
            if (!attached)
            {
                return;
            }

            if (parent == null)
            {
                position = Position;
                rotation = Rotation;
            }

            physics.RemoveBodies(Representation);
            Body = default;
            Body2D = default;
            childBodies.Clear();
            childBodies2D.Clear();
            bodies.Clear();
            bodies2D.Clear();
            attached = false;
        }

        internal void MoveTo(NetworkScene scene, IPhysicsScenes physics)
        {
            if (physics == null || !attached)
            {
                Scene = scene;
                return;
            }

            movedStates.Clear();
            movedStates2D.Clear();
            foreach (PhysicsBody body in bodies)
            {
                movedStates.Add((body.State, body.Kind, body.Enabled));
            }

            foreach (PhysicsBody2D body in bodies2D)
            {
                movedStates2D.Add((body.State, body.Kind, body.Enabled));
            }

            DetachBodies(physics);
            Scene = scene;
            AttachBodies(physics);
            for (int index = 0; index < bodies.Count && index < movedStates.Count; index++)
            {
                PhysicsBody body = bodies[index];
                if (body.Kind != movedStates[index].Kind)
                {
                    body.Kind = movedStates[index].Kind;
                }

                body.State = movedStates[index].State;
                body.Enabled = movedStates[index].Enabled;
            }

            for (int index = 0; index < bodies2D.Count && index < movedStates2D.Count; index++)
            {
                PhysicsBody2D body = bodies2D[index];
                if (body.Kind != movedStates2D[index].Kind)
                {
                    body.Kind = movedStates2D[index].Kind;
                }

                body.State = movedStates2D[index].State;
                body.Enabled = movedStates2D[index].Enabled;
            }

            movedStates.Clear();
            movedStates2D.Clear();
        }

        internal void PlaceProxies(IPhysicsScenes physics)
        {
            if (Body.IsValid)
            {
                physics.PlaceProxy(Representation, Body);
            }

            if (Body2D.IsValid)
            {
                physics.PlaceProxy(Representation, Body2D);
            }

            for (int index = 0; index < childBodies.Count; index++)
            {
                if (Synchronizes(ChildBody.Of(index)))
                {
                    physics.PlaceProxy(Representation, childBodies[index]);
                }
            }

            for (int index = 0; index < childBodies2D.Count; index++)
            {
                if (Synchronizes(ChildBody.Of2D(index)))
                {
                    physics.PlaceProxy(Representation, childBodies2D[index]);
                }
            }
        }

        void IChildBodyPoses.ReadChildPose(ChildBody body, out Vector3 localPosition, out Quaternion localRotation)
        {
            if (!childrenRead)
            {
                ReadChildren();
            }

            if (body.Is2D)
            {
                if (body.Index >= childDescs2D.Count)
                {
                    throw new InvalidOperationException($"{body} is not among the {childDescs2D.Count} 2D child bodies of {GetType().FullName}");
                }

                if (body.Index < childBodies2D.Count && childBodies2D[body.Index].IsValid)
                {
                    PhysicsBody2D child = childBodies2D[body.Index];
                    Vector2 planar = child.Position;
                    ToLocal(new Vector3(planar.X, planar.Y, Position.Z), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, child.Rotation), out localPosition, out localRotation);
                    return;
                }

                ChildBodyDesc2D declared = childDescs2D[body.Index];
                localPosition = new Vector3(declared.LocalPosition.X, declared.LocalPosition.Y, 0f);
                localRotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, declared.LocalRotation);
                return;
            }

            if (body.Index >= childDescs.Count)
            {
                throw new InvalidOperationException($"{body} is not among the {childDescs.Count} child bodies of {GetType().FullName}");
            }

            if (body.Index < childBodies.Count && childBodies[body.Index].IsValid)
            {
                PhysicsBody child = childBodies[body.Index];
                ToLocal(child.Position, child.Rotation, out localPosition, out localRotation);
                return;
            }

            localPosition = childDescs[body.Index].LocalPosition;
            localRotation = childDescs[body.Index].LocalRotation;
        }

        void IEntityPoseTarget.ReadLocalPose(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
        {
            localPosition = LocalPosition;
            localRotation = LocalRotation;
            localScale = Scale;
        }

        void IEntityPoseTarget.WriteLocalPose(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale)
        {
            LocalPosition = localPosition;
            LocalRotation = localRotation;
            Scale = localScale;
        }

        void IEntityPoseTarget.WriteChildPose(ChildBody body, in Vector3 localPosition, in Quaternion localRotation)
        {
            Quaternion entityRotation = Rotation;
            Vector3 worldPosition = Position + Vector3.Transform(localPosition, entityRotation);
            Quaternion worldRotation = Quaternion.Normalize(entityRotation * localRotation);
            if (body.Is2D)
            {
                PhysicsBody2D child = ChildBody2DAt(body);
                if (child.IsValid)
                {
                    child.Position = new Vector2(worldPosition.X, worldPosition.Y);
                    child.Rotation = AngleOf(worldRotation);
                }
            }
            else
            {
                PhysicsBody child = ChildBodyAt(body);
                if (child.IsValid)
                {
                    child.Position = worldPosition;
                    child.Rotation = worldRotation;
                }
            }

            SignalPose();
        }

        void IEntityPoseTarget.CollectRootBodies(List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D)
        {
            if (Body.IsValid)
            {
                bodies.Add(Body);
            }

            if (Body2D.IsValid)
            {
                bodies2D.Add(Body2D);
            }
        }

        void IEntityPoseTarget.CollectChildBody(ChildBody body, List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D)
        {
            if (body.Is2D)
            {
                PhysicsBody2D child = ChildBody2DAt(body);
                if (child.IsValid)
                {
                    bodies2D.Add(child);
                }
            }
            else
            {
                PhysicsBody child = ChildBodyAt(body);
                if (child.IsValid)
                {
                    bodies.Add(child);
                }
            }
        }

        internal PhysicsBody SiteBody(BehaviourSite site) =>
            !site.TryGetBody(out ChildBody child) ? Body : child.Is2D ? default : ChildBodyAt(child);

        internal PhysicsBody2D SiteBody2D(BehaviourSite site) =>
            !site.TryGetBody(out ChildBody child) ? Body2D : child.Is2D ? ChildBody2DAt(child) : default;

        internal IReadOnlyList<ColliderDesc> SiteColliders(BehaviourSite site)
        {
            if (!site.TryGetBody(out ChildBody child))
            {
                return TryGetBody(out BodyDesc body) ? body.Colliders : Array.Empty<ColliderDesc>();
            }

            return !child.Is2D && child.Index < childDescs.Count ? childDescs[child.Index].Body.Colliders : Array.Empty<ColliderDesc>();
        }

        internal IReadOnlyList<ColliderDesc2D> SiteColliders2D(BehaviourSite site)
        {
            if (!site.TryGetBody(out ChildBody child))
            {
                return TryGetBody2D(out BodyDesc2D body) ? body.Colliders : Array.Empty<ColliderDesc2D>();
            }

            return child.Is2D && child.Index < childDescs2D.Count ? childDescs2D[child.Index].Body.Colliders : Array.Empty<ColliderDesc2D>();
        }

        private PhysicsBody ChildBodyAt(ChildBody body) =>
            body.Index < childBodies.Count ? childBodies[body.Index] : default;

        private PhysicsBody2D ChildBody2DAt(ChildBody body) =>
            body.Index < childBodies2D.Count ? childBodies2D[body.Index] : default;

        private void ReadChildren()
        {
            childDescs.Clear();
            childDescs2D.Clear();
            GetChildBodies(childDescs);
            GetChildBodies2D(childDescs2D);
            childrenRead = true;
        }

        private bool Synchronizes(ChildBody body)
        {
            foreach (EntityBehaviour behaviour in behaviours)
            {
                if (behaviour.TransformSlot?.Source is ChildBodySource source && source.Body.Equals(body))
                {
                    return true;
                }
            }

            return false;
        }

        private void ToLocal(Vector3 worldPosition, Quaternion worldRotation, out Vector3 localPosition, out Quaternion localRotation)
        {
            Quaternion inverse = Quaternion.Inverse(Rotation);
            localPosition = Vector3.Transform(worldPosition - Position, inverse);
            localRotation = Quaternion.Normalize(inverse * worldRotation);
        }

        private static Vector2 Rotate(Vector2 value, float angle)
        {
            float cos = MathF.Cos(angle);
            float sin = MathF.Sin(angle);
            return new Vector2((value.X * cos) - (value.Y * sin), (value.X * sin) + (value.Y * cos));
        }

        private void SignalPose()
        {
            EntityRecord record = Record;
            record?.Server?.SignalTransform(record);
        }

        private static bool OverridesPose([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type)
        {
            lock (PoseOverrides)
            {
                if (!PoseOverrides.TryGetValue(type, out bool overrides))
                {
                    overrides = OverridesGetter(type, nameof(Position)) || OverridesGetter(type, nameof(Rotation)) || OverridesGetter(type, nameof(Scale));
                    PoseOverrides.Add(type, overrides);
                }

                return overrides;
            }
        }

        private static bool OverridesGetter([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] Type type, string property)
        {
            for (Type current = type; current != typeof(StandaloneEntity); current = current.BaseType)
            {
                MethodInfo getter = current.GetProperty(property, BindingFlags.DeclaredOnly | BindingFlags.Public | BindingFlags.Instance)?.GetMethod;
                if (getter != null && getter.GetBaseDefinition().DeclaringType == typeof(StandaloneEntity))
                {
                    return true;
                }
            }

            return false;
        }

        private static float AngleOf(Quaternion rotation) => 2f * MathF.Atan2(rotation.Z, rotation.W);

        Vector3 INetworkEntity.ReadWorldPosition() => Position;

        void INetworkEntity.ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale)
        {
            worldPosition = Position;
            worldRotation = Rotation;
            localScale = LossyScale;
        }

        void INetworkEntity.Bind(EntityRecord record) => Record = record;

        void INetworkEntity.Unbind(EntityRecord record)
        {
            if (Record == record)
            {
                Record = null;
            }
        }
    }
}
