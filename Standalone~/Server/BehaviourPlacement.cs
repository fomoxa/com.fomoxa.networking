using System;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    public static class BehaviourPlacement
    {
        public static T OnBody<T>(this T behaviour, ChildBody body)
            where T : NetworkBehaviour
        {
            if (behaviour == null)
            {
                throw new ArgumentNullException(nameof(behaviour));
            }

            if (behaviour.NetworkObject != null)
            {
                throw new InvalidOperationException($"a {behaviour.GetType().Name} is placed on a body before it belongs to an object");
            }

            behaviour.Site = new BehaviourSite(body);
            return behaviour;
        }
    }
}
