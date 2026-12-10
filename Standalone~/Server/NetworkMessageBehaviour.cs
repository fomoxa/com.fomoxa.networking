using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Networking
{
    public abstract class NetworkMessageBehaviour
    {
        private readonly List<uint> serverIds = new List<uint>();
        private NetworkManager manager;
        private NetworkMessages messages;
        private MessageDispatcher serverDispatcher;

        public NetworkManager NetworkManager
        {
            get => manager;
            set
            {
                if (manager == value)
                {
                    return;
                }

                Unregister();
                manager = value;
                if (value != null)
                {
                    Register(value);
                }
            }
        }

        private NetworkMessages Messages
        {
            get
            {
                if (messages == null)
                {
                    var built = new NetworkMessages(GetType());
                    OnRegisterGeneratedMessages(built);
                    messages = built;
                }

                return messages;
            }
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        protected virtual void OnRegisterGeneratedMessages(NetworkMessages messages)
        {
        }

        protected SendResult SendServerMessage(string message) => SendServerMessage(message, default(ValueTuple));

        protected SendResult SendClientMessage(ulong peerId, string message) => SendClientMessage(peerId, message, default(ValueTuple));

        protected int BroadcastClientMessage(string message) => BroadcastClientMessage(message, default(ValueTuple));

        protected SendResult SendServerMessage<TValues>(string message, TValues values)
        {
            Messages.PackerOf<TValues>(message);
            RequireManager();
            return SendResult.NotConnected;
        }

        protected SendResult SendClientMessage<TValues>(ulong peerId, string message, TValues values)
        {
            RpcPacker<TValues> packer = Messages.PackerOf<TValues>(message);
            return RequireManager().ServerManager.Send(peerId, packer.MessageId, packer.Encode(values).Span);
        }

        protected int BroadcastClientMessage<TValues>(string message, TValues values)
        {
            RpcPacker<TValues> packer = Messages.PackerOf<TValues>(message);
            return RequireManager().ServerManager.Broadcast(packer.MessageId, packer.Encode(values).Span);
        }

        private NetworkManager RequireManager() =>
            manager ?? throw new InvalidOperationException($"{GetType().Name} has no NetworkManager; set NetworkManager");

        private void Register(NetworkManager target)
        {
            MessageDispatcher server = target.ServerManager.Dispatcher;
            try
            {
                foreach (NetworkMessages.Registration registration in Messages.Server)
                {
                    registration.Register(server);
                    serverIds.Add(registration.MessageId);
                }
            }
            catch
            {
                UnregisterAll(server);
                throw;
            }

            serverDispatcher = server;
        }

        private void Unregister()
        {
            if (serverDispatcher == null)
            {
                return;
            }

            UnregisterAll(serverDispatcher);
            serverDispatcher = null;
        }

        private void UnregisterAll(MessageDispatcher dispatcher)
        {
            foreach (uint messageId in serverIds)
            {
                dispatcher.Unregister(messageId);
            }

            serverIds.Clear();
        }
    }
}
