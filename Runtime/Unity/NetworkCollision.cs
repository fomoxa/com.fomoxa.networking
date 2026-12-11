using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkCollision : NetworkBehaviour, IContactSource<Collider>
    {
        [SerializeField] private float additionalSize = -1f;

        private readonly List<Collider> colliders = new List<Collider>();
        private readonly ContactBodies<Collider> bodies = new ContactBodies<Collider>(ContactBodies.Of3D);
        private readonly ContactSet<Collider> contacts = new ContactSet<Collider>();
        private PhysicsScene joined;
        private bool joinedAny;
        private ContactTracker<Collider> joinedTracker;
        private ContactTracker<Collider> attachedTracker;
        private IContactQuery attachedQuery;
        private bool live;

        public event Action<Collider> OnEnter;

        public event Action<Collider> OnExit;

        public event Action<NetworkContact> OnContactEnter;

        public event Action<NetworkContact> OnContactExit;

        public IReadOnlyCollection<Collider> Touching => contacts.Published;

        public bool IsAttached => attachedQuery != null;

        public float AdditionalSize
        {
            get => additionalSize >= 0f ? additionalSize : Physics.defaultContactOffset * 2f;
            set => additionalSize = Mathf.Max(0f, value);
        }

        public bool Attach(ContactTracker<Collider> tracker, IContactQuery query)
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

        public void Detach(IContactQuery query)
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

        public int GetContactPoints(in NetworkContact other, List<ContactPointInfo> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            PhysicsBody own = ContactBodies.OwnBody(NetworkObject, this);
            if (!own.IsValid)
            {
                into.Clear();
                return 0;
            }

            return own.World.GetContactPoints(own.Handle, other.Body, QueryFilter.All, into);
        }

        public int GetContactPoints(Collider other, List<NetworkContactPoint> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            if (other == null || attachedQuery == null)
            {
                return 0;
            }

            foreach (Collider own in colliders)
            {
                if (own != null && own.enabled && !own.isTrigger)
                {
                    attachedQuery.CollectContactPoints(own, other, into);
                }
            }

            return into.Count;
        }

        ContactSet<Collider> IContactSource<Collider>.Contacts => contacts;

        bool IContactSource<Collider>.MovedWorld => attachedQuery == null && gameObject.scene.GetPhysicsScene() != joined;

        void IContactSource<Collider>.Collect(HashSet<Collider> into)
        {
            if (attachedQuery != null)
            {
                ContactQueries.Collect(colliders, false, attachedQuery, into);
            }
            else
            {
                ContactQueries.Collect(colliders, false, AdditionalSize, into);
            }
        }

        void IContactSource<Collider>.Rejoin()
        {
            Leave();
            Join();
        }

        void IContactSource<Collider>.RaiseEnter(Collider other)
        {
            Raise(OnEnter, other);
            if (bodies.TryEnter(NetworkObject, other, out NetworkContact contact))
            {
                Raise(OnContactEnter, contact);
            }
        }

        void IContactSource<Collider>.RaiseExit(Collider other)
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

        private void OnCollisionEnter(Collision collision)
        {
            if (attachedQuery == null && !PhysicsStepOwners.Worlds.Owns(gameObject.scene.GetPhysicsScene()))
            {
                contacts.PassEnter(this, collision.collider);
            }
        }

        private void OnCollisionExit(Collision collision)
        {
            if (attachedQuery == null && !PhysicsStepOwners.Worlds.Owns(gameObject.scene.GetPhysicsScene()))
            {
                contacts.PassExit(this, collision.collider);
            }
        }

        private void Rehome(ContactTracker<Collider> tracker, IContactQuery query)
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

            joined = gameObject.scene.GetPhysicsScene();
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
