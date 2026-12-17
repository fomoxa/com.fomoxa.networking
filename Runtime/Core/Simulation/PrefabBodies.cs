using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Fomoxa.Networking.Simulation
{
    public sealed class PrefabBodies
    {
        public PrefabBodies(BodyDesc2D? body2D = null, BodyDesc? body = null, IEnumerable<BodyDesc2D> childBodies2D = null, IEnumerable<BodyDesc> childBodies = null)
        {
            Body2D = body2D;
            Body = body;
            ChildBodies2D = Copy(childBodies2D);
            ChildBodies = Copy(childBodies);
        }

        internal static PrefabBodies None { get; } = new PrefabBodies();

        public BodyDesc2D? Body2D { get; }

        public BodyDesc? Body { get; }

        public IReadOnlyList<BodyDesc2D> ChildBodies2D { get; }

        public IReadOnlyList<BodyDesc> ChildBodies { get; }

        private static IReadOnlyList<T> Copy<T>(IEnumerable<T> source) =>
            source == null ? Array.Empty<T>() : (IReadOnlyList<T>)new ReadOnlyCollection<T>(new List<T>(source));
    }
}
