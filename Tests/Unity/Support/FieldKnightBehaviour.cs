using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed partial class FieldKnightBehaviour : FieldUnitBehaviour
    {
        [NetworkState]
        public uint Armor;
    }
}
