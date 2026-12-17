using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    public sealed class UnityPhysicsWorld : IPhysicsWorld
    {
        private readonly PhysicsScene physicsScene;
        private readonly List<Scene> scenes = new List<Scene>();
        private readonly Dictionary<int, Rigidbody> bodies = new Dictionary<int, Rigidbody>();
        private readonly Dictionary<Rigidbody, QueryPose> queryPoses = new Dictionary<Rigidbody, QueryPose>();
        private readonly Dictionary<Rigidbody, int> handles = new Dictionary<Rigidbody, int>();
        private readonly Dictionary<Rigidbody, List<Collider>> colliderSources = new Dictionary<Rigidbody, List<Collider>>();
        private readonly HashSet<int> created = new HashSet<int>();
        private readonly Dictionary<int, List<Mesh>> meshes = new Dictionary<int, List<Mesh>>();
        private readonly HashSet<Rigidbody> pinned = new HashSet<Rigidbody>();
        private readonly Dictionary<Rigidbody, DisabledBody> disabled = new Dictionary<Rigidbody, DisabledBody>();
        private readonly Dictionary<int, HashSet<int>> ignoredPairs = new Dictionary<int, HashSet<int>>();
        private readonly List<Collider> ownColliders = new List<Collider>();
        private readonly List<Collider> otherColliders = new List<Collider>();
        private readonly List<GameObject> roots = new List<GameObject>();
        private readonly List<Rigidbody> found = new List<Rigidbody>();
        private readonly HashSet<int> overlapped = new HashSet<int>();
        private Collider[] overlapBuffer = new Collider[64];
        private RaycastHit[] castBuffer = new RaycastHit[64];
        private int nextHandle = 1;

        public UnityPhysicsWorld(Scene scene)
        {
            if (!scene.IsValid())
            {
                throw new ArgumentException("the scene is not valid", nameof(scene));
            }

            physicsScene = scene.GetPhysicsScene();
            scenes.Add(scene);
        }

        public PhysicsScene PhysicsScene => physicsScene;

        public IReadOnlyList<Scene> Scenes => scenes;

        public PhysicsBackend Backend => PhysicsBackend.Rigidbody;

        public BodyHandle Register(Rigidbody rigidbody)
        {
            if (rigidbody == null)
            {
                throw new ArgumentNullException(nameof(rigidbody));
            }

            if (handles.TryGetValue(rigidbody, out int existing))
            {
                return new BodyHandle(existing);
            }

            int handle = nextHandle++;
            bodies.Add(handle, rigidbody);
            handles.Add(rigidbody, handle);
            return new BodyHandle(handle);
        }

        public BodyHandle CreateBody(in BodyDesc desc)
        {
            foreach (ColliderDesc collider in desc.Colliders)
            {
                ColliderMaterials.Check(collider.Material);
            }

            var body = new GameObject("FomoxaBody");
            SceneManager.MoveGameObjectToScene(body, FirstLoadedScene());
            body.transform.SetPositionAndRotation(desc.Position.ToUnity(), desc.Rotation.ToUnity());
            var owned = new List<Mesh>();
            foreach (ColliderDesc collider in desc.Colliders)
            {
                AddCollider(body.transform, collider, owned);
            }

            var rigidbody = body.AddComponent<Rigidbody>();
            rigidbody.mass = desc.Mass > 0f ? desc.Mass : 1f;
            rigidbody.isKinematic = desc.Kind != BodyKind.Dynamic;
            BodyMotion motion = desc.Motion;
            rigidbody.useGravity = desc.Kind == BodyKind.Dynamic && motion.UseGravity;
            rigidbody.constraints = ConstraintsOf(motion.Locks);
            rigidbody.linearDamping = motion.LinearDamping;
            rigidbody.angularDamping = motion.AngularDamping;
            rigidbody.collisionDetectionMode = !motion.ContinuousCollision
                ? CollisionDetectionMode.Discrete
                : rigidbody.isKinematic ? CollisionDetectionMode.ContinuousSpeculative : CollisionDetectionMode.ContinuousDynamic;
            BodyHandle handle = Register(rigidbody);
            created.Add(handle.Value);
            if (owned.Count > 0)
            {
                meshes.Add(handle.Value, owned);
            }

            return handle;
        }

        internal GameObject CreateStatic(Scene scene, IReadOnlyList<ColliderDesc> colliders, List<Mesh> owned)
        {
            foreach (ColliderDesc collider in colliders)
            {
                ColliderMaterials.Check(collider.Material);
            }

            var group = new GameObject("FomoxaStatic") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor };
            SceneManager.MoveGameObjectToScene(group, scene);
            foreach (ColliderDesc collider in colliders)
            {
                AddCollider(group.transform, collider, owned);
            }

            return group;
        }

        internal GameObject ObjectOf(BodyHandle body) => Require(body).gameObject;

        internal void Release(Rigidbody rigidbody)
        {
            if (rigidbody != null && handles.ContainsKey(rigidbody))
            {
                Enable(rigidbody);
                Forget(rigidbody);
            }
        }

        internal void Forget(Rigidbody rigidbody)
        {
            if (rigidbody != null && handles.TryGetValue(rigidbody, out int handle))
            {
                RemoveBody(new BodyHandle(handle));
            }
        }

        public bool RemoveBody(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody rigidbody))
            {
                return false;
            }

            ForgetIgnoredPairs(body.Value, rigidbody);
            bodies.Remove(body.Value);
            if (rigidbody != null)
            {
                handles.Remove(rigidbody);
                colliderSources.Remove(rigidbody);
                pinned.Remove(rigidbody);
                disabled.Remove(rigidbody);
                if (created.Remove(body.Value))
                {
                    UnityEngine.Object.DestroyImmediate(rigidbody.gameObject);
                }
            }

            if (meshes.Remove(body.Value, out List<Mesh> owned))
            {
                foreach (Mesh mesh in owned)
                {
                    UnityEngine.Object.DestroyImmediate(mesh);
                }
            }

            return true;
        }

        public bool Contains(BodyHandle body) => bodies.TryGetValue(body.Value, out Rigidbody rigidbody) && rigidbody != null;

        public BodyState GetBody(BodyHandle body)
        {
            Rigidbody rigidbody = Require(body);
            bool isDisabled = disabled.TryGetValue(rigidbody, out DisabledBody held);
            return new BodyState
            {
                Position = rigidbody.position.ToNumerics(),
                Rotation = rigidbody.rotation.ToNumerics(),
                Velocity = (isDisabled ? held.Velocity : rigidbody.linearVelocity).ToNumerics(),
                AngularVelocity = (isDisabled ? held.AngularVelocity : rigidbody.angularVelocity).ToNumerics(),
            };
        }

        public BodyKind GetKind(BodyHandle body) => IsKinematic(Require(body)) ? BodyKind.Kinematic : BodyKind.Dynamic;

        public void SetKind(BodyHandle body, BodyKind kind)
        {
            Rigidbody rigidbody = Require(body);
            if (kind == BodyKind.Static)
            {
                throw new ArgumentException("a Rigidbody cannot be static", nameof(kind));
            }

            if (disabled.TryGetValue(rigidbody, out DisabledBody held))
            {
                disabled[rigidbody] = new DisabledBody(kind == BodyKind.Kinematic, held.Velocity, held.AngularVelocity);
                return;
            }

            rigidbody.isKinematic = kind == BodyKind.Kinematic;
        }

        public float GetMass(BodyHandle body) => Require(body).mass;

        public void SetBody(BodyHandle body, in BodyState state)
        {
            Rigidbody rigidbody = Require(body);
            Place(rigidbody, state.Position.ToUnity(), state.Rotation.ToUnity());
            if (disabled.TryGetValue(rigidbody, out DisabledBody held))
            {
                if (!held.Kinematic)
                {
                    disabled[rigidbody] = new DisabledBody(false, state.Velocity.ToUnity(), state.AngularVelocity.ToUnity());
                }

                return;
            }

            if (!rigidbody.isKinematic)
            {
                rigidbody.linearVelocity = state.Velocity.ToUnity();
                rigidbody.angularVelocity = state.AngularVelocity.ToUnity();
            }

            rigidbody.WakeUp();
        }

        public void SetQueryPose(BodyHandle body, System.Numerics.Vector3 position, System.Numerics.Quaternion rotation)
        {
            Rigidbody rigidbody = Require(body);
            if (!queryPoses.ContainsKey(rigidbody))
            {
                queryPoses.Add(rigidbody, new QueryPose(rigidbody.position, rigidbody.rotation, rigidbody.IsSleeping()));
            }

            rigidbody.position = position.ToUnity();
            rigidbody.rotation = rotation.ToUnity();
        }

        public void ClearQueryPose(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody rigidbody) || rigidbody == null || !queryPoses.TryGetValue(rigidbody, out QueryPose saved))
            {
                return;
            }

            queryPoses.Remove(rigidbody);
            rigidbody.position = saved.Position;
            rigidbody.rotation = saved.Rotation;
            if (saved.Sleeping)
            {
                rigidbody.Sleep();
            }
        }

        public void SetRewindable(BodyHandle body, bool rewindable)
        {
            Rigidbody rigidbody = Require(body);
            if (rewindable)
            {
                pinned.Remove(rigidbody);
            }
            else
            {
                pinned.Add(rigidbody);
            }
        }

        public void SetEnabled(BodyHandle body, bool enabled)
        {
            Rigidbody rigidbody = Require(body);
            if (enabled)
            {
                Enable(rigidbody);
            }
            else
            {
                Disable(rigidbody);
            }
        }

        public bool IsEnabled(BodyHandle body) => !disabled.ContainsKey(Require(body));

        public void SetCollisionIgnored(BodyHandle a, BodyHandle b, bool ignored)
        {
            Rigidbody first = Require(a);
            Rigidbody second = Require(b);
            if (a.Value == b.Value)
            {
                throw new ArgumentException("a body cannot ignore collisions with itself", nameof(b));
            }

            if (ignored)
            {
                PairsOf(a.Value).Add(b.Value);
                PairsOf(b.Value).Add(a.Value);
            }
            else
            {
                PairsOf(a.Value).Remove(b.Value);
                PairsOf(b.Value).Remove(a.Value);
            }

            IgnoreColliders(first, second, ignored);
        }

        public BoundingBox GetBounds(BodyHandle body)
        {
            Rigidbody rigidbody = Require(body);
            bool posed = queryPoses.TryGetValue(rigidbody, out QueryPose saved);
            if (disabled.ContainsKey(rigidbody))
            {
                System.Numerics.Vector3 position = (posed ? saved.Position : rigidbody.position).ToNumerics();
                return new BoundingBox(position, position);
            }

            if (!posed)
            {
                return BoundsAtCurrentPose(rigidbody);
            }

            Vector3 queryPosition = rigidbody.position;
            Quaternion queryRotation = rigidbody.rotation;
            rigidbody.position = saved.Position;
            rigidbody.rotation = saved.Rotation;
            BoundingBox bounds = BoundsAtCurrentPose(rigidbody);
            rigidbody.position = queryPosition;
            rigidbody.rotation = queryRotation;
            return bounds;
        }

        public void AddForce(BodyHandle body, System.Numerics.Vector3 force)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddForce(force.ToUnity(), ForceMode.Force);
            rigidbody.WakeUp();
        }

        public void AddImpulse(BodyHandle body, System.Numerics.Vector3 impulse)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (!rigidbody.isKinematic)
            {
                rigidbody.linearVelocity += impulse.ToUnity() / rigidbody.mass;
            }

            rigidbody.WakeUp();
        }

        public void AddTorque(BodyHandle body, System.Numerics.Vector3 torque)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddTorque(torque.ToUnity(), ForceMode.Force);
            rigidbody.WakeUp();
        }

        public void AddTorqueImpulse(BodyHandle body, System.Numerics.Vector3 torqueImpulse)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (!rigidbody.isKinematic)
            {
                rigidbody.angularVelocity += AngularVelocityChange(rigidbody, torqueImpulse.ToUnity());
            }

            rigidbody.WakeUp();
        }

        public void AddForceAtPoint(BodyHandle body, System.Numerics.Vector3 force, System.Numerics.Vector3 point)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddForceAtPosition(force.ToUnity(), point.ToUnity(), ForceMode.Force);
            rigidbody.WakeUp();
        }

        public void AddImpulseAtPoint(BodyHandle body, System.Numerics.Vector3 impulse, System.Numerics.Vector3 point)
        {
            Rigidbody rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (!rigidbody.isKinematic)
            {
                Vector3 push = impulse.ToUnity();
                rigidbody.linearVelocity += push / rigidbody.mass;
                rigidbody.angularVelocity += AngularVelocityChange(rigidbody, Vector3.Cross(point.ToUnity() - rigidbody.worldCenterOfMass, push));
            }

            rigidbody.WakeUp();
        }

        public void Step(float seconds) => physicsScene.Simulate(seconds);

        public PhysicsSnapshot CreateSnapshot() => new RigidbodySnapshot();

        public void Save(PhysicsSnapshot into)
        {
            var snapshot = Expect(into);
            snapshot.Entries.Clear();
            found.Clear();
            foreach (Scene scene in scenes)
            {
                if (!scene.isLoaded)
                {
                    continue;
                }

                scene.GetRootGameObjects(roots);
                foreach (GameObject root in roots)
                {
                    found.Clear();
                    root.GetComponentsInChildren(found);
                    foreach (Rigidbody rigidbody in found)
                    {
                        if (!IsKinematic(rigidbody) && !pinned.Contains(rigidbody))
                        {
                            snapshot.Entries.Add(disabled.TryGetValue(rigidbody, out DisabledBody held) ? new RigidbodyEntry(rigidbody, held) : new RigidbodyEntry(rigidbody));
                        }
                    }
                }
            }

            roots.Clear();
            found.Clear();
        }

        public void Load(PhysicsSnapshot from)
        {
            foreach (RigidbodyEntry entry in Expect(from).Entries)
            {
                Rigidbody rigidbody = entry.Rigidbody;
                if (rigidbody == null || rigidbody.gameObject.scene.GetPhysicsScene() != physicsScene || IsKinematic(rigidbody) || pinned.Contains(rigidbody))
                {
                    continue;
                }

                if (!entry.Enabled)
                {
                    if (handles.ContainsKey(rigidbody))
                    {
                        Place(rigidbody, entry.Position, entry.Rotation);
                        HoldDisabled(rigidbody, new DisabledBody(false, entry.Velocity, entry.AngularVelocity));
                    }

                    continue;
                }

                if (disabled.Remove(rigidbody))
                {
                    Recollide(rigidbody, false);
                }

                Place(rigidbody, entry.Position, entry.Rotation);
                rigidbody.linearVelocity = entry.Velocity;
                rigidbody.angularVelocity = entry.AngularVelocity;
                if (entry.Sleeping)
                {
                    rigidbody.Sleep();
                }
                else
                {
                    rigidbody.WakeUp();
                }
            }
        }

        public bool Raycast(System.Numerics.Vector3 origin, System.Numerics.Vector3 direction, float maxDistance, in QueryFilter filter, out RayHit hit)
        {
            Vector3 start = origin.ToUnity();
            Vector3 along = direction.ToUnity().normalized;
            if (along == Vector3.zero)
            {
                hit = default;
                return false;
            }

            int inside = OverlapColliders(BodyShape.Sphere(0f), start, Quaternion.identity, filter);
            if (StartsInside(inside, start, along, filter, out hit))
            {
                return true;
            }

            int count;
            while ((count = physicsScene.Raycast(start, along, castBuffer, maxDistance, filter.LayerMask, TriggersOf(filter))) == castBuffer.Length)
            {
                castBuffer = new RaycastHit[castBuffer.Length * 2];
            }

            return Nearest(count, start, along, filter, out hit);
        }

        public bool ShapeCast(in BodyShape shape, System.Numerics.Vector3 position, System.Numerics.Quaternion rotation, System.Numerics.Vector3 direction, float maxDistance, in QueryFilter filter, out RayHit hit)
        {
            CheckQueryShape(shape);
            Vector3 start = position.ToUnity();
            Quaternion turn = rotation.ToUnity();
            Vector3 along = direction.ToUnity().normalized;
            if (along == Vector3.zero)
            {
                hit = default;
                return false;
            }

            int inside = OverlapColliders(shape, start, turn, filter);
            if (StartsInside(inside, start, along, filter, out hit))
            {
                return true;
            }

            int count;
            while ((count = CastOnce(shape, start, turn, along, maxDistance, filter)) == castBuffer.Length)
            {
                castBuffer = new RaycastHit[castBuffer.Length * 2];
            }

            return Nearest(count, start, along, filter, out hit);
        }

        public int GetContactPoints(BodyHandle body, BodyHandle other, in QueryFilter filter, List<ContactPointInfo> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            return 0;
        }

        public int Overlap(in BodyShape shape, System.Numerics.Vector3 position, System.Numerics.Quaternion rotation, in QueryFilter filter, BodyHandle[] results)
        {
            CheckQueryShape(shape);
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            int count = OverlapColliders(shape, position.ToUnity(), rotation.ToUnity(), filter);
            overlapped.Clear();
            int written = 0;
            for (int index = 0; index < count && written < results.Length; index++)
            {
                Rigidbody owner = overlapBuffer[index].attachedRigidbody;
                BodyHandle handle = HandleOf(owner);
                if (handle.IsValid && !Skipped(owner, handle, filter) && overlapped.Add(handle.Value))
                {
                    results[written++] = handle;
                }
            }

            Array.Clear(overlapBuffer, 0, count);
            return written;
        }

        internal static int EntryCount(PhysicsSnapshot snapshot) => Expect(snapshot).Entries.Count;

        internal bool IsDisabledDynamic(Rigidbody rigidbody) => rigidbody != null && disabled.TryGetValue(rigidbody, out DisabledBody held) && !held.Kinematic;

        internal bool TakeDisabled(Rigidbody rigidbody, out DisabledBody held)
        {
            held = default;
            return rigidbody != null && handles.ContainsKey(rigidbody) && disabled.TryGetValue(rigidbody, out held);
        }

        internal void HoldDisabled(Rigidbody rigidbody, in DisabledBody held)
        {
            Register(rigidbody);
            disabled[rigidbody] = held;
            rigidbody.isKinematic = true;
            rigidbody.detectCollisions = false;
        }

        private bool IsKinematic(Rigidbody rigidbody) => disabled.TryGetValue(rigidbody, out DisabledBody held) ? held.Kinematic : rigidbody.isKinematic;

        private void Disable(Rigidbody rigidbody)
        {
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            HoldDisabled(rigidbody, new DisabledBody(rigidbody.isKinematic, rigidbody.linearVelocity, rigidbody.angularVelocity));
        }

        private void Enable(Rigidbody rigidbody)
        {
            if (!disabled.Remove(rigidbody, out DisabledBody held))
            {
                return;
            }

            Recollide(rigidbody, held.Kinematic);
            if (!held.Kinematic)
            {
                rigidbody.linearVelocity = held.Velocity;
                rigidbody.angularVelocity = held.AngularVelocity;
            }

            rigidbody.WakeUp();
        }

        private void Recollide(Rigidbody rigidbody, bool kinematic)
        {
            rigidbody.isKinematic = kinematic;
            rigidbody.detectCollisions = true;
            if (!handles.TryGetValue(rigidbody, out int handle) || !ignoredPairs.TryGetValue(handle, out HashSet<int> partners))
            {
                return;
            }

            foreach (int partner in partners)
            {
                if (bodies.TryGetValue(partner, out Rigidbody other) && other != null)
                {
                    IgnoreColliders(rigidbody, other, true);
                }
            }
        }

        private HashSet<int> PairsOf(int body)
        {
            if (!ignoredPairs.TryGetValue(body, out HashSet<int> partners))
            {
                partners = new HashSet<int>();
                ignoredPairs.Add(body, partners);
            }

            return partners;
        }

        private void ForgetIgnoredPairs(int body, Rigidbody rigidbody)
        {
            if (!ignoredPairs.Remove(body, out HashSet<int> partners))
            {
                return;
            }

            foreach (int partner in partners)
            {
                if (ignoredPairs.TryGetValue(partner, out HashSet<int> back))
                {
                    back.Remove(body);
                }

                if (rigidbody != null && bodies.TryGetValue(partner, out Rigidbody other) && other != null)
                {
                    IgnoreColliders(rigidbody, other, false);
                }
            }
        }

        private void IgnoreColliders(Rigidbody first, Rigidbody second, bool ignored)
        {
            CollidersOf(first, ownColliders);
            CollidersOf(second, otherColliders);
            foreach (Collider own in ownColliders)
            {
                foreach (Collider other in otherColliders)
                {
                    Physics.IgnoreCollision(own, other, ignored);
                }
            }

            ownColliders.Clear();
            otherColliders.Clear();
        }

        private static void CollidersOf(Rigidbody rigidbody, List<Collider> into)
        {
            rigidbody.GetComponentsInChildren(true, into);
            into.RemoveAll(collider => collider.GetComponentInParent<Rigidbody>(true) != rigidbody);
        }

        private BoundingBox BoundsAtCurrentPose(Rigidbody rigidbody)
        {
            CollidersOf(rigidbody, ownColliders);
            bool any = false;
            Bounds union = default;
            foreach (Collider collider in ownColliders)
            {
                if (!collider.enabled || !collider.gameObject.activeInHierarchy)
                {
                    continue;
                }

                if (any)
                {
                    union.Encapsulate(collider.bounds);
                }
                else
                {
                    union = collider.bounds;
                    any = true;
                }
            }

            ownColliders.Clear();
            System.Numerics.Vector3 position = rigidbody.position.ToNumerics();
            return any ? new BoundingBox(union.min.ToNumerics(), union.max.ToNumerics()) : new BoundingBox(position, position);
        }

        internal void Include(Scene scene)
        {
            if (!scenes.Contains(scene))
            {
                scenes.Add(scene);
            }
        }

        internal bool ForgetUnloadedScenes()
        {
            scenes.RemoveAll(scene => !scene.isLoaded);
            return scenes.Count > 0;
        }

        private Scene FirstLoadedScene()
        {
            foreach (Scene scene in scenes)
            {
                if (scene.isLoaded)
                {
                    return scene;
                }
            }

            throw new InvalidOperationException("the physics world has no loaded scene");
        }

        private static void Place(Rigidbody rigidbody, Vector3 position, Quaternion rotation)
        {
            rigidbody.position = position;
            rigidbody.rotation = rotation;
            rigidbody.transform.SetPositionAndRotation(position, rotation);
        }

        private static void AddCollider(Transform body, in ColliderDesc desc, List<Mesh> owned)
        {
            var part = new GameObject("FomoxaCollider") { layer = desc.Layer };
            part.transform.SetParent(body, false);
            part.transform.SetLocalPositionAndRotation(desc.Position.ToUnity(), desc.Rotation.ToUnity());
            Collider collider = AddShape(part, desc.Shape, owned);
            collider.isTrigger = desc.IsTrigger;
            collider.sharedMaterial = ColliderMaterials.ToUnity(desc.Material);
        }

        private static Collider AddShape(GameObject part, in BodyShape shape, List<Mesh> owned)
        {
            switch (shape.Kind)
            {
                case ShapeKind.Box:
                    var box = part.AddComponent<BoxCollider>();
                    box.size = (shape.HalfExtents * 2f).ToUnity();
                    return box;
                case ShapeKind.Sphere:
                    var sphere = part.AddComponent<SphereCollider>();
                    sphere.radius = shape.Radius;
                    return sphere;
                case ShapeKind.Capsule:
                    var capsule = part.AddComponent<CapsuleCollider>();
                    capsule.radius = shape.Radius;
                    capsule.height = (shape.HalfHeight + shape.Radius) * 2f;
                    return capsule;
                case ShapeKind.ConvexHull:
                    var hull = part.AddComponent<MeshCollider>();
                    hull.convex = true;
                    hull.sharedMesh = CreateMesh(shape.Points, null, owned);
                    return hull;
                default:
                    var mesh = part.AddComponent<MeshCollider>();
                    mesh.sharedMesh = CreateMesh(shape.Points, shape.Triangles, owned);
                    return mesh;
            }
        }

        private static Vector3 AngularVelocityChange(Rigidbody rigidbody, Vector3 angularImpulse)
        {
            Quaternion frame = rigidbody.rotation * rigidbody.inertiaTensorRotation;
            Vector3 local = Quaternion.Inverse(frame) * angularImpulse;
            Vector3 inertia = rigidbody.inertiaTensor;
            return frame * new Vector3(Divide(local.x, inertia.x), Divide(local.y, inertia.y), Divide(local.z, inertia.z));
        }

        private static float Divide(float value, float by) => by > 0f ? value / by : 0f;

        private static RigidbodyConstraints ConstraintsOf(BodyLocks locks)
        {
            RigidbodyConstraints constraints = RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.PositionX) != 0 ? RigidbodyConstraints.FreezePositionX : RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.PositionY) != 0 ? RigidbodyConstraints.FreezePositionY : RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.PositionZ) != 0 ? RigidbodyConstraints.FreezePositionZ : RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.RotationX) != 0 ? RigidbodyConstraints.FreezeRotationX : RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.RotationY) != 0 ? RigidbodyConstraints.FreezeRotationY : RigidbodyConstraints.None;
            constraints |= (locks & BodyLocks.RotationZ) != 0 ? RigidbodyConstraints.FreezeRotationZ : RigidbodyConstraints.None;
            return constraints;
        }

        private static Mesh CreateMesh(IReadOnlyList<System.Numerics.Vector3> points, IReadOnlyList<int> triangles, List<Mesh> owned)
        {
            var vertices = new Vector3[points.Count];
            for (int index = 0; index < vertices.Length; index++)
            {
                vertices[index] = points[index].ToUnity();
            }

            var mesh = new Mesh { name = "FomoxaMesh", vertices = vertices };
            if (triangles != null)
            {
                var indices = new int[triangles.Count];
                for (int index = 0; index < indices.Length; index++)
                {
                    indices[index] = triangles[index];
                }

                mesh.triangles = indices;
            }

            owned.Add(mesh);
            return mesh;
        }

        private int OverlapColliders(in BodyShape shape, Vector3 position, Quaternion rotation, in QueryFilter filter)
        {
            int count;
            while ((count = OverlapOnce(shape, position, rotation, filter)) == overlapBuffer.Length)
            {
                overlapBuffer = new Collider[overlapBuffer.Length * 2];
            }

            return count;
        }

        private int OverlapOnce(in BodyShape shape, Vector3 position, Quaternion rotation, in QueryFilter filter)
        {
            switch (shape.Kind)
            {
                case ShapeKind.Box:
                    return physicsScene.OverlapBox(position, shape.HalfExtents.ToUnity(), overlapBuffer, rotation, filter.LayerMask, TriggersOf(filter));
                case ShapeKind.Sphere:
                    return physicsScene.OverlapSphere(position, shape.Radius, overlapBuffer, filter.LayerMask, TriggersOf(filter));
                default:
                    Vector3 axis = rotation * new Vector3(0f, shape.HalfHeight, 0f);
                    return physicsScene.OverlapCapsule(position - axis, position + axis, shape.Radius, overlapBuffer, filter.LayerMask, TriggersOf(filter));
            }
        }

        private int CastOnce(in BodyShape shape, Vector3 position, Quaternion rotation, Vector3 along, float maxDistance, in QueryFilter filter)
        {
            switch (shape.Kind)
            {
                case ShapeKind.Box:
                    return physicsScene.BoxCast(position, shape.HalfExtents.ToUnity(), along, castBuffer, rotation, maxDistance, filter.LayerMask, TriggersOf(filter));
                case ShapeKind.Sphere:
                    return physicsScene.SphereCast(position, shape.Radius, along, castBuffer, maxDistance, filter.LayerMask, TriggersOf(filter));
                default:
                    Vector3 axis = rotation * new Vector3(0f, shape.HalfHeight, 0f);
                    return physicsScene.CapsuleCast(position - axis, position + axis, shape.Radius, along, castBuffer, maxDistance, filter.LayerMask, TriggersOf(filter));
            }
        }

        private bool StartsInside(int count, Vector3 start, Vector3 along, in QueryFilter filter, out RayHit hit)
        {
            hit = default;
            bool found = false;
            for (int index = 0; index < count && !found; index++)
            {
                Rigidbody owner = overlapBuffer[index].attachedRigidbody;
                BodyHandle body = HandleOf(owner);
                if (!Skipped(owner, body, filter))
                {
                    hit = new RayHit(body, ColliderIndexOf(body, owner, overlapBuffer[index]), start.ToNumerics(), (-along).ToNumerics(), 0f);
                    found = true;
                }
            }

            Array.Clear(overlapBuffer, 0, count);
            return found;
        }

        private bool Nearest(int count, Vector3 start, Vector3 along, in QueryFilter filter, out RayHit hit)
        {
            int best = -1;
            for (int index = 0; index < count; index++)
            {
                if (!Skipped(castBuffer[index].rigidbody, HandleOf(castBuffer[index].rigidbody), filter) && (best < 0 || castBuffer[index].distance < castBuffer[best].distance))
                {
                    best = index;
                }
            }

            if (best < 0)
            {
                hit = default;
            }
            else
            {
                RaycastHit found = castBuffer[best];
                BodyHandle body = HandleOf(found.rigidbody);
                int colliderIndex = ColliderIndexOf(body, found.rigidbody, found.collider);
                hit = found.distance > 0f
                    ? new RayHit(body, colliderIndex, found.point.ToNumerics(), found.normal.ToNumerics(), found.distance)
                    : new RayHit(body, colliderIndex, start.ToNumerics(), (-along).ToNumerics(), 0f);
            }

            Array.Clear(castBuffer, 0, count);
            return best >= 0;
        }

        private static bool Excluded(BodyHandle body, in QueryFilter filter) => filter.ExcludeBody.IsValid && body.Equals(filter.ExcludeBody);

        private bool Skipped(Rigidbody owner, BodyHandle body, in QueryFilter filter) => (owner != null && disabled.ContainsKey(owner)) || Excluded(body, filter);

        private static QueryTriggerInteraction TriggersOf(in QueryFilter filter) =>
            filter.IncludeTriggers ? QueryTriggerInteraction.Collide : QueryTriggerInteraction.Ignore;

        private static void CheckQueryShape(in BodyShape shape)
        {
            if (shape.Kind != ShapeKind.Box && shape.Kind != ShapeKind.Sphere && shape.Kind != ShapeKind.Capsule)
            {
                throw new ArgumentException($"a {shape.Kind} cannot be a query shape; use a box, a sphere or a capsule", nameof(shape));
            }
        }

        private static RigidbodySnapshot Expect(PhysicsSnapshot snapshot) =>
            snapshot as RigidbodySnapshot ?? throw new ArgumentException("the snapshot was not created by this backend", nameof(snapshot));

        private int ColliderIndexOf(BodyHandle body, Rigidbody owner, Collider collider)
        {
            if (!body.IsValid || owner == null)
            {
                return -1;
            }

            if (!colliderSources.TryGetValue(owner, out List<Collider> sources))
            {
                sources = new List<Collider>();
                try
                {
                    if (!BodyDescriptions.TryDescribe(owner.gameObject, out _, sources))
                    {
                        sources.Clear();
                    }
                }
                catch (NotSupportedException)
                {
                    sources.Clear();
                }

                colliderSources.Add(owner, sources);
            }

            return sources.IndexOf(collider);
        }

        private BodyHandle HandleOf(Rigidbody rigidbody) =>
            rigidbody != null && handles.TryGetValue(rigidbody, out int handle) ? new BodyHandle(handle) : default;

        private Rigidbody Require(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody rigidbody) || rigidbody == null)
            {
                throw new ArgumentException($"body {body.Value} is not in this world", nameof(body));
            }

            return rigidbody;
        }

        private sealed class RigidbodySnapshot : PhysicsSnapshot
        {
            public readonly List<RigidbodyEntry> Entries = new List<RigidbodyEntry>();
        }

        private readonly struct RigidbodyEntry
        {
            public RigidbodyEntry(Rigidbody rigidbody)
            {
                Rigidbody = rigidbody;
                Position = rigidbody.position;
                Rotation = rigidbody.rotation;
                Velocity = rigidbody.linearVelocity;
                AngularVelocity = rigidbody.angularVelocity;
                Sleeping = rigidbody.IsSleeping();
                Enabled = true;
            }

            public RigidbodyEntry(Rigidbody rigidbody, in DisabledBody held)
            {
                Rigidbody = rigidbody;
                Position = rigidbody.position;
                Rotation = rigidbody.rotation;
                Velocity = held.Velocity;
                AngularVelocity = held.AngularVelocity;
                Sleeping = false;
                Enabled = false;
            }

            public Rigidbody Rigidbody { get; }

            public Vector3 Position { get; }

            public Quaternion Rotation { get; }

            public Vector3 Velocity { get; }

            public Vector3 AngularVelocity { get; }

            public bool Sleeping { get; }

            public bool Enabled { get; }
        }

        internal readonly struct DisabledBody
        {
            public DisabledBody(bool kinematic, Vector3 velocity, Vector3 angularVelocity)
            {
                Kinematic = kinematic;
                Velocity = velocity;
                AngularVelocity = angularVelocity;
            }

            public bool Kinematic { get; }

            public Vector3 Velocity { get; }

            public Vector3 AngularVelocity { get; }
        }

        private readonly struct QueryPose
        {
            public QueryPose(Vector3 position, Quaternion rotation, bool sleeping)
            {
                Position = position;
                Rotation = rotation;
                Sleeping = sleeping;
            }

            public Vector3 Position { get; }

            public Quaternion Rotation { get; }

            public bool Sleeping { get; }
        }
    }
}
