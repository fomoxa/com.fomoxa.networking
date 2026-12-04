using System.Collections.Generic;

namespace Fomoxa.Networking.Simulation
{
    internal sealed class BodyRewindTargets
    {
        private readonly List<IRewindTarget> targets = new List<IRewindTarget>();

        public void CollectInto(List<IRewindTarget> into, IReadOnlyList<PhysicsBody> bodies, IReadOnlyList<PhysicsBody2D> bodies2D)
        {
            if (!Matches(bodies, bodies2D))
            {
                Rebuild(bodies, bodies2D);
            }

            into.AddRange(targets);
        }

        private void Rebuild(IReadOnlyList<PhysicsBody> bodies, IReadOnlyList<PhysicsBody2D> bodies2D)
        {
            targets.Clear();
            foreach (PhysicsBody body in bodies)
            {
                if (body.IsValid)
                {
                    targets.Add(new BodyRewindTarget(body));
                }
            }

            foreach (PhysicsBody2D body in bodies2D)
            {
                if (body.IsValid)
                {
                    targets.Add(new BodyRewindTarget2D(body));
                }
            }
        }

        private bool Matches(IReadOnlyList<PhysicsBody> bodies, IReadOnlyList<PhysicsBody2D> bodies2D)
        {
            if (targets.Count != bodies.Count + bodies2D.Count)
            {
                return false;
            }

            for (int index = 0; index < bodies.Count; index++)
            {
                PhysicsBody body = bodies[index];
                if (!(targets[index] is BodyRewindTarget target) || target.Body.World != body.World || !target.Body.Handle.Equals(body.Handle) || !body.IsValid)
                {
                    return false;
                }
            }

            for (int index = 0; index < bodies2D.Count; index++)
            {
                PhysicsBody2D body = bodies2D[index];
                if (!(targets[bodies.Count + index] is BodyRewindTarget2D target) || target.Body.World != body.World || !target.Body.Handle.Equals(body.Handle) || !body.IsValid)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
