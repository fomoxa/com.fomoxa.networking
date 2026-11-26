using System;
using Fomoxa.Networking;

namespace Fomoxa.Unity
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ClientMessageAttribute : Attribute
    {
        public ClientMessageAttribute()
        {
        }

        public ClientMessageAttribute(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public Channel Channel { get; set; } = Channel.ReliableOrdered;
    }
}
