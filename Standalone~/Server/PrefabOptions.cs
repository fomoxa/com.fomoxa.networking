using System;
using System.Collections.Generic;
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

        public IReadOnlyList<IObserverRule> ObserverRules { get; set; } = Array.Empty<IObserverRule>();

        public bool LagCompensated { get; set; }

        public bool AllowPredictedSpawn { get; set; }

        public bool AllowTakeOwnership { get; set; }
    }
}
