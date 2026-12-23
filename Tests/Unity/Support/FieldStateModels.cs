using System;
using System.Buffers.Binary;
using System.Text;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Unity.Tests.Support;

namespace FomoxaStateModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldStateBehaviourState
    {
        public uint Health { get; set; }

        public string Title { get; set; } = string.Empty;

        public GeneratedNotice Badge { get; set; } = new GeneratedNotice();
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldHero
    {
        public uint Level { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldSecret
    {
        public uint Level { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldInventoryBehaviourState
    {
        public uint Gold { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldKnightBehaviourState
    {
        public uint Health { get; set; }

        public uint Armor { get; set; }
    }
}

namespace Fomoxa.Unity.Tests.Support
{
    [MessageAdapter("net")]
    public sealed class FieldStateBehaviourStateNetAdapter : IMessageCodec<FomoxaStateModels.FieldStateBehaviourState>
    {
        public const uint Id = 0x2000_0051;

        public static readonly FieldStateBehaviourStateNetAdapter Instance = new FieldStateBehaviourStateNetAdapter();

        public uint MessageId => Id;

        public ReadOnlyMemory<byte> Encode(FomoxaStateModels.FieldStateBehaviourState value)
        {
            byte[] title = Encoding.UTF8.GetBytes(value.Title);
            var buffer = new byte[8 + title.Length];
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value.Health);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), value.Badge.Value);
            title.CopyTo(buffer, 8);
            return buffer;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref FomoxaStateModels.FieldStateBehaviourState value)
        {
            if (payload.Length < 8)
            {
                throw new MessageDecodeException($"a field state needs 8 bytes, got {payload.Length}", null);
            }

            value.Health = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span);
            value.Badge = new GeneratedNotice { Value = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span.Slice(4)) };
            value.Title = Encoding.UTF8.GetString(payload.Span.Slice(8));
        }
    }

    [MessageAdapter("net")]
    public sealed class FieldHeroNetAdapter : GeneratedAdapter<FomoxaStateModels.FieldHero>
    {
        public const uint Id = 0x2000_0052;

        public static readonly FieldHeroNetAdapter Instance = new FieldHeroNetAdapter();

        private FieldHeroNetAdapter()
            : base(Id, hero => hero.Level, (hero, read) => hero.Level = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class FieldSecretNetAdapter : GeneratedAdapter<FomoxaStateModels.FieldSecret>
    {
        public const uint Id = 0x2000_005A;

        public static readonly FieldSecretNetAdapter Instance = new FieldSecretNetAdapter();

        private FieldSecretNetAdapter()
            : base(Id, secret => secret.Level, (secret, read) => secret.Level = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class FieldInventoryBehaviourStateNetAdapter : GeneratedAdapter<FomoxaStateModels.FieldInventoryBehaviourState>
    {
        public const uint Id = 0x2000_0054;

        public static readonly FieldInventoryBehaviourStateNetAdapter Instance = new FieldInventoryBehaviourStateNetAdapter();

        private FieldInventoryBehaviourStateNetAdapter()
            : base(Id, state => state.Gold, (state, read) => state.Gold = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class FieldKnightBehaviourStateNetAdapter : IMessageCodec<FomoxaStateModels.FieldKnightBehaviourState>
    {
        public const uint Id = 0x2000_0053;

        public static readonly FieldKnightBehaviourStateNetAdapter Instance = new FieldKnightBehaviourStateNetAdapter();

        private readonly byte[] buffer = new byte[8];

        public uint MessageId => Id;

        public ReadOnlyMemory<byte> Encode(FomoxaStateModels.FieldKnightBehaviourState value)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buffer, value.Health);
            BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(4), value.Armor);
            return buffer;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref FomoxaStateModels.FieldKnightBehaviourState value)
        {
            if (payload.Length < 8)
            {
                throw new MessageDecodeException($"a knight state needs 8 bytes, got {payload.Length}", null);
            }

            value.Health = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span);
            value.Armor = BinaryPrimitives.ReadUInt32LittleEndian(payload.Span.Slice(4));
        }
    }
}
