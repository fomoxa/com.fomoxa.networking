using System;
using System.ComponentModel;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using UnityEngine;

namespace Fomoxa.Unity
{
    [Icon(FomoxaIcon.Path)]
    public abstract class NetworkAuthenticator : MonoBehaviour, IServerAuthenticator, IClientAuthenticator
    {
        private NetworkAuthenticationMessages messages;

        private NetworkAuthenticationMessages Messages
        {
            get
            {
                if (messages == null)
                {
                    var built = new NetworkAuthenticationMessages(GetType());
                    OnRegisterGeneratedAuthenticationMessages(built);
                    messages = built;
                }

                return messages;
            }
        }

        public virtual void RegisterServer(ServerAuthentication server)
        {
        }

        public virtual void OnServerAuthenticating(ServerAuthenticationContext context)
        {
        }

        public virtual void RegisterClient(ClientAuthentication client)
        {
        }

        public virtual void OnClientAuthenticating(ClientAuthenticationContext context)
        {
        }

        void IServerAuthenticator.RegisterServer(ServerAuthentication server)
        {
            Messages.RegisterServer(server);
            RegisterServer(server);
        }

        void IClientAuthenticator.RegisterClient(ClientAuthentication client)
        {
            Messages.RegisterClient(client);
            RegisterClient(client);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected virtual void OnRegisterGeneratedAuthenticationMessages(NetworkAuthenticationMessages messages)
        {
        }

        protected SendResult SendServerAuthenticationMessage(ClientAuthenticationContext context, string message) =>
            SendServerAuthenticationMessage(context, message, default(ValueTuple));

        protected SendResult SendClientAuthenticationMessage(ServerAuthenticationContext context, string message) =>
            SendClientAuthenticationMessage(context, message, default(ValueTuple));

        protected SendResult SendServerAuthenticationMessage<TValues>(ClientAuthenticationContext context, string message, TValues values)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            RpcPacker<TValues> packer = Messages.PackerOf<TValues>(message);
            return context.Send(packer.MessageId, packer.Encode(values).Span);
        }

        protected SendResult SendClientAuthenticationMessage<TValues>(ServerAuthenticationContext context, string message, TValues values)
        {
            if (context == null)
            {
                throw new ArgumentNullException(nameof(context));
            }

            RpcPacker<TValues> packer = Messages.PackerOf<TValues>(message);
            return context.Send(packer.MessageId, packer.Encode(values).Span);
        }
    }
}
