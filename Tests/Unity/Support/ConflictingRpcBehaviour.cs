using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class ConflictingRpcBehaviour : NetworkBehaviour
    {
        [ServerRpc]
        private void ReceiveFire(uint value)
        {
        }
    }
}
