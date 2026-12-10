using System;

namespace Fomoxa.Networking
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ClientAuthenticationMessageAttribute : Attribute
    {
        public ClientAuthenticationMessageAttribute()
        {
        }

        public ClientAuthenticationMessageAttribute(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public Channel Channel { get; set; } = Channel.ReliableOrdered;
    }
}
