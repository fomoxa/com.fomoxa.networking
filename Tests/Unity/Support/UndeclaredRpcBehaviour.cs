using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class UndeclaredRpcBehaviour : NetworkBehaviour
    {
        [ServerRpc]
        private void Receive(uint value)
        {
        }
    }
}
