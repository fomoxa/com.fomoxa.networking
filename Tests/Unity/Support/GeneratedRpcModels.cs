using System.Buffers.Binary;
using System;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    [Fomoxa.Codec("wide")]
    public sealed class GeneratedValue
    {
        public uint Value { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedNotice
    {
        public uint Value { get; set; }
    }

    public abstract class GeneratedAdapter<T> : IMessageCodec<T>
        where T : class
    {
        private readonly byte[] buffer = new byte[4];
        private readonly Func<T, uint> read;
        private readonly Action<T, uint> write;

        protected GeneratedAdapter(uint messageId, Func<T, uint> read, Action<T, uint> write)
        {
            MessageId = messageId;
            this.read = read;
            this.write = write;
        }

        public uint MessageId { get; }

        public ReadOnlyMemory<byte> Encode(T value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, read(value));
            return buffer;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref T value)
        {
            if (payload.Length < 4)
            {
                throw new MessageDecodeException($"a generated RPC value needs 4 bytes, got {payload.Length}", null);
            }

            write(value, BinaryPrimitives.ReadUInt32LittleEndian(payload.Span));
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedValueNetAdapter : GeneratedAdapter<GeneratedValue>
    {
        public const uint Id = 0x2000_0031;

        public static readonly GeneratedValueNetAdapter Instance = new GeneratedValueNetAdapter();

        private GeneratedValueNetAdapter()
            : base(Id, value => value.Value, (value, read) => value.Value = read)
        {
        }
    }

    [MessageAdapter("wide")]
    public sealed class GeneratedValueWideAdapter : GeneratedAdapter<GeneratedValue>
    {
        public const uint Id = 0x2000_0032;

        public static readonly GeneratedValueWideAdapter Instance = new GeneratedValueWideAdapter();

        private GeneratedValueWideAdapter()
            : base(Id, value => value.Value, (value, read) => value.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedNoticeNetAdapter : GeneratedAdapter<GeneratedNotice>
    {
        public const uint Id = 0x2000_0033;

        public static readonly GeneratedNoticeNetAdapter Instance = new GeneratedNoticeNetAdapter();

        private GeneratedNoticeNetAdapter()
            : base(Id, notice => notice.Value, (notice, read) => notice.Value = read)
        {
        }
    }
}

namespace FomoxaRpcModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourFire
    {
        public global::Fomoxa.Unity.Tests.Support.GeneratedValue Value { get; set; } = new global::Fomoxa.Unity.Tests.Support.GeneratedValue();
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourOpen
    {
        public global::Fomoxa.Unity.Tests.Support.GeneratedValue Value { get; set; } = new global::Fomoxa.Unity.Tests.Support.GeneratedValue();
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourAnnounce
    {
        public global::Fomoxa.Unity.Tests.Support.GeneratedNotice Notice { get; set; } = new global::Fomoxa.Unity.Tests.Support.GeneratedNotice();
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourAim
    {
        public uint Yaw { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourMove
    {
        public uint X { get; set; }

        public uint Y { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class GeneratedRpcBehaviourScore
    {
        public uint Points { get; set; }
    }
}

namespace Fomoxa.Unity.Tests.Support
{
    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourFireNetAdapter : GeneratedAdapter<FomoxaRpcModels.GeneratedRpcBehaviourFire>
    {
        public const uint Id = 0x2000_0057;

        public static readonly GeneratedRpcBehaviourFireNetAdapter Instance = new GeneratedRpcBehaviourFireNetAdapter();

        private GeneratedRpcBehaviourFireNetAdapter()
            : base(Id, fire => fire.Value.Value, (fire, read) => fire.Value.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourOpenNetAdapter : GeneratedAdapter<FomoxaRpcModels.GeneratedRpcBehaviourOpen>
    {
        public const uint Id = 0x2000_0058;

        public static readonly GeneratedRpcBehaviourOpenNetAdapter Instance = new GeneratedRpcBehaviourOpenNetAdapter();

        private GeneratedRpcBehaviourOpenNetAdapter()
            : base(Id, open => open.Value.Value, (open, read) => open.Value.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourAnnounceNetAdapter : GeneratedAdapter<FomoxaRpcModels.GeneratedRpcBehaviourAnnounce>
    {
        public const uint Id = 0x2000_0059;

        public static readonly GeneratedRpcBehaviourAnnounceNetAdapter Instance = new GeneratedRpcBehaviourAnnounceNetAdapter();

        private GeneratedRpcBehaviourAnnounceNetAdapter()
            : base(Id, announce => announce.Notice.Value, (announce, read) => announce.Notice.Value = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourAimNetAdapter : GeneratedAdapter<FomoxaRpcModels.GeneratedRpcBehaviourAim>
    {
        public const uint Id = 0x2000_003B;

        public static readonly GeneratedRpcBehaviourAimNetAdapter Instance = new GeneratedRpcBehaviourAimNetAdapter();

        private GeneratedRpcBehaviourAimNetAdapter()
            : base(Id, aim => aim.Yaw, (aim, read) => aim.Yaw = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourMoveNetAdapter : IMessageCodec<FomoxaRpcModels.GeneratedRpcBehaviourMove>
    {
        public const uint Id = 0x2000_003C;

        public static readonly GeneratedRpcBehaviourMoveNetAdapter Instance = new GeneratedRpcBehaviourMoveNetAdapter();

        private readonly byte[] buffer = new byte[8];

        private GeneratedRpcBehaviourMoveNetAdapter()
        {
        }

        public uint MessageId => Id;

        public ReadOnlyMemory<byte> Encode(FomoxaRpcModels.GeneratedRpcBehaviourMove value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value.X);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), value.Y);
            return buffer;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref FomoxaRpcModels.GeneratedRpcBehaviourMove value)
        {
            if (payload.Length < 8)
            {
                throw new MessageDecodeException($"a generated move needs 8 bytes, got {payload.Length}", null);
            }

            value.X = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span);
            value.Y = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span.Slice(4));
        }
    }

    [MessageAdapter("net")]
    public sealed class GeneratedRpcBehaviourScoreNetAdapter : GeneratedAdapter<FomoxaRpcModels.GeneratedRpcBehaviourScore>
    {
        public const uint Id = 0x2000_003D;

        public static readonly GeneratedRpcBehaviourScoreNetAdapter Instance = new GeneratedRpcBehaviourScoreNetAdapter();

        private GeneratedRpcBehaviourScoreNetAdapter()
            : base(Id, score => score.Points, (score, read) => score.Points = read)
        {
        }
    }
}
