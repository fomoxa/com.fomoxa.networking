using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkCollision2D : NetworkBehaviour, IContactSource<Collider2D>
    {
        private readonly List<Collider2D> colliders = new List<Collider2D>();
        private readonly ContactBodies<Collider2D> bodies = new ContactBodies<Collider2D>(ContactBodies.Of2D);
        private readonly ContactSet<Collider2D> contacts = new ContactSet<Collider2D>();
        private PhysicsScene2D joined;
        private bool joinedAny;
        private ContactTracker<Collider2D> joinedTracker;
        private ContactTracker<Collider2D> attachedTracker;
        private IContactQuery2D attachedQuery;
        private bool live;

        public event Action<Collider2D> OnEnter;

        public event Action<Collider2D> OnExit;

        public event Action<NetworkContact> OnContactEnter;

        public event Action<NetworkContact> OnContactExit;

        public IReadOnlyCollection<Collider2D> Touching => contacts.Published;

        public bool IsAttached => attachedQuery != null;

        public bool Attach(ContactTracker<Collider2D> tracker, IContactQuery2D query)
        {
            if (tracker == null)
            {
                throw new ArgumentNullException(nameof(tracker));
            }

            if (query == null)
            {
                throw new ArgumentNullException(nameof(query));
            }

            if (attachedQuery != null)
            {
                return false;
            }

            Rehome(tracker, query);
            return true;
        }

        public void Detach(IContactQuery2D query)
        {
            if (query == null)
            {
                throw new ArgumentNullException(nameof(query));
            }

            if (attachedQuery == query)
            {
                Rehome(null, null);
            }
        }

        public int GetContactPoints(in NetworkContact other, List<ContactPointInfo2D> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            PhysicsBody2D own = ContactBodies.OwnBody2D(NetworkObject, this);
            if (!own.IsValid)
            {
                into.Clear();
                return 0;
            }

            return own.World.GetContactPoints(own.Handle, other.Body, QueryFilter.All, into);
        }

        public int GetContactPoints(Collider2D other, List<NetworkContactPoint2D> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            if (other == null)
            {
                return 0;
            }

            foreach (Collider2D own in colliders)
            {
                if (own == null || !own.enabled || own.isTrigger)
                {
                    continue;
                }

                if (attachedQuery != null)
                {
                    attachedQuery.CollectContactPoints(own, other, into);
                }
                else
                {
                    ContactQueries.CollectContactPoints(own, other, into);
                }
            }

            return into.Count;
        }

        ContactSet<Collider2D> IContactSource<Collider2D>.Contacts => contacts;

        bool IContactSource<Collider2D>.MovedWorld => attachedQuery == null && gameObject.scene.GetPhysicsScene2D() != joined;

        void IContactSource<Collider2D>.Collect(HashSet<Collider2D> into)
        {
            if (attachedQuery != null)
            {
                ContactQueries.Collect(colliders, false, attachedQuery, into);
            }
            else
            {
                ContactQueries.Collect(colliders, false, into);
            }
        }

        void IContactSource<Collider2D>.Rejoin()
        {
            Leave();
            Join();
        }

        void IContactSource<Collider2D>.RaiseEnter(Collider2D other)
        {
            Raise(OnEnter, other);
            if (bodies.TryEnter(NetworkObject, other, out NetworkContact contact))
            {
                Raise(OnContactEnter, contact);
            }
        }

        void IContactSource<Collider2D>.RaiseExit(Collider2D other)
        {
            Raise(OnExit, other);
            if (bodies.TryExit(other, out NetworkContact contact))
            {
                Raise(OnContactExit, contact);
            }
        }

        private void OnEnable()
        {
            live = true;
            GetComponents(colliders);
            Join();
        }

        private void OnDisable()
        {
            live = false;
            Leave();
            contacts.Clear();
            bodies.Clear();
        }

        private void OnCollisionEnter2D(Collision2D collision)
        {
            if (attachedQuery == null && !PhysicsStepOwners.Worlds2D.Owns(gameObject.scene.GetPhysicsScene2D()))
            {
                contacts.PassEnter(this, collision.collider);
            }
        }

        private void OnCollisionExit2D(Collision2D collision)
        {
            if (attachedQuery == null && !PhysicsStepOwners.Worlds2D.Owns(gameObject.scene.GetPhysicsScene2D()))
            {
                contacts.PassExit(this, collision.collider);
            }
        }

        private void Rehome(ContactTracker<Collider2D> tracker, IContactQuery2D query)
        {
            Leave();
            contacts.Clear();
            bodies.Clear();
            attachedTracker = tracker;
            attachedQuery = query;
            if (live)
            {
                Join();
            }
        }

        private void Join()
        {
            joinedAny = true;
            if (attachedTracker != null)
            {
                joinedTracker = attachedTracker;
                joinedTracker.Add(this);
                return;
            }

            joined = gameObject.scene.GetPhysicsScene2D();
            ContactTrackers.Join(joined, this);
        }

        private void Leave()
        {
            if (!joinedAny)
            {
                return;
            }

            joinedAny = false;
            if (joinedTracker != null)
            {
                joinedTracker.Remove(this);
                joinedTracker = null;
            }
            else
            {
                ContactTrackers.Leave(joined, this);
            }
        }

        private static void Raise<T>(Action<T> handler, T other)
        {
            try
            {
                handler?.Invoke(other);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }
    }
}
