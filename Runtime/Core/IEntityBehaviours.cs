using System.Collections.Generic;

namespace Fomoxa.Networking
{
    internal interface IEntityBehaviours
    {
        IReadOnlyList<EntityBehaviour> EntityBehaviours { get; }
    }

    internal static class EntityBehaviourLists
    {
        internal static IReadOnlyList<EntityBehaviour> EntityBehaviourList(this INetworkEntity entity) => ((IEntityBehaviours)entity).EntityBehaviours;
    }
}
