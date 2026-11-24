using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class StateAlsoRpcBehaviour : NetworkBehaviour
    {
        private readonly CounterState state = new CounterState();

        internal override void OnRegisterState(NetworkState registration)
        {
            registration.Use(StateCodecs.Counter, state);
        }

        [ServerRpc]
        private void Echo(uint value)
        {
        }
    }
}

namespace FomoxaRpcModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class StateAlsoRpcBehaviourEcho
    {
        public uint Value { get; set; }
    }
}

namespace Fomoxa.Unity.Tests.Support
{
    [MessageAdapter("net")]
    public sealed class StateAlsoRpcBehaviourEchoNetAdapter : GeneratedAdapter<FomoxaRpcModels.StateAlsoRpcBehaviourEcho>
    {
        public static readonly StateAlsoRpcBehaviourEchoNetAdapter Instance = new StateAlsoRpcBehaviourEchoNetAdapter();

        private StateAlsoRpcBehaviourEchoNetAdapter()
            : base(StateCodecs.CounterId, echo => echo.Value, (echo, read) => echo.Value = read)
        {
        }
    }
}
