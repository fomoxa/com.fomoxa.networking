using System;
using System.Collections.Generic;
using System.ComponentModel;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [Icon(FomoxaIcon.Path)]
    public abstract class NetworkMessageBehaviour : MonoBehaviour
    {
        [SerializeField] private NetworkManager manager;

        private readonly List<uint> serverIds = new List<uint>();
        private readonly List<uint> clientIds = new List<uint>();
        private NetworkMessages messages;
        private MessageDispatcher serverDispatcher;
        private MessageDispatcher clientDispatcher;
        private bool lifecycleEnabled;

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
                if (value != null && lifecycleEnabled)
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

        protected virtual void OnEnable()
        {
            lifecycleEnabled = true;
            Register(RequireManager());
        }

        protected virtual void OnDisable()
        {
            lifecycleEnabled = false;
            Unregister();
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
            RpcPacker<TValues> packer = Messages.PackerOf<TValues>(message);
            return RequireManager().ClientManager.Send(packer.MessageId, packer.Encode(values).Span);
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

        private NetworkManager RequireManager()
        {
            if (manager == null)
            {
                throw new InvalidOperationException($"{GetType().Name} has no NetworkManager; assign one in the Inspector or set NetworkManager");
            }

            manager.Initialize();
            return manager;
        }

        private void Register(NetworkManager target)
        {
            if (serverDispatcher != null)
            {
                return;
            }

            target.Initialize();
            MessageDispatcher server = target.ServerManager.Dispatcher;
            MessageDispatcher client = target.ClientManager.Dispatcher;
            try
            {
                RegisterAll(Messages.Server, server, serverIds);
                RegisterAll(Messages.Client, client, clientIds);
            }
            catch
            {
                UnregisterAll(server, serverIds);
                UnregisterAll(client, clientIds);
                throw;
            }

            serverDispatcher = server;
            clientDispatcher = client;
        }

        private void Unregister()
        {
            if (serverDispatcher == null)
            {
                return;
            }

            UnregisterAll(serverDispatcher, serverIds);
            UnregisterAll(clientDispatcher, clientIds);
            serverDispatcher = null;
            clientDispatcher = null;
        }

        private static void RegisterAll(IReadOnlyList<NetworkMessages.Registration> registrations, MessageDispatcher dispatcher, List<uint> registered)
        {
            foreach (NetworkMessages.Registration registration in registrations)
            {
                registration.Register(dispatcher);
                registered.Add(registration.MessageId);
            }
        }

        private static void UnregisterAll(MessageDispatcher dispatcher, List<uint> registered)
        {
            foreach (uint messageId in registered)
            {
                dispatcher.Unregister(messageId);
            }

            registered.Clear();
        }
    }
}
