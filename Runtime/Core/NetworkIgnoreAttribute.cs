using System;

namespace Fomoxa.Networking
{
    [AttributeUsage(AttributeTargets.Field | AttributeTargets.Property, AllowMultiple = false, Inherited = false)]
    public sealed class NetworkIgnoreAttribute : Attribute
    {
    }
}
