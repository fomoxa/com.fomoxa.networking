using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Unity
{
    public sealed class NetworkMessages
    {
        private readonly List<Registration> server = new List<Registration>();
        private readonly List<Registration> client = new List<Registration>();
        private readonly MessagePackers packers;

        internal NetworkMessages(Type declaringType)
        {
            packers = new MessagePackers(declaringType);
        }

        internal IReadOnlyList<Registration> Server => server;

        internal IReadOnlyList<Registration> Client => client;

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void OnServer<T>(IMessageCodec<T> codec, Action<ulong, T> handler)
            where T : new()
        {
            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            server.Add(new Registration(codec.MessageId, dispatcher => dispatcher.Register(codec, handler)));
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void OnClient<T>(IMessageCodec<T> codec, Action<T> handler)
            where T : new()
        {
            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            if (handler == null)
            {
                throw new ArgumentNullException(nameof(handler));
            }

            client.Add(new Registration(codec.MessageId, dispatcher => dispatcher.Register(codec, (ulong peerId, T value) => handler(value))));
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void Pack<TValues, TModel>(string message, IMessageCodec<TModel> codec, Action<TValues, TModel> pack)
            where TModel : class, new() =>
            packers.Add(message, codec, pack);

        internal RpcPacker<TValues> PackerOf<TValues>(string message) => packers.Of<TValues>(message);

        internal readonly struct Registration
        {
            public Registration(uint messageId, Action<MessageDispatcher> register)
            {
                MessageId = messageId;
                Register = register;
            }

            public uint MessageId { get; }

            public Action<MessageDispatcher> Register { get; }
        }
    }
}
