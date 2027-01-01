using System;
using System.Numerics;

namespace Fomoxa.Networking.Simulation
{
    internal sealed class BodyRewindTarget : IRewindTarget
    {
        private readonly PhysicsBody body;

        public BodyRewindTarget(PhysicsBody body)
        {
            if (!body.IsValid)
            {
                throw new ArgumentException("the body is not in a world", nameof(body));
            }

            this.body = body;
        }

        public PhysicsBody Body => body;

        public void ReadPose(out Vector3 position, out Quaternion rotation)
        {
            BodyState state = body.World.GetBody(body.Handle);
            position = state.Position;
            rotation = state.Rotation;
        }

        public void SetQueryPose(Vector3 position, Quaternion rotation) => body.World.SetQueryPose(body.Handle, position, rotation);

        public void ClearQueryPose() => body.World.ClearQueryPose(body.Handle);
    }
}
