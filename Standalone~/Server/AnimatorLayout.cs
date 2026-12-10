using System;
using System.Collections.Generic;

namespace Fomoxa.Networking
{
    public sealed class AnimatorLayout
    {
        private readonly List<(string Name, AnimatorParameterKind Kind)> parameters = new List<(string Name, AnimatorParameterKind Kind)>();
        private int layerCount = 1;

        public int LayerCount
        {
            get => layerCount;
            set => layerCount = value >= 1 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "an Animator has at least its base layer");
        }

        internal IReadOnlyList<(string Name, AnimatorParameterKind Kind)> Parameters => parameters;

        public void AddFloat(string name) => Add(name, AnimatorParameterKind.Float);

        public void AddInteger(string name) => Add(name, AnimatorParameterKind.Integer);

        public void AddBool(string name) => Add(name, AnimatorParameterKind.Bool);

        public void AddTrigger(string name) => Add(name, AnimatorParameterKind.Trigger);

        private void Add(string name, AnimatorParameterKind kind)
        {
            if (string.IsNullOrEmpty(name))
            {
                throw new ArgumentException("an Animator parameter needs a name", nameof(name));
            }

            foreach ((string Name, AnimatorParameterKind Kind) parameter in parameters)
            {
                if (parameter.Name == name)
                {
                    throw new ArgumentException($"the layout already has a parameter named {name}", nameof(name));
                }
            }

            parameters.Add((name, kind));
        }
    }
}
