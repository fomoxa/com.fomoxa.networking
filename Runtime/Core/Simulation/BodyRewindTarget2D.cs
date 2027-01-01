using System;
using System.Numerics;

namespace Fomoxa.Networking.Simulation
{
    internal sealed class BodyRewindTarget2D : IRewindTarget
    {
        private readonly PhysicsBody2D body;

        public BodyRewindTarget2D(PhysicsBody2D body)
        {
            if (!body.IsValid)
            {
                throw new ArgumentException("the body is not in a world", nameof(body));
            }

            this.body = body;
        }

        public PhysicsBody2D Body => body;

        public void ReadPose(out Vector3 position, out Quaternion rotation)
        {
            BodyState2D state = body.World.GetBody(body.Handle);
            position = new Vector3(state.Position, 0f);
            rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, state.Rotation);
        }

        public void SetQueryPose(Vector3 position, Quaternion rotation) =>
            body.World.SetQueryPose(body.Handle, new Vector2(position.X, position.Y), AngleOf(rotation));

        public void ClearQueryPose() => body.World.ClearQueryPose(body.Handle);

        private static float AngleOf(Quaternion rotation) => 2f * MathF.Atan2(rotation.Z, rotation.W);
    }
}
