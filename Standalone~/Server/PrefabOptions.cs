using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    public sealed class PrefabOptions
    {
        public BodyDesc2D? Body2D { get; set; }

        public BodyDesc? Body { get; set; }

        public bool Pooled { get; set; }

        public int WarmupCount { get; set; }

        public bool DespawnWithOwner { get; set; } = true;

        public NetworkVisibility Visibility { get; set; } = NetworkVisibility.Rule;

        public bool LagCompensated { get; set; }
    }
}
