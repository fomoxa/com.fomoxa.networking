using System;
using System.Buffers.Binary;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed class RpcValue
    {
        public uint Value { get; set; }
    }

    public sealed class RpcValueCodec : IMessageCodec<RpcValue>
    {
        private readonly byte[] buffer = new byte[4];

        public RpcValueCodec(uint messageId)
        {
            MessageId = messageId;
        }

        public uint MessageId { get; }

        public ReadOnlyMemory<byte> Encode(RpcValue value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value.Value);
            return buffer;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref RpcValue value)
        {
            if (payload.Length < 4)
            {
                throw new MessageDecodeException($"an RPC value needs 4 bytes, got {payload.Length}", null);
            }

            value.Value = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span);
        }
    }

    public static class RpcCodecs
    {
        public const uint FireId = 0x2000_0011;
        public const uint OpenId = 0x2000_0012;
        public const uint AnnounceId = 0x2000_0013;
        public const uint WhisperId = 0x2000_0014;
        public const uint UndeclaredId = 0x2000_0015;
        public const uint ThrowingValue = 0xDEAD;

        public static readonly RpcValueCodec Fire = new RpcValueCodec(FireId);
        public static readonly RpcValueCodec Open = new RpcValueCodec(OpenId);
        public static readonly RpcValueCodec Announce = new RpcValueCodec(AnnounceId);
        public static readonly RpcValueCodec Whisper = new RpcValueCodec(WhisperId);
        public static readonly RpcValueCodec Undeclared = new RpcValueCodec(UndeclaredId);
    }
}

namespace FomoxaRpcModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcBehaviourReceiveFire
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcBehaviourReceiveOpen
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcBehaviourReceiveAnnounce
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class RpcBehaviourReceiveWhisper
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class ConflictingRpcBehaviourReceiveFire
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class UndeclaredRpcBehaviourReceive
    {
        public uint Value { get; set; }
    }
}

namespace Fomoxa.Unity.Tests.Support
{
    [MessageAdapter("net")]
    public sealed class RpcBehaviourReceiveFireNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcBehaviourReceiveFire>
    {
        public static readonly RpcBehaviourReceiveFireNetAdapter Instance = new RpcBehaviourReceiveFireNetAdapter();

        private RpcBehaviourReceiveFireNetAdapter()
            : base(RpcCodecs.FireId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class RpcBehaviourReceiveOpenNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcBehaviourReceiveOpen>
    {
        public static readonly RpcBehaviourReceiveOpenNetAdapter Instance = new RpcBehaviourReceiveOpenNetAdapter();

        private RpcBehaviourReceiveOpenNetAdapter()
            : base(RpcCodecs.OpenId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class RpcBehaviourReceiveAnnounceNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcBehaviourReceiveAnnounce>
    {
        public static readonly RpcBehaviourReceiveAnnounceNetAdapter Instance = new RpcBehaviourReceiveAnnounceNetAdapter();

        private RpcBehaviourReceiveAnnounceNetAdapter()
            : base(RpcCodecs.AnnounceId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class RpcBehaviourReceiveWhisperNetAdapter : GeneratedAdapter<FomoxaRpcModels.RpcBehaviourReceiveWhisper>
    {
        public static readonly RpcBehaviourReceiveWhisperNetAdapter Instance = new RpcBehaviourReceiveWhisperNetAdapter();

        private RpcBehaviourReceiveWhisperNetAdapter()
            : base(RpcCodecs.WhisperId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class ConflictingRpcBehaviourReceiveFireNetAdapter : GeneratedAdapter<FomoxaRpcModels.ConflictingRpcBehaviourReceiveFire>
    {
        public static readonly ConflictingRpcBehaviourReceiveFireNetAdapter Instance = new ConflictingRpcBehaviourReceiveFireNetAdapter();

        private ConflictingRpcBehaviourReceiveFireNetAdapter()
            : base(RpcCodecs.FireId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class UndeclaredRpcBehaviourReceiveNetAdapter : GeneratedAdapter<FomoxaRpcModels.UndeclaredRpcBehaviourReceive>
    {
        public static readonly UndeclaredRpcBehaviourReceiveNetAdapter Instance = new UndeclaredRpcBehaviourReceiveNetAdapter();

        private UndeclaredRpcBehaviourReceiveNetAdapter()
            : base(RpcCodecs.UndeclaredId, model => model.Value, (model, read) => model.Value = read)
        {
        }
    }
}
