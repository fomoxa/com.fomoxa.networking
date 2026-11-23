using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    [NetworkStateModel("FieldHero", OnlyWhenDirty = true)]
    public sealed partial class MarkedFieldStateBehaviour : NetworkBehaviour
    {
        [NetworkState]
        public uint Level;

        public void MarkChanged() => SetStateDirty();
    }
}
