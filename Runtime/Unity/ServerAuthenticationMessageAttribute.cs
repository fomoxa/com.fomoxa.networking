using System;
using Fomoxa.Networking;

namespace Fomoxa.Unity
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ServerAuthenticationMessageAttribute : Attribute
    {
        public ServerAuthenticationMessageAttribute()
        {
        }

        public ServerAuthenticationMessageAttribute(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public Channel Channel { get; set; } = Channel.ReliableOrdered;
    }
}
