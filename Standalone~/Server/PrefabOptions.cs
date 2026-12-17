using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    public sealed class PrefabOptions
    {
        public PrefabBodies Bodies { get; set; }

        public bool Pooled { get; set; }

        public int WarmupCount { get; set; }

        public bool DespawnWithOwner { get; set; } = true;

        public NetworkVisibility Visibility { get; set; } = NetworkVisibility.Rule;

        public bool LagCompensated { get; set; }
    }
}
