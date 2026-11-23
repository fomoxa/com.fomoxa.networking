using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class FieldStateBehaviour : NetworkBehaviour
    {
        public readonly List<string> Changes = new List<string>();

        [NetworkState(OnChanged = nameof(OnHealthChanged))]
        public uint Health;

        [NetworkState]
        public string Title = string.Empty;

        [NetworkState(OnChanged = nameof(OnBadgeChanged))]
        public GeneratedNotice Badge = new GeneratedNotice();

        public uint HealthAtStartClient { get; private set; } = uint.MaxValue;

        public override void OnStartClient()
        {
            HealthAtStartClient = Health;
        }

        private void OnHealthChanged(uint previous, uint current) => Changes.Add($"health {previous}->{current} field {Health} title {Title}");

        private void OnBadgeChanged(GeneratedNotice previous, GeneratedNotice current) => Changes.Add($"badge {previous.Value}->{current.Value}");
    }
}
