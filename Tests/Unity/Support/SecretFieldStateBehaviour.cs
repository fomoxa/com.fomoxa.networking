using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    [NetworkStateModel("FieldSecret", Readers = StateReaders.Owner, SendInterval = 2)]
    public sealed partial class SecretFieldStateBehaviour : NetworkBehaviour
    {
        [NetworkState]
        public uint Level;
    }
}
