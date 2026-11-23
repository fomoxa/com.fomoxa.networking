using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public abstract partial class FieldUnitBehaviour : NetworkBehaviour
    {
        public readonly List<string> Changes = new List<string>();

        [NetworkState(OnChanged = nameof(OnHealthChanged))]
        private uint health;

        public uint Health
        {
            get => health;
            set => health = value;
        }

        private void OnHealthChanged(uint previous, uint current) => Changes.Add($"health {previous}->{current}");
    }
}
