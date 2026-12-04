using Fomoxa.Networking;
using UnityEngine;

namespace Fomoxa.Unity
{
    [Icon(FomoxaIcon.Path)]
    public abstract class ObserverRule : ScriptableObject, IObserverRule
    {
        bool IObserverRule.RebuildsOnFirstAnchor => this != null && RebuildsOnFirstAnchor;

        internal virtual bool RebuildsOnFirstAnchor => false;

        bool IObserverRule.RebuildsPeriodically => this != null && RebuildsPeriodically;

        public virtual bool RebuildsPeriodically => true;

        public abstract bool Observes(NetworkObject networkObject, ulong peerId);

        bool IObserverRule.Observes(ObserverContext context, INetworkEntity entity, ulong peerId) =>
            this == null || ObservesEntity(context, entity, peerId);

        internal virtual bool ObservesEntity(ObserverContext context, INetworkEntity entity, ulong peerId) =>
            Observes((NetworkObject)entity, peerId);
    }
}
