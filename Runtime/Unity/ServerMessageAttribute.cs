using System;
using Fomoxa.Networking;

namespace Fomoxa.Unity
{
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = false, Inherited = false)]
    public sealed class ServerMessageAttribute : Attribute
    {
        public ServerMessageAttribute()
        {
        }

        public ServerMessageAttribute(string model)
        {
            Model = model;
        }

        public string Model { get; }

        public Channel Channel { get; set; } = Channel.ReliableOrdered;
    }
}
