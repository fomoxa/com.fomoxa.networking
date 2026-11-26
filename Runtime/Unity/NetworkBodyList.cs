using System;
using System.Collections;
using System.Collections.Generic;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Unity
{
    internal sealed class NetworkBodyList : IReadOnlyList<NetworkBody>
    {
        private IReadOnlyList<PhysicsBody> source = Array.Empty<PhysicsBody>();

        public int Count => source.Count;

        public NetworkBody this[int index] => new NetworkBody(source[index]);

        public NetworkBodyList Over(IReadOnlyList<PhysicsBody> bodies)
        {
            source = bodies ?? Array.Empty<PhysicsBody>();
            return this;
        }

        public IEnumerator<NetworkBody> GetEnumerator()
        {
            for (int index = 0; index < source.Count; index++)
            {
                yield return new NetworkBody(source[index]);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    internal sealed class NetworkBody2DList : IReadOnlyList<NetworkBody2D>
    {
        private IReadOnlyList<PhysicsBody2D> source = Array.Empty<PhysicsBody2D>();

        public int Count => source.Count;

        public NetworkBody2D this[int index] => new NetworkBody2D(source[index]);

        public NetworkBody2DList Over(IReadOnlyList<PhysicsBody2D> bodies)
        {
            source = bodies ?? Array.Empty<PhysicsBody2D>();
            return this;
        }

        public IEnumerator<NetworkBody2D> GetEnumerator()
        {
            for (int index = 0; index < source.Count; index++)
            {
                yield return new NetworkBody2D(source[index]);
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
