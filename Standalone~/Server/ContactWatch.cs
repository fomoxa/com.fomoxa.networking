using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    internal sealed class ContactWatch : IContactSource<NetworkContact>
    {
        private readonly NetworkBehaviour behaviour;
        private readonly bool is2D;
        private readonly bool triggers;
        private readonly Action<NetworkContact> enter;
        private readonly Action<NetworkContact> exit;
        private readonly ContactSet<NetworkContact> contacts = new ContactSet<NetworkContact>();
        private readonly List<BodyHandle> touched = new List<BodyHandle>();
        private ContactTracker<NetworkContact> joined;
        private IPhysicsSimulation joinedWorld;

        public ContactWatch(NetworkBehaviour behaviour, bool is2D, bool triggers, Action<NetworkContact> enter, Action<NetworkContact> exit)
        {
            this.behaviour = behaviour;
            this.is2D = is2D;
            this.triggers = triggers;
            this.enter = enter;
            this.exit = exit;
        }

        ContactSet<NetworkContact> IContactSource<NetworkContact>.Contacts => contacts;

        bool IContactSource<NetworkContact>.MovedWorld => !ReferenceEquals(CurrentWorld(out _), joinedWorld);

        public PhysicsBody Body => Entity?.SiteBody(behaviour.Site) ?? default;

        public PhysicsBody2D Body2D => Entity?.SiteBody2D(behaviour.Site) ?? default;

        private StandaloneEntity Entity => behaviour.NetworkObject?.Entity;

        private IPhysicsScenes Scenes => behaviour.NetworkObject?.Manager.Physics;

        public void Join()
        {
            IPhysicsScenes scenes = Scenes;
            IPhysicsSimulation world = CurrentWorld(out _);
            if (scenes == null || world == null)
            {
                return;
            }

            joinedWorld = world;
            joined = scenes.TrackerOf(world) as ContactTracker<NetworkContact>;
            if (joined == null)
            {
                joined = new ContactTracker<NetworkContact>();
                scenes.SetContactTracker(world, joined);
            }

            joined.Add(this);
        }

        public void Leave()
        {
            joined?.Remove(this);
            joined = null;
            joinedWorld = null;
            contacts.Clear();
        }

        void IContactSource<NetworkContact>.Collect(HashSet<NetworkContact> into)
        {
            IPhysicsScenes scenes = Scenes;
            IPhysicsSimulation world = CurrentWorld(out BodyHandle body);
            if (scenes == null || world == null)
            {
                return;
            }

            StandaloneEntity entity = Entity;
            if (is2D)
            {
                IReadOnlyList<ColliderDesc2D> colliders = entity.SiteColliders2D(behaviour.Site);
                for (int collider = 0; collider < colliders.Count; collider++)
                {
                    if (colliders[collider].IsTrigger == triggers)
                    {
                        CollectTouching(scenes, world, body, collider, into);
                    }
                }
            }
            else
            {
                IReadOnlyList<ColliderDesc> colliders = entity.SiteColliders(behaviour.Site);
                for (int collider = 0; collider < colliders.Count; collider++)
                {
                    if (colliders[collider].IsTrigger == triggers)
                    {
                        CollectTouching(scenes, world, body, collider, into);
                    }
                }
            }
        }

        void IContactSource<NetworkContact>.Rejoin()
        {
            joined?.Remove(this);
            joined = null;
            joinedWorld = null;
            Join();
        }

        void IContactSource<NetworkContact>.RaiseEnter(NetworkContact other) => Raise(enter, other);

        void IContactSource<NetworkContact>.RaiseExit(NetworkContact other) => Raise(exit, other);

        private void CollectTouching(IPhysicsScenes scenes, IPhysicsSimulation world, BodyHandle body, int collider, HashSet<NetworkContact> into)
        {
            touched.Clear();
            scenes.CollectTouching(world, body, collider, touched);
            foreach (BodyHandle other in touched)
            {
                into.Add(new NetworkContact(other, scenes.EntityOf(world, other) as NetworkObject));
            }

            touched.Clear();
        }

        private IPhysicsSimulation CurrentWorld(out BodyHandle body)
        {
            if (is2D)
            {
                PhysicsBody2D body2D = Body2D;
                body = body2D.Handle;
                return body2D.IsValid ? body2D.World : null;
            }

            PhysicsBody body3D = Body;
            body = body3D.Handle;
            return body3D.IsValid ? body3D.World : null;
        }

        private void Raise(Action<NetworkContact> handler, NetworkContact other)
        {
            try
            {
                handler(other);
            }
            catch (Exception exception)
            {
                behaviour.NetworkObject?.Manager.Log.Exception(exception);
            }
        }
    }
}
