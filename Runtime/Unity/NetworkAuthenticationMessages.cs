using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Unity
{
    public sealed class NetworkAuthenticationMessages
    {
        private readonly List<Action<ServerAuthentication>> server = new List<Action<ServerAuthentication>>();
        private readonly List<Action<ClientAuthentication>> client = new List<Action<ClientAuthentication>>();
        private readonly MessagePackers packers;

        internal NetworkAuthenticationMessages(Type declaringType)
        {
            packers = new MessagePackers(declaringType);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void OnServer<T>(IMessageCodec<T> codec, Action<ServerAuthenticationContext, T> handler)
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

            server.Add(authentication => authentication.On(codec, handler));
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void OnClient<T>(IMessageCodec<T> codec, Action<ClientAuthenticationContext, T> handler)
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

            client.Add(authentication => authentication.On(codec, handler));
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public void Pack<TValues, TModel>(string message, IMessageCodec<TModel> codec, Action<TValues, TModel> pack)
            where TModel : class, new() =>
            packers.Add(message, codec, pack);

        internal void RegisterServer(ServerAuthentication authentication)
        {
            foreach (Action<ServerAuthentication> register in server)
            {
                register(authentication);
            }
        }

        internal void RegisterClient(ClientAuthentication authentication)
        {
            foreach (Action<ClientAuthentication> register in client)
            {
                register(authentication);
            }
        }

        internal RpcPacker<TValues> PackerOf<TValues>(string message) => packers.Of<TValues>(message);
    }
}
