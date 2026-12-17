using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Simulation;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    public sealed class UnityPhysicsWorld2D : IPhysicsWorld2D
    {
        private readonly PhysicsScene2D physicsScene;
        private readonly List<Scene> scenes = new List<Scene>();
        private readonly Dictionary<int, Rigidbody2D> bodies = new Dictionary<int, Rigidbody2D>();
        private readonly Dictionary<Rigidbody2D, QueryPose2D> queryPoses = new Dictionary<Rigidbody2D, QueryPose2D>();
        private readonly Dictionary<Rigidbody2D, int> handles = new Dictionary<Rigidbody2D, int>();
        private readonly Dictionary<Rigidbody2D, List<Collider2D>> colliderSources = new Dictionary<Rigidbody2D, List<Collider2D>>();
        private readonly HashSet<int> created = new HashSet<int>();
        private readonly HashSet<Rigidbody2D> pinned = new HashSet<Rigidbody2D>();
        private readonly Dictionary<Rigidbody2D, DisabledBody2D> disabled = new Dictionary<Rigidbody2D, DisabledBody2D>();
        private readonly Dictionary<int, HashSet<int>> ignoredPairs = new Dictionary<int, HashSet<int>>();
        private readonly List<Collider2D> ownColliders = new List<Collider2D>();
        private readonly List<Collider2D> otherColliders = new List<Collider2D>();
        private readonly List<GameObject> roots = new List<GameObject>();
        private readonly List<Rigidbody2D> found = new List<Rigidbody2D>();
        private readonly HashSet<int> overlapped = new HashSet<int>();
        private Collider2D[] overlapBuffer = new Collider2D[64];
        private RaycastHit2D[] castBuffer = new RaycastHit2D[64];
        private ContactPoint2D[] contactBuffer = new ContactPoint2D[64];
        private readonly List<Contact2DEntry> loadedContacts = new List<Contact2DEntry>();
        private bool contactsLoaded;
        private int nextHandle = 1;

        public UnityPhysicsWorld2D(Scene scene)
        {
            if (!scene.IsValid())
            {
                throw new ArgumentException("the scene is not valid", nameof(scene));
            }

            physicsScene = scene.GetPhysicsScene2D();
            scenes.Add(scene);
        }

        public PhysicsScene2D PhysicsScene => physicsScene;

        public IReadOnlyList<Scene> Scenes => scenes;

        public PhysicsBackend Backend => PhysicsBackend.Rigidbody;

        public BodyHandle Register(Rigidbody2D rigidbody)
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

        public BodyHandle CreateBody(in BodyDesc2D desc)
        {
            var body = new GameObject("FomoxaBody2D");
            SceneManager.MoveGameObjectToScene(body, FirstLoadedScene());
            body.transform.SetPositionAndRotation(desc.Position.ToUnity(), Quaternion.AngleAxis(ToDegrees(desc.Rotation), Vector3.forward));
            foreach (ColliderDesc2D collider in desc.Colliders)
            {
                AddCollider(body.transform, collider);
            }

            var rigidbody = body.AddComponent<Rigidbody2D>();
            rigidbody.bodyType = desc.Kind == BodyKind.Dynamic ? RigidbodyType2D.Dynamic : RigidbodyType2D.Kinematic;
            rigidbody.mass = desc.Mass > 0f ? desc.Mass : 1f;
            BodyMotion2D motion = desc.Motion;
            rigidbody.constraints = ConstraintsOf(motion.Locks);
            rigidbody.gravityScale = desc.Kind == BodyKind.Dynamic ? motion.GravityScale : 0f;
            rigidbody.linearDamping = motion.LinearDamping;
            rigidbody.angularDamping = motion.AngularDamping;
            rigidbody.collisionDetectionMode = motion.ContinuousCollision ? CollisionDetectionMode2D.Continuous : CollisionDetectionMode2D.Discrete;
            BodyHandle handle = Register(rigidbody);
            created.Add(handle.Value);
            return handle;
        }

        internal GameObject CreateStatic(Scene scene, IReadOnlyList<ColliderDesc2D> colliders)
        {
            var group = new GameObject("FomoxaStatic2D") { hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSaveInEditor };
            SceneManager.MoveGameObjectToScene(group, scene);
            foreach (ColliderDesc2D collider in colliders)
            {
                AddCollider(group.transform, collider);
            }

            return group;
        }

        internal GameObject ObjectOf(BodyHandle body) => Require(body).gameObject;

        internal void Release(Rigidbody2D rigidbody)
        {
            if (rigidbody != null && handles.ContainsKey(rigidbody))
            {
                Enable(rigidbody);
                Forget(rigidbody);
            }
        }

        internal void Forget(Rigidbody2D rigidbody)
        {
            if (rigidbody != null && handles.TryGetValue(rigidbody, out int handle))
            {
                RemoveBody(new BodyHandle(handle));
            }
        }

        public bool RemoveBody(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody2D rigidbody))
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

            return true;
        }

        public bool Contains(BodyHandle body) => bodies.TryGetValue(body.Value, out Rigidbody2D rigidbody) && rigidbody != null;

        public BodyState2D GetBody(BodyHandle body)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.TryGetValue(rigidbody, out DisabledBody2D held))
            {
                return new BodyState2D
                {
                    Position = held.Position.ToNumerics(),
                    Rotation = ToRadians(held.Rotation),
                    Velocity = held.Velocity.ToNumerics(),
                    AngularVelocity = ToRadians(held.AngularVelocity),
                };
            }

            return new BodyState2D
            {
                Position = rigidbody.position.ToNumerics(),
                Rotation = ToRadians(rigidbody.rotation),
                Velocity = rigidbody.linearVelocity.ToNumerics(),
                AngularVelocity = ToRadians(rigidbody.angularVelocity),
            };
        }

        public BodyKind GetKind(BodyHandle body)
        {
            switch (Require(body).bodyType)
            {
                case RigidbodyType2D.Dynamic:
                    return BodyKind.Dynamic;
                case RigidbodyType2D.Kinematic:
                    return BodyKind.Kinematic;
                default:
                    return BodyKind.Static;
            }
        }

        public void SetKind(BodyHandle body, BodyKind kind)
        {
            Rigidbody2D rigidbody = Require(body);
            switch (kind)
            {
                case BodyKind.Dynamic:
                    rigidbody.bodyType = RigidbodyType2D.Dynamic;
                    break;
                case BodyKind.Kinematic:
                    rigidbody.bodyType = RigidbodyType2D.Kinematic;
                    break;
                default:
                    rigidbody.bodyType = RigidbodyType2D.Static;
                    break;
            }
        }

        public float GetMass(BodyHandle body) => Require(body).mass;

        public void SetBody(BodyHandle body, in BodyState2D state)
        {
            Rigidbody2D rigidbody = Require(body);
            Place(rigidbody, state.Position.ToUnity(), ToDegrees(state.Rotation));
            if (disabled.TryGetValue(rigidbody, out DisabledBody2D held))
            {
                disabled[rigidbody] = rigidbody.bodyType == RigidbodyType2D.Dynamic
                    ? new DisabledBody2D(state.Position.ToUnity(), ToDegrees(state.Rotation), state.Velocity.ToUnity(), ToDegrees(state.AngularVelocity))
                    : new DisabledBody2D(state.Position.ToUnity(), ToDegrees(state.Rotation), held.Velocity, held.AngularVelocity);
                return;
            }

            if (rigidbody.bodyType == RigidbodyType2D.Dynamic)
            {
                rigidbody.linearVelocity = state.Velocity.ToUnity();
                rigidbody.angularVelocity = ToDegrees(state.AngularVelocity);
            }

            rigidbody.WakeUp();
        }

        public void SetQueryPose(BodyHandle body, System.Numerics.Vector2 position, float rotation)
        {
            Rigidbody2D rigidbody = Require(body);
            if (!queryPoses.ContainsKey(rigidbody))
            {
                queryPoses.Add(rigidbody, new QueryPose2D(rigidbody.position, rigidbody.rotation, rigidbody.IsSleeping()));
            }

            rigidbody.position = position.ToUnity();
            rigidbody.rotation = ToDegrees(rotation);
        }

        public void ClearQueryPose(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody2D rigidbody) || rigidbody == null || !queryPoses.TryGetValue(rigidbody, out QueryPose2D saved))
            {
                return;
            }

            queryPoses.Remove(rigidbody);
            rigidbody.position = saved.Position;
            rigidbody.rotation = saved.Rotation;
            if (disabled.TryGetValue(rigidbody, out DisabledBody2D held))
            {
                disabled[rigidbody] = new DisabledBody2D(saved.Position, saved.Rotation, held.Velocity, held.AngularVelocity);
            }

            if (saved.Sleeping)
            {
                rigidbody.Sleep();
            }
        }

        public void SetRewindable(BodyHandle body, bool rewindable)
        {
            Rigidbody2D rigidbody = Require(body);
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
            Rigidbody2D rigidbody = Require(body);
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
            Rigidbody2D first = Require(a);
            Rigidbody2D second = Require(b);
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

        public BoundingBox2D GetBounds(BodyHandle body)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.TryGetValue(rigidbody, out DisabledBody2D held))
            {
                return new BoundingBox2D(held.Position.ToNumerics(), held.Position.ToNumerics());
            }

            if (!queryPoses.TryGetValue(rigidbody, out QueryPose2D saved))
            {
                return BoundsAtCurrentPose(rigidbody);
            }

            Vector2 queryPosition = rigidbody.position;
            float queryRotation = rigidbody.rotation;
            rigidbody.position = saved.Position;
            rigidbody.rotation = saved.Rotation;
            BoundingBox2D bounds = BoundsAtCurrentPose(rigidbody);
            rigidbody.position = queryPosition;
            rigidbody.rotation = queryRotation;
            return bounds;
        }

        public void AddForce(BodyHandle body, System.Numerics.Vector2 force)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddForce(force.ToUnity(), ForceMode2D.Force);
            rigidbody.WakeUp();
        }

        public void AddImpulse(BodyHandle body, System.Numerics.Vector2 impulse)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (rigidbody.bodyType == RigidbodyType2D.Dynamic)
            {
                rigidbody.linearVelocity += impulse.ToUnity() / rigidbody.mass;
            }

            rigidbody.WakeUp();
        }

        public void AddTorque(BodyHandle body, float torque)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddTorque(torque, ForceMode2D.Force);
            rigidbody.WakeUp();
        }

        public void AddTorqueImpulse(BodyHandle body, float torqueImpulse)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (rigidbody.bodyType == RigidbodyType2D.Dynamic && rigidbody.inertia > 0f)
            {
                rigidbody.angularVelocity += ToDegrees(torqueImpulse / rigidbody.inertia);
            }

            rigidbody.WakeUp();
        }

        public void AddForceAtPoint(BodyHandle body, System.Numerics.Vector2 force, System.Numerics.Vector2 point)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            rigidbody.AddForceAtPosition(force.ToUnity(), point.ToUnity(), ForceMode2D.Force);
            rigidbody.WakeUp();
        }

        public void AddImpulseAtPoint(BodyHandle body, System.Numerics.Vector2 impulse, System.Numerics.Vector2 point)
        {
            Rigidbody2D rigidbody = Require(body);
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            if (rigidbody.bodyType == RigidbodyType2D.Dynamic)
            {
                Vector2 push = impulse.ToUnity();
                rigidbody.linearVelocity += push / rigidbody.mass;
                if (rigidbody.inertia > 0f)
                {
                    Vector2 arm = point.ToUnity() - rigidbody.worldCenterOfMass;
                    rigidbody.angularVelocity += ToDegrees((arm.x * push.y - arm.y * push.x) / rigidbody.inertia);
                }
            }

            rigidbody.WakeUp();
        }

        public void Step(float seconds)
        {
            physicsScene.Simulate(seconds);
            contactsLoaded = false;
            loadedContacts.Clear();
        }

        public PhysicsSnapshot CreateSnapshot() => new Rigidbody2DSnapshot();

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
                    foreach (Rigidbody2D rigidbody in found)
                    {
                        if (IsRewound(rigidbody))
                        {
                            snapshot.Entries.Add(disabled.TryGetValue(rigidbody, out DisabledBody2D held) ? new Rigidbody2DEntry(rigidbody, held) : new Rigidbody2DEntry(rigidbody));
                        }
                    }
                }
            }

            roots.Clear();
            found.Clear();
            SaveContacts(snapshot.Contacts);
        }

        public void Load(PhysicsSnapshot from)
        {
            var snapshot = Expect(from);
            loadedContacts.Clear();
            loadedContacts.AddRange(snapshot.Contacts);
            contactsLoaded = true;
            foreach (Rigidbody2DEntry entry in snapshot.Entries)
            {
                Rigidbody2D rigidbody = entry.Rigidbody;
                if (rigidbody == null || rigidbody.gameObject.scene.GetPhysicsScene2D() != physicsScene || !IsRewound(rigidbody))
                {
                    continue;
                }

                if (!entry.Enabled)
                {
                    if (handles.ContainsKey(rigidbody))
                    {
                        rigidbody.simulated = false;
                        disabled[rigidbody] = new DisabledBody2D(entry.Position, entry.Rotation, entry.Velocity, entry.AngularVelocity);
                        Place(rigidbody, entry.Position, entry.Rotation);
                    }

                    continue;
                }

                if (disabled.Remove(rigidbody))
                {
                    Resimulate(rigidbody);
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

        public bool Raycast(System.Numerics.Vector2 origin, System.Numerics.Vector2 direction, float maxDistance, in QueryFilter filter, out RayHit2D hit)
        {
            Vector2 start = origin.ToUnity();
            Vector2 along = direction.ToUnity().normalized;
            if (along == Vector2.zero)
            {
                hit = default;
                return false;
            }

            ContactFilter2D contacts = ContactsOf(filter);
            int inside;
            while ((inside = physicsScene.OverlapPoint(start, contacts, overlapBuffer)) == overlapBuffer.Length)
            {
                overlapBuffer = new Collider2D[overlapBuffer.Length * 2];
            }

            if (StartsInside(inside, start, along, filter, out hit))
            {
                return true;
            }

            int count;
            while ((count = physicsScene.Raycast(start, along, maxDistance, contacts, castBuffer)) == castBuffer.Length)
            {
                castBuffer = new RaycastHit2D[castBuffer.Length * 2];
            }

            return Nearest(count, start, along, filter, out hit);
        }

        public bool ShapeCast(in BodyShape2D shape, System.Numerics.Vector2 position, float rotation, System.Numerics.Vector2 direction, float maxDistance, in QueryFilter filter, out RayHit2D hit)
        {
            CheckQueryShape(shape);
            Vector2 start = position.ToUnity();
            float angle = ToDegrees(rotation);
            Vector2 along = direction.ToUnity().normalized;
            if (along == Vector2.zero)
            {
                hit = default;
                return false;
            }

            ContactFilter2D contacts = ContactsOf(filter);
            int inside = OverlapColliders(shape, start, angle, contacts);
            if (StartsInside(inside, start, along, filter, out hit))
            {
                return true;
            }

            int count;
            while ((count = CastOnce(shape, start, angle, along, maxDistance, contacts)) == castBuffer.Length)
            {
                castBuffer = new RaycastHit2D[castBuffer.Length * 2];
            }

            return Nearest(count, start, along, filter, out hit);
        }

        public int GetContactPoints(BodyHandle body, BodyHandle other, in QueryFilter filter, List<ContactPointInfo2D> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            if (!bodies.TryGetValue(body.Value, out Rigidbody2D rigidbody) || rigidbody == null || disabled.ContainsKey(rigidbody))
            {
                return 0;
            }

            if (contactsLoaded)
            {
                foreach (Contact2DEntry entry in loadedContacts)
                {
                    if (entry.Body == body.Value && Accepts(entry.Far, other, filter))
                    {
                        into.Add(new ContactPointInfo2D(entry.Point.ToNumerics(), entry.Normal.ToNumerics(), entry.Depth));
                    }
                }

                return into.Count;
            }

            int count = ReadContacts(rigidbody);
            for (int index = 0; index < count; index++)
            {
                ContactPoint2D contact = contactBuffer[index];
                if (Accepts(contact.collider, other, filter))
                {
                    into.Add(new ContactPointInfo2D(contact.point.ToNumerics(), contact.normal.ToNumerics(), -contact.separation));
                }
            }

            Array.Clear(contactBuffer, 0, count);
            return into.Count;
        }

        public int Overlap(in BodyShape2D shape, System.Numerics.Vector2 position, float rotation, in QueryFilter filter, BodyHandle[] results)
        {
            CheckQueryShape(shape);
            if (results == null)
            {
                throw new ArgumentNullException(nameof(results));
            }

            int count = OverlapColliders(shape, position.ToUnity(), ToDegrees(rotation), ContactsOf(filter));
            overlapped.Clear();
            int written = 0;
            for (int index = 0; index < count && written < results.Length; index++)
            {
                Rigidbody2D owner = overlapBuffer[index].attachedRigidbody;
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

        internal bool IsDisabled(Rigidbody2D rigidbody) => rigidbody != null && disabled.ContainsKey(rigidbody);

        internal bool TakeDisabled(Rigidbody2D rigidbody, out DisabledBody2D held)
        {
            held = default;
            return rigidbody != null && handles.ContainsKey(rigidbody) && disabled.TryGetValue(rigidbody, out held);
        }

        internal void HoldDisabled(Rigidbody2D rigidbody, in DisabledBody2D held)
        {
            Register(rigidbody);
            disabled[rigidbody] = held;
            rigidbody.simulated = false;
        }

        private bool IsRewound(Rigidbody2D rigidbody) =>
            rigidbody.bodyType == RigidbodyType2D.Dynamic && (rigidbody.simulated || disabled.ContainsKey(rigidbody)) && !pinned.Contains(rigidbody);

        private void Disable(Rigidbody2D rigidbody)
        {
            if (disabled.ContainsKey(rigidbody))
            {
                return;
            }

            disabled.Add(rigidbody, new DisabledBody2D(rigidbody.position, rigidbody.rotation, rigidbody.linearVelocity, rigidbody.angularVelocity));
            rigidbody.simulated = false;
        }

        private void Enable(Rigidbody2D rigidbody)
        {
            if (!disabled.Remove(rigidbody, out DisabledBody2D held))
            {
                return;
            }

            Resimulate(rigidbody);
            Place(rigidbody, held.Position, held.Rotation);
            if (rigidbody.bodyType != RigidbodyType2D.Static)
            {
                rigidbody.linearVelocity = held.Velocity;
                rigidbody.angularVelocity = held.AngularVelocity;
            }

            rigidbody.WakeUp();
        }

        private void Resimulate(Rigidbody2D rigidbody)
        {
            rigidbody.simulated = true;
            if (!handles.TryGetValue(rigidbody, out int handle) || !ignoredPairs.TryGetValue(handle, out HashSet<int> partners))
            {
                return;
            }

            foreach (int partner in partners)
            {
                if (bodies.TryGetValue(partner, out Rigidbody2D other) && other != null)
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

        private void ForgetIgnoredPairs(int body, Rigidbody2D rigidbody)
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

                if (rigidbody != null && bodies.TryGetValue(partner, out Rigidbody2D other) && other != null)
                {
                    IgnoreColliders(rigidbody, other, false);
                }
            }
        }

        private void IgnoreColliders(Rigidbody2D first, Rigidbody2D second, bool ignored)
        {
            CollidersOf(first, ownColliders);
            CollidersOf(second, otherColliders);
            foreach (Collider2D own in ownColliders)
            {
                foreach (Collider2D other in otherColliders)
                {
                    Physics2D.IgnoreCollision(own, other, ignored);
                }
            }

            ownColliders.Clear();
            otherColliders.Clear();
        }

        private static void CollidersOf(Rigidbody2D rigidbody, List<Collider2D> into)
        {
            rigidbody.GetComponentsInChildren(true, into);
            into.RemoveAll(collider => collider.GetComponentInParent<Rigidbody2D>(true) != rigidbody);
        }

        private BoundingBox2D BoundsAtCurrentPose(Rigidbody2D rigidbody)
        {
            CollidersOf(rigidbody, ownColliders);
            bool any = false;
            Bounds union = default;
            foreach (Collider2D collider in ownColliders)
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
            System.Numerics.Vector2 position = rigidbody.position.ToNumerics();
            return any ? new BoundingBox2D(new System.Numerics.Vector2(union.min.x, union.min.y), new System.Numerics.Vector2(union.max.x, union.max.y)) : new BoundingBox2D(position, position);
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

        private static void Place(Rigidbody2D rigidbody, Vector2 position, float degrees)
        {
            rigidbody.position = position;
            rigidbody.rotation = degrees;
            Transform placed = rigidbody.transform;
            placed.SetPositionAndRotation(new Vector3(position.x, position.y, placed.position.z), Quaternion.AngleAxis(degrees, Vector3.forward));
        }

        private static void AddCollider(Transform body, in ColliderDesc2D desc)
        {
            var part = new GameObject("FomoxaCollider2D") { layer = desc.Layer };
            part.transform.SetParent(body, false);
            part.transform.SetLocalPositionAndRotation(new Vector3(desc.Position.X, desc.Position.Y, 0f), Quaternion.AngleAxis(ToDegrees(desc.Rotation), Vector3.forward));
            Collider2D collider = AddShape(part, desc.Shape);
            collider.isTrigger = desc.IsTrigger;
            collider.sharedMaterial = ColliderMaterials.ToUnity2D(desc.Material);
        }

        private static Collider2D AddShape(GameObject part, in BodyShape2D shape)
        {
            switch (shape.Kind)
            {
                case ShapeKind2D.Box:
                    var box = part.AddComponent<BoxCollider2D>();
                    box.size = (shape.HalfExtents * 2f).ToUnity();
                    return box;
                case ShapeKind2D.Circle:
                    var circle = part.AddComponent<CircleCollider2D>();
                    circle.radius = shape.Radius;
                    return circle;
                case ShapeKind2D.Capsule:
                    var capsule = part.AddComponent<CapsuleCollider2D>();
                    capsule.direction = CapsuleDirection2D.Vertical;
                    capsule.size = CapsuleSize(shape);
                    return capsule;
                case ShapeKind2D.ConvexPolygon:
                    var polygon = part.AddComponent<PolygonCollider2D>();
                    polygon.pathCount = 1;
                    polygon.SetPath(0, ToUnity(shape.Points));
                    return polygon;
                default:
                    var edge = part.AddComponent<EdgeCollider2D>();
                    edge.points = ToUnity(shape.Points);
                    return edge;
            }
        }

        private static RigidbodyConstraints2D ConstraintsOf(BodyLocks2D locks)
        {
            RigidbodyConstraints2D constraints = RigidbodyConstraints2D.None;
            constraints |= (locks & BodyLocks2D.PositionX) != 0 ? RigidbodyConstraints2D.FreezePositionX : RigidbodyConstraints2D.None;
            constraints |= (locks & BodyLocks2D.PositionY) != 0 ? RigidbodyConstraints2D.FreezePositionY : RigidbodyConstraints2D.None;
            constraints |= (locks & BodyLocks2D.Rotation) != 0 ? RigidbodyConstraints2D.FreezeRotation : RigidbodyConstraints2D.None;
            return constraints;
        }

        private static Vector2[] ToUnity(IReadOnlyList<System.Numerics.Vector2> points)
        {
            var converted = new Vector2[points.Count];
            for (int index = 0; index < converted.Length; index++)
            {
                converted[index] = points[index].ToUnity();
            }

            return converted;
        }

        private int OverlapColliders(in BodyShape2D shape, Vector2 position, float angle, ContactFilter2D contacts)
        {
            int count;
            while ((count = OverlapOnce(shape, position, angle, contacts)) == overlapBuffer.Length)
            {
                overlapBuffer = new Collider2D[overlapBuffer.Length * 2];
            }

            return count;
        }

        private int OverlapOnce(in BodyShape2D shape, Vector2 position, float angle, ContactFilter2D contacts)
        {
            switch (shape.Kind)
            {
                case ShapeKind2D.Box:
                    return physicsScene.OverlapBox(position, shape.HalfExtents.ToUnity() * 2f, angle, contacts, overlapBuffer);
                case ShapeKind2D.Circle:
                    return physicsScene.OverlapCircle(position, shape.Radius, contacts, overlapBuffer);
                default:
                    return physicsScene.OverlapCapsule(position, CapsuleSize(shape), CapsuleDirection2D.Vertical, angle, contacts, overlapBuffer);
            }
        }

        private int CastOnce(in BodyShape2D shape, Vector2 position, float angle, Vector2 along, float maxDistance, ContactFilter2D contacts)
        {
            switch (shape.Kind)
            {
                case ShapeKind2D.Box:
                    return physicsScene.BoxCast(position, shape.HalfExtents.ToUnity() * 2f, angle, along, maxDistance, contacts, castBuffer);
                case ShapeKind2D.Circle:
                    return physicsScene.CircleCast(position, shape.Radius, along, maxDistance, contacts, castBuffer);
                default:
                    return physicsScene.CapsuleCast(position, CapsuleSize(shape), CapsuleDirection2D.Vertical, angle, along, maxDistance, contacts, castBuffer);
            }
        }

        private bool StartsInside(int count, Vector2 start, Vector2 along, in QueryFilter filter, out RayHit2D hit)
        {
            hit = default;
            bool found = false;
            for (int index = 0; index < count && !found; index++)
            {
                Rigidbody2D owner = overlapBuffer[index].attachedRigidbody;
                BodyHandle body = HandleOf(owner);
                if (!Skipped(owner, body, filter))
                {
                    hit = new RayHit2D(body, ColliderIndexOf(body, owner, overlapBuffer[index]), start.ToNumerics(), (-along).ToNumerics(), 0f);
                    found = true;
                }
            }

            Array.Clear(overlapBuffer, 0, count);
            return found;
        }

        private bool Nearest(int count, Vector2 start, Vector2 along, in QueryFilter filter, out RayHit2D hit)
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
                RaycastHit2D found = castBuffer[best];
                BodyHandle body = HandleOf(found.rigidbody);
                int colliderIndex = ColliderIndexOf(body, found.rigidbody, found.collider);
                hit = found.distance > 0f
                    ? new RayHit2D(body, colliderIndex, found.point.ToNumerics(), found.normal.ToNumerics(), found.distance)
                    : new RayHit2D(body, colliderIndex, start.ToNumerics(), (-along).ToNumerics(), 0f);
            }

            Array.Clear(castBuffer, 0, count);
            return best >= 0;
        }

        private void SaveContacts(List<Contact2DEntry> into)
        {
            into.Clear();
            foreach (KeyValuePair<int, Rigidbody2D> pair in bodies)
            {
                if (pair.Value == null || disabled.ContainsKey(pair.Value))
                {
                    continue;
                }

                int count = ReadContacts(pair.Value);
                for (int index = 0; index < count; index++)
                {
                    ContactPoint2D contact = contactBuffer[index];
                    into.Add(new Contact2DEntry(pair.Key, contact.collider, contact.point, contact.normal, -contact.separation));
                }

                Array.Clear(contactBuffer, 0, count);
            }
        }

        private int ReadContacts(Rigidbody2D rigidbody)
        {
            int count;
            while ((count = rigidbody.GetContacts(contactBuffer)) == contactBuffer.Length)
            {
                contactBuffer = new ContactPoint2D[contactBuffer.Length * 2];
            }

            return count;
        }

        private bool Accepts(Collider2D far, BodyHandle other, in QueryFilter filter)
        {
            if (far == null || far.isTrigger || (filter.LayerMask & (1 << far.gameObject.layer)) == 0)
            {
                return false;
            }

            BodyHandle farBody = HandleOf(far.attachedRigidbody);
            return farBody.Equals(other) && !Skipped(far.attachedRigidbody, farBody, filter);
        }

        private static bool Excluded(BodyHandle body, in QueryFilter filter) => filter.ExcludeBody.IsValid && body.Equals(filter.ExcludeBody);

        private bool Skipped(Rigidbody2D owner, BodyHandle body, in QueryFilter filter) => (owner != null && disabled.ContainsKey(owner)) || Excluded(body, filter);

        private static ContactFilter2D ContactsOf(in QueryFilter filter)
        {
            var contacts = new ContactFilter2D { useTriggers = filter.IncludeTriggers };
            contacts.SetLayerMask(filter.LayerMask);
            return contacts;
        }

        private static Vector2 CapsuleSize(in BodyShape2D shape) => new Vector2(shape.Radius * 2f, (shape.HalfHeight + shape.Radius) * 2f);

        private static void CheckQueryShape(in BodyShape2D shape)
        {
            if (shape.Kind != ShapeKind2D.Box && shape.Kind != ShapeKind2D.Circle && shape.Kind != ShapeKind2D.Capsule)
            {
                throw new ArgumentException($"a {shape.Kind} cannot be a query shape; use a box, a circle or a capsule", nameof(shape));
            }
        }

        private static float ToDegrees(float radians) => radians * Mathf.Rad2Deg;

        private static float ToRadians(float degrees) => degrees * Mathf.Deg2Rad;

        private static Rigidbody2DSnapshot Expect(PhysicsSnapshot snapshot) =>
            snapshot as Rigidbody2DSnapshot ?? throw new ArgumentException("the snapshot was not created by this backend", nameof(snapshot));

        private int ColliderIndexOf(BodyHandle body, Rigidbody2D owner, Collider2D collider)
        {
            if (!body.IsValid || owner == null)
            {
                return -1;
            }

            if (!colliderSources.TryGetValue(owner, out List<Collider2D> sources))
            {
                sources = new List<Collider2D>();
                try
                {
                    if (!BodyDescriptions.TryDescribe2D(owner.gameObject, out _, sources))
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

        private BodyHandle HandleOf(Rigidbody2D rigidbody) =>
            rigidbody != null && handles.TryGetValue(rigidbody, out int handle) ? new BodyHandle(handle) : default;

        private Rigidbody2D Require(BodyHandle body)
        {
            if (!bodies.TryGetValue(body.Value, out Rigidbody2D rigidbody) || rigidbody == null)
            {
                throw new ArgumentException($"body {body.Value} is not in this world", nameof(body));
            }

            return rigidbody;
        }

        private sealed class Rigidbody2DSnapshot : PhysicsSnapshot
        {
            public readonly List<Rigidbody2DEntry> Entries = new List<Rigidbody2DEntry>();

            public readonly List<Contact2DEntry> Contacts = new List<Contact2DEntry>();
        }

        private readonly struct Contact2DEntry
        {
            public Contact2DEntry(int body, Collider2D far, Vector2 point, Vector2 normal, float depth)
            {
                Body = body;
                Far = far;
                Point = point;
                Normal = normal;
                Depth = depth;
            }

            public int Body { get; }

            public Collider2D Far { get; }

            public Vector2 Point { get; }

            public Vector2 Normal { get; }

            public float Depth { get; }
        }

        private readonly struct Rigidbody2DEntry
        {
            public Rigidbody2DEntry(Rigidbody2D rigidbody)
            {
                Rigidbody = rigidbody;
                Position = rigidbody.position;
                Rotation = rigidbody.rotation;
                Velocity = rigidbody.linearVelocity;
                AngularVelocity = rigidbody.angularVelocity;
                Sleeping = rigidbody.IsSleeping();
                Enabled = true;
            }

            public Rigidbody2DEntry(Rigidbody2D rigidbody, in DisabledBody2D held)
            {
                Rigidbody = rigidbody;
                Position = held.Position;
                Rotation = held.Rotation;
                Velocity = held.Velocity;
                AngularVelocity = held.AngularVelocity;
                Sleeping = false;
                Enabled = false;
            }

            public Rigidbody2D Rigidbody { get; }

            public Vector2 Position { get; }

            public float Rotation { get; }

            public Vector2 Velocity { get; }

            public float AngularVelocity { get; }

            public bool Sleeping { get; }

            public bool Enabled { get; }
        }

        internal readonly struct DisabledBody2D
        {
            public DisabledBody2D(Vector2 position, float rotation, Vector2 velocity, float angularVelocity)
            {
                Position = position;
                Rotation = rotation;
                Velocity = velocity;
                AngularVelocity = angularVelocity;
            }

            public Vector2 Position { get; }

            public float Rotation { get; }

            public Vector2 Velocity { get; }

            public float AngularVelocity { get; }
        }

        private readonly struct QueryPose2D
        {
            public QueryPose2D(Vector2 position, float rotation, bool sleeping)
            {
                Position = position;
                Rotation = rotation;
                Sleeping = sleeping;
            }

            public Vector2 Position { get; }

            public float Rotation { get; }

            public bool Sleeping { get; }
        }
    }
}
