using System;
using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Editor
{
    public readonly struct RpcDeclaration
    {
        public RpcDeclaration(string type, string method, string model, Channel channel)
            : this(type, method, model, channel, Array.Empty<RpcField>())
        {
        }

        public RpcDeclaration(string type, string method, string model, Channel channel, IReadOnlyList<RpcField> fields)
        {
            Type = type;
            Method = method;
            Model = model;
            Channel = channel;
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Type { get; }

        public string Method { get; }

        public string Model { get; }

        public Channel Channel { get; }

        public IReadOnlyList<RpcField> Fields { get; }
    }
}
