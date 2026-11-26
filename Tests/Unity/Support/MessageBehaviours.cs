using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Unity.Tests.Support
{
    public static class MessageCodecs
    {
        public const uint PostId = 0x2000_0041;
        public const uint ShowId = 0x2000_0042;
    }

    public sealed partial class ChatMessageBehaviour : NetworkMessageBehaviour
    {
        public readonly List<string> Calls = new List<string>();

        public void Enable() => OnEnable();

        public void Disable() => OnDisable();

        public SendResult Say(uint value) => SendPostServerMessage(value);

        public int Announce(uint value) => BroadcastShowClientMessage(value);

        public SendResult Tell(ulong peerId, uint value) => SendShowClientMessage(peerId, value);

        [ServerMessage]
        private void Post(ulong peerId, uint value) => Calls.Add($"Post {peerId} {value}");

        [ClientMessage]
        private void Show(uint value) => Calls.Add($"Show {value}");
    }

    public sealed partial class UngeneratedMessageBehaviour : NetworkMessageBehaviour
    {
        public SendResult Ask(string text) => SendAskServerMessage(text);

        [ServerMessage]
        private void Ask(ulong peerId, string text)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class ChatMessageBehaviourPostNetAdapter : GeneratedAdapter<FomoxaMessageModels.ChatMessageBehaviourPost>
    {
        public static readonly ChatMessageBehaviourPostNetAdapter Instance = new ChatMessageBehaviourPostNetAdapter();

        private ChatMessageBehaviourPostNetAdapter()
            : base(MessageCodecs.PostId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class ChatMessageBehaviourShowNetAdapter : GeneratedAdapter<FomoxaMessageModels.ChatMessageBehaviourShow>
    {
        public static readonly ChatMessageBehaviourShowNetAdapter Instance = new ChatMessageBehaviourShowNetAdapter();

        private ChatMessageBehaviourShowNetAdapter()
            : base(MessageCodecs.ShowId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }
}

namespace FomoxaMessageModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    [Fomoxa.Networking.NetworkChannel("net", Fomoxa.Networking.Channel.ReliableOrdered)]
    public sealed class ChatMessageBehaviourPost
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    [Fomoxa.Networking.NetworkChannel("net", Fomoxa.Networking.Channel.ReliableOrdered)]
    public sealed class ChatMessageBehaviourShow
    {
        public uint Value { get; set; }
    }
}
