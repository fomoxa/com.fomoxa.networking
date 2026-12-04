using System.Collections.Generic;

namespace Fomoxa.Networking
{
    public interface IRewindTargets
    {
        bool LagCompensated { get; }

        void CollectRewindTargets(List<IRewindTarget> targets);
    }
}
