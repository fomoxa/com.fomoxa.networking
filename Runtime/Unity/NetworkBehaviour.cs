using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Unity;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using UnityEngine;

namespace Fomoxa.Networking
{
    [Icon(FomoxaIcon.Path)]
    public abstract class NetworkBehaviour : MonoBehaviour
    {
        private Forwarder core;

        public NetworkObject NetworkObject { get; private set; }

        public NetworkManager NetworkManager => NetworkObject != null ? NetworkObject.NetworkManager : null;

        public NetworkLog Log => NetworkManager != null ? NetworkManager.Log : null;

        public byte BehaviourIndex => Core.BehaviourIndex;

        public bool IsPredicting => Core.IsPredicting;

        public bool IsReplaying => Core.IsReplaying;

        public int ReconcileCount => Core.ReconcileCount;

        internal EntityBehaviour Core => core ??= new Forwarder(this);

        internal IEnumerable<uint> ServerRpcIds => Core.ServerRpcIds;

        internal IEnumerable<uint> ClientRpcIds => Core.ClientRpcIds;

        internal StateSlot StateSlot => Core.StateSlot;

        internal InputSlot InputSlot => Core.InputSlot;

        public T GetBehaviour<T>()
            where T : class => NetworkObject != null ? NetworkObject.GetBehaviour<T>() : null;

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

        protected virtual void OnHostVisibility(bool visible)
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

        internal virtual void OnClientStarted()
        {
        }

        protected void SetStateDirty() => Core.MarkStateDirty();

        protected SendResult SendServerRpc(string rpc) => Core.ServerRpcFrom(rpc);

        protected int SendObserversRpc(string rpc) => Core.ObserversRpcFrom(rpc);

        protected SendResult SendTargetRpc(ulong peerId, string rpc) => Core.TargetRpcFrom(peerId, rpc);

        protected SendResult SendServerRpc<TValues>(string rpc, TValues values) => Core.ServerRpcFrom(rpc, values);

        protected int SendObserversRpc<TValues>(string rpc, TValues values) => Core.ObserversRpcFrom(rpc, values);

        protected SendResult SendTargetRpc<TValues>(ulong peerId, string rpc, TValues values) => Core.TargetRpcFrom(peerId, rpc, values);

        internal void HostVisibility(bool visible) => OnHostVisibility(visible);

        internal void Attach(NetworkObject networkObject, byte behaviourIndex)
        {
            NetworkObject = networkObject;
            Core.Attach(networkObject, behaviourIndex);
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

        internal void Register(RpcMessageIds rpcIds, MessageChannels channels, StateProtocol stateProtocol, InputRules inputRules) =>
            Core.Register(rpcIds, channels, stateProtocol, inputRules);

        internal void Reconciled(uint tick) => Core.Reconciled(tick);

        internal bool TryGetServerRpc(uint messageId, out ServerRpc rpc) => Core.TryGetServerRpc(messageId, out rpc);

        internal bool TryGetClientRpc(uint messageId, out ClientRpc rpc) => Core.TryGetClientRpc(messageId, out rpc);

        private sealed class Forwarder : EntityBehaviour
        {
            private readonly NetworkBehaviour owner;

            public Forwarder(NetworkBehaviour owner)
            {
                this.owner = owner;
            }

            internal override Type DeclaringType => owner.GetType();

            internal override string DisplayName => owner.name;

            public override void OnStartServer() => owner.OnStartServer();

            public override void OnStopServer() => owner.OnStopServer();

            public override void OnStartClient() => owner.OnStartClient();

            public override void OnStopClient() => owner.OnStopClient();

            public override void OnOwnerChangedServer(ulong previousOwnerId) => owner.OnOwnerChangedServer(previousOwnerId);

            public override void OnOwnerChangedClient(ulong previousOwnerId) => owner.OnOwnerChangedClient(previousOwnerId);

            public override void OnSceneChangedServer(NetworkScene previous, NetworkScene current) => owner.OnSceneChangedServer(previous, current);

            public override void OnSceneChangedClient(NetworkScene previous, NetworkScene current) => owner.OnSceneChangedClient(previous, current);

            internal override void PrepareState() => owner.PrepareState();

            internal override void OnClientStarted() => owner.OnClientStarted();

            protected override void OnRegisterGeneratedRpcs(NetworkRpcs rpc) => owner.OnRegisterGeneratedRpcs(rpc);

            protected override void OnRegisterState(NetworkState state)
            {
                owner.OnRegisterGeneratedState(state);
                owner.OnRegisterState(state);
            }

            protected override void OnRegisterInput(NetworkInput input)
            {
                owner.OnRegisterGeneratedInput(input);
                owner.OnRegisterInput(input);
            }

            protected override void OnReconciled(uint tick) => owner.OnReconciled(tick);

            protected override void OnAnimatorEvent(string name, int layer) => owner.OnAnimatorEvent(name, layer);
        }
    }
}
