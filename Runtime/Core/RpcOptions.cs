using System;

namespace Fomoxa.Networking
{
    [Flags]
    public enum RpcOptions
    {
        None = 0,
        ExcludeOwner = 1,
        RunLocally = 2,
        BufferLast = 4,
    }
}
