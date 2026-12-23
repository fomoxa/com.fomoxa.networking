using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class RpcOptionsBehaviour : NetworkBehaviour
    {
        public const uint RallyId = 0x2000_0021;
        public const uint SignalId = 0x2000_0022;

        public readonly List<string> Calls = new List<string>();

        public int Rally(uint value) => SendReceiveRallyObserversRpc(value);

        public SendResult Signal(uint value) => SendReceiveSignalServerRpc(value);

        [ClientRpc(ExcludeOwner = true, RunLocally = true, BufferLast = true)]
        private void ReceiveRally(uint value)
        {
            Calls.Add($"Rally {value}");
        }

        [ServerRpc(RunLocally = true)]
        private void ReceiveSignal(ulong peerId, uint value)
        {
            Calls.Add($"Signal {peerId} {value}");
        }
    }

    [MessageAdapter("net")]
    public sealed class RpcOptionsBehaviourReceiveRallyNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcOptionsBehaviourReceiveRally>
    {
        public static readonly RpcOptionsBehaviourReceiveRallyNetAdapter Instance = new RpcOptionsBehaviourReceiveRallyNetAdapter();

        private RpcOptionsBehaviourReceiveRallyNetAdapter()
            : base(RpcOptionsBehaviour.RallyId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class RpcOptionsBehaviourReceiveSignalNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcOptionsBehaviourReceiveSignal>
    {
        public static readonly RpcOptionsBehaviourReceiveSignalNetAdapter Instance = new RpcOptionsBehaviourReceiveSignalNetAdapter();

        private RpcOptionsBehaviourReceiveSignalNetAdapter()
            : base(RpcOptionsBehaviour.SignalId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }
}

namespace FomoxaRpcModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcOptionsBehaviourReceiveRally
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcOptionsBehaviourReceiveSignal
    {
        public uint Value { get; set; }
    }
}
