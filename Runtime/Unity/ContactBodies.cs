using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    internal sealed class ContactBodies<TCollider>
        where TCollider : Component
    {
        private readonly Func<NetworkPhysics, TCollider, NetworkContact> contactOf;
        private readonly Dictionary<TCollider, NetworkContact> entered = new Dictionary<TCollider, NetworkContact>();
        private readonly Dictionary<BodyHandle, int> touching = new Dictionary<BodyHandle, int>();

        public ContactBodies(Func<NetworkPhysics, TCollider, NetworkContact> contactOf)
        {
            this.contactOf = contactOf;
        }

        public bool TryEnter(NetworkObject site, TCollider other, out NetworkContact contact)
        {
            contact = default;
            NetworkPhysics physics = site != null ? site.PhysicsWorlds : null;
            if (physics == null || ReferenceEquals(other, null) || entered.ContainsKey(other))
            {
                return false;
            }

            contact = contactOf(physics, other);
            entered.Add(other, contact);
            touching.TryGetValue(contact.Body, out int count);
            touching[contact.Body] = count + 1;
            return count == 0;
        }

        public bool TryExit(TCollider other, out NetworkContact contact)
        {
            if (ReferenceEquals(other, null) || !entered.TryGetValue(other, out contact))
            {
                contact = default;
                return false;
            }

            entered.Remove(other);
            int count = touching[contact.Body] - 1;
            if (count > 0)
            {
                touching[contact.Body] = count;
                return false;
            }

            touching.Remove(contact.Body);
            return true;
        }

        public void Clear()
        {
            entered.Clear();
            touching.Clear();
        }
    }

    internal static class ContactBodies
    {
        public static readonly Func<NetworkPhysics, Collider, NetworkContact> Of3D = ContactOf;

        public static readonly Func<NetworkPhysics, Collider2D, NetworkContact> Of2D = ContactOf;

        public static PhysicsBody OwnBody(NetworkObject site, Component component)
        {
            NetworkPhysics physics = site != null ? site.PhysicsWorlds : null;
            Rigidbody rigidbody = physics != null && component.TryGetComponent(out Collider collider) ? collider.attachedRigidbody : null;
            return rigidbody != null ? physics.BodyOf(rigidbody.transform) : default;
        }

        public static PhysicsBody2D OwnBody2D(NetworkObject site, Component component)
        {
            NetworkPhysics physics = site != null ? site.PhysicsWorlds : null;
            Rigidbody2D rigidbody = physics != null && component.TryGetComponent(out Collider2D collider) ? collider.attachedRigidbody : null;
            return rigidbody != null ? physics.Body2DOf(rigidbody.transform) : default;
        }

        private static NetworkContact ContactOf(NetworkPhysics physics, Collider collider)
        {
            Transform part = collider != null ? PartOf(collider, collider.attachedRigidbody) : null;
            PhysicsBody body = part != null ? physics.BodyOf(part) : default;
            return body.IsValid ? new NetworkContact(body.Handle, part.GetComponentInParent<NetworkObject>(true)) : default;
        }

        private static NetworkContact ContactOf(NetworkPhysics physics, Collider2D collider)
        {
            Transform part = collider != null ? PartOf(collider, collider.attachedRigidbody) : null;
            PhysicsBody2D body = part != null ? physics.Body2DOf(part) : default;
            return body.IsValid ? new NetworkContact(body.Handle, part.GetComponentInParent<NetworkObject>(true)) : default;
        }

        private static Transform PartOf(Component collider, Component rigidbody)
        {
            if (rigidbody != null)
            {
                return rigidbody.transform;
            }

            NetworkObject owner = collider.GetComponentInParent<NetworkObject>(true);
            return owner != null ? owner.transform : null;
        }
    }
}
