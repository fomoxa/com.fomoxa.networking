using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class UnregisteredRpcBehaviour : NetworkBehaviour
    {
        [ServerRpc]
        private void Hop()
        {
        }
    }
}
