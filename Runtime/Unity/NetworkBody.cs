using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    public readonly struct NetworkBody
    {
        private static readonly List<ContactPointInfo> CorePoints = new List<ContactPointInfo>();

        private readonly PhysicsBody core;

        public NetworkBody(PhysicsBody core)
        {
            this.core = core;
        }

        public PhysicsBody Core => core;

        public BodyHandle Handle => core.Handle;

        public bool IsValid => core.IsValid;

        public Vector3 Position
        {
            get => core.Position.ToUnity();
            set => core.Position = value.ToNumerics();
        }

        public Quaternion Rotation
        {
            get => core.Rotation.ToUnity();
            set => core.Rotation = value.ToNumerics();
        }

        public Vector3 Velocity
        {
            get => core.Velocity.ToUnity();
            set => core.Velocity = value.ToNumerics();
        }

        public Vector3 AngularVelocity
        {
            get => core.AngularVelocity.ToUnity();
            set => core.AngularVelocity = value.ToNumerics();
        }

        public float Mass => core.Mass;

        public bool IsKinematic => core.IsKinematic;

        public NetworkBodyState State
        {
            get => NetworkBodyState.From(core.State);
            set => core.State = value.ToCore();
        }

        public void AddForce(Vector3 force) => core.AddForce(force.ToNumerics());

        public void AddImpulse(Vector3 impulse) => core.AddImpulse(impulse.ToNumerics());

        public void AddTorque(Vector3 torque) => core.AddTorque(torque.ToNumerics());

        public void AddTorqueImpulse(Vector3 torqueImpulse) => core.AddTorqueImpulse(torqueImpulse.ToNumerics());

        public void AddForceAtPoint(Vector3 force, Vector3 point) => core.AddForceAtPoint(force.ToNumerics(), point.ToNumerics());

        public void AddImpulseAtPoint(Vector3 impulse, Vector3 point) => core.AddImpulseAtPoint(impulse.ToNumerics(), point.ToNumerics());

        public int GetContactPoints(BodyHandle other, List<NetworkContactPoint> into) => GetContactPoints(other, QueryFilter.All, into);

        public int GetContactPoints(BodyHandle other, in QueryFilter filter, List<NetworkContactPoint> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            core.GetContactPoints(other, filter, CorePoints);
            foreach (ContactPointInfo point in CorePoints)
            {
                into.Add(new NetworkContactPoint(point.Point.ToUnity(), point.Normal.ToUnity(), point.Depth));
            }

            CorePoints.Clear();
            return into.Count;
        }
    }

    public struct NetworkBodyState
    {
        public Vector3 Position;
        public Quaternion Rotation;
        public Vector3 Velocity;
        public Vector3 AngularVelocity;

        internal static NetworkBodyState From(in BodyState state) => new NetworkBodyState
        {
            Position = state.Position.ToUnity(),
            Rotation = state.Rotation.ToUnity(),
            Velocity = state.Velocity.ToUnity(),
            AngularVelocity = state.AngularVelocity.ToUnity(),
        };

        internal BodyState ToCore() => new BodyState
        {
            Position = Position.ToNumerics(),
            Rotation = Rotation.ToNumerics(),
            Velocity = Velocity.ToNumerics(),
            AngularVelocity = AngularVelocity.ToNumerics(),
        };
    }
}
