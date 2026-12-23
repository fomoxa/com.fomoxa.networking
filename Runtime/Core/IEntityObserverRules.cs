using System.Collections.Generic;

namespace Fomoxa.Networking
{
    internal interface IEntityObserverRules
    {
        IReadOnlyList<IObserverRule> ObserverRules { get; }
    }
}
