using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Standalone;

namespace Fomoxa.Networking
{
    public abstract class NetworkBehaviour
    {
        private Forwarder core;

        public NetworkObject NetworkObject { get; private set; }

        public NetworkManager NetworkManager => NetworkObject?.NetworkManager;

        public NetworkLog Log => NetworkManager?.Log;

        public byte BehaviourIndex => Core.BehaviourIndex;

        public bool IsPredicting => Core.IsPredicting;

        public bool IsReplaying => Core.IsReplaying;

        public int ReconcileCount => Core.ReconcileCount;

        internal EntityBehaviour Core => core ??= new Forwarder(this);

        internal BehaviourSite Site { get; set; }

        public T GetBehaviour<T>()
            where T : class => NetworkObject?.GetBehaviour<T>();

        public bool TryGetBehaviour<T>(out T behaviour)
            where T : class
        {
            behaviour = GetBehaviour<T>();
            return behaviour != null;
        }

        public void GetBehaviours<T>(List<T> into)
            where T : class
        {
            if (into == null)
            {
                throw new ArgumentNullException(nameof(into));
            }

            if (NetworkObject == null)
            {
                into.Clear();
                return;
            }

            NetworkObject.GetBehaviours(into);
        }

        public virtual void OnStartServer()
        {
        }

        public virtual void OnStopServer()
        {
        }

        public virtual void OnStartClient()
        {
        }

        public virtual void OnStopClient()
        {
        }

        public virtual void OnOwnerChangedServer(ulong previousOwnerId)
        {
        }

        public virtual void OnOwnerChangedClient(ulong previousOwnerId)
        {
        }

        public virtual void OnSceneChangedServer(NetworkScene previous, NetworkScene current)
        {
        }

        public virtual void OnSceneChangedClient(NetworkScene previous, NetworkScene current)
        {
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected virtual void OnRegisterGeneratedRpcs(NetworkRpcs rpc)
        {
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected virtual void OnRegisterGeneratedState(NetworkState state)
        {
        }

        internal virtual void OnRegisterState(NetworkState state)
        {
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected virtual void OnRegisterGeneratedInput(NetworkInput input)
        {
        }

        internal virtual void OnRegisterInput(NetworkInput input)
        {
        }

        protected virtual void OnGatherInput()
        {
        }

        protected virtual void OnApplyInput(InputContext context)
        {
        }

        protected virtual void OnCaptureState()
        {
        }

        protected virtual void OnRestoreState()
        {
        }

        protected virtual void OnReconciled(uint tick)
        {
        }

        protected virtual void OnAnimatorEvent(string name, int layer)
        {
        }

        internal virtual void PrepareState()
        {
        }

        protected void SetStateDirty() => Core.MarkStateDirty();

        protected SendResult SendServerRpc(string rpc) => Core.ServerRpcFrom(rpc);

        protected int SendObserversRpc(string rpc) => Core.ObserversRpcFrom(rpc);

        protected SendResult SendTargetRpc(ulong peerId, string rpc) => Core.TargetRpcFrom(peerId, rpc);

        protected SendResult SendServerRpc<TValues>(string rpc, TValues values) => Core.ServerRpcFrom(rpc, values);

        protected int SendObserversRpc<TValues>(string rpc, TValues values) => Core.ObserversRpcFrom(rpc, values);

        protected SendResult SendTargetRpc<TValues>(ulong peerId, string rpc, TValues values) => Core.TargetRpcFrom(peerId, rpc, values);

        internal static NetworkBehaviour OwnerOf(EntityBehaviour behaviour) => (behaviour as Forwarder)?.Owner;

        internal void Attach(NetworkObject networkObject)
        {
            NetworkObject = networkObject;
            OnAttached();
        }

        internal virtual void OnAttached()
        {
        }

        internal void ResetForReuse()
        {
            Core.ResetPrediction();
            OnResetForReuse();
        }

        internal virtual void OnResetForReuse()
        {
        }

        private sealed class Forwarder : EntityBehaviour
        {
            public Forwarder(NetworkBehaviour owner)
            {
                Owner = owner;
            }

            public NetworkBehaviour Owner { get; }

            internal override Type DeclaringType => Owner.GetType();

            public override void OnStartServer() => Owner.OnStartServer();

            public override void OnStopServer() => Owner.OnStopServer();

            public override void OnStartClient() => Owner.OnStartClient();

            public override void OnStopClient() => Owner.OnStopClient();

            public override void OnOwnerChangedServer(ulong previousOwnerId) => Owner.OnOwnerChangedServer(previousOwnerId);

            public override void OnOwnerChangedClient(ulong previousOwnerId) => Owner.OnOwnerChangedClient(previousOwnerId);

            public override void OnSceneChangedServer(NetworkScene previous, NetworkScene current) => Owner.OnSceneChangedServer(previous, current);

            public override void OnSceneChangedClient(NetworkScene previous, NetworkScene current) => Owner.OnSceneChangedClient(previous, current);

            internal override void PrepareState() => Owner.PrepareState();

            protected override void OnRegisterGeneratedRpcs(NetworkRpcs rpc) => Owner.OnRegisterGeneratedRpcs(rpc);

            protected override void OnRegisterState(NetworkState state)
            {
                Owner.OnRegisterGeneratedState(state);
                Owner.OnRegisterState(state);
            }

            protected override void OnRegisterInput(NetworkInput input)
            {
                Owner.OnRegisterGeneratedInput(input);
                Owner.OnRegisterInput(input);
            }

            protected override void OnReconciled(uint tick) => Owner.OnReconciled(tick);

            protected override void OnAnimatorEvent(string name, int layer) => Owner.OnAnimatorEvent(name, layer);
        }
    }
}
