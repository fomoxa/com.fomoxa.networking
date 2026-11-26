using System;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    public readonly struct NetworkBody2D
    {
        private static readonly List<ContactPointInfo2D> CorePoints = new List<ContactPointInfo2D>();

        private readonly PhysicsBody2D core;

        public NetworkBody2D(PhysicsBody2D core)
        {
            this.core = core;
        }

        public PhysicsBody2D Core => core;

        public BodyHandle Handle => core.Handle;

        public bool IsValid => core.IsValid;

        public Vector2 Position
        {
            get => core.Position.ToUnity();
            set => core.Position = value.ToNumerics();
        }

        public float Rotation
        {
            get => core.Rotation;
            set => core.Rotation = value;
        }

        public Vector2 Velocity
        {
            get => core.Velocity.ToUnity();
            set => core.Velocity = value.ToNumerics();
        }

        public float AngularVelocity
        {
            get => core.AngularVelocity;
            set => core.AngularVelocity = value;
        }

        public float Mass => core.Mass;

        public bool IsKinematic => core.IsKinematic;

        public NetworkBodyState2D State
        {
            get => NetworkBodyState2D.From(core.State);
            set => core.State = value.ToCore();
        }

        public void AddForce(Vector2 force) => core.AddForce(force.ToNumerics());

        public void AddImpulse(Vector2 impulse) => core.AddImpulse(impulse.ToNumerics());

        public void AddTorque(float torque) => core.AddTorque(torque);

        public void AddTorqueImpulse(float torqueImpulse) => core.AddTorqueImpulse(torqueImpulse);

        public void AddForceAtPoint(Vector2 force, Vector2 point) => core.AddForceAtPoint(force.ToNumerics(), point.ToNumerics());

        public void AddImpulseAtPoint(Vector2 impulse, Vector2 point) => core.AddImpulseAtPoint(impulse.ToNumerics(), point.ToNumerics());

        public int GetContactPoints(BodyHandle other, List<NetworkContactPoint2D> into) => GetContactPoints(other, QueryFilter.All, into);

        public int GetContactPoints(BodyHandle other, in QueryFilter filter, List<NetworkContactPoint2D> into)
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            into.Clear();
            core.GetContactPoints(other, filter, CorePoints);
            foreach (ContactPointInfo2D point in CorePoints)
            {
                into.Add(new NetworkContactPoint2D(point.Point.ToUnity(), point.Normal.ToUnity(), point.Depth));
            }

            CorePoints.Clear();
            return into.Count;
        }
    }

    public struct NetworkBodyState2D
    {
        public Vector2 Position;
        public float Rotation;
        public Vector2 Velocity;
        public float AngularVelocity;

        internal static NetworkBodyState2D From(in BodyState2D state) => new NetworkBodyState2D
        {
            Position = state.Position.ToUnity(),
            Rotation = state.Rotation,
            Velocity = state.Velocity.ToUnity(),
            AngularVelocity = state.AngularVelocity,
        };

        internal BodyState2D ToCore() => new BodyState2D
        {
            Position = Position.ToNumerics(),
            Rotation = Rotation,
            Velocity = Velocity.ToNumerics(),
            AngularVelocity = AngularVelocity,
        };
    }
}
