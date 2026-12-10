using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    public sealed class NetworkCollision2D : NetworkBehaviour
    {
        private readonly ContactWatch watch;

        public NetworkCollision2D()
        {
            watch = new ContactWatch(this, true, false, contact => OnContactEnter?.Invoke(contact), contact => OnContactExit?.Invoke(contact));
        }

        public event Action<NetworkContact> OnContactEnter;

        public event Action<NetworkContact> OnContactExit;

        public int GetContactPoints(in NetworkContact other, List<ContactPointInfo2D> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            PhysicsBody2D own = watch.Body2D;
            if (!own.IsValid)
            {
                into.Clear();
                return 0;
            }

            return own.World.GetContactPoints(own.Handle, other.Body, QueryFilter.All, into);
        }

        public override void OnStartServer() => watch.Join();

        public override void OnStopServer() => watch.Leave();
    }
}
