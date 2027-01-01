using System;
using System.Buffers.Binary;
using Fomoxa.Networking.Objects;

namespace Fomoxa.Networking.Messaging
{
    internal sealed class ObjectFraming
    {
        public const ushort VariableBodyLength = ushort.MaxValue;
        public const int FrameHeaderLength = sizeof(uint) + sizeof(ushort) + sizeof(uint);
        public const int BytesLengthPrefix = sizeof(uint);

        private const byte BehaviourIndexBit = 0x01;
        private const byte ReservedFlags = 0xFE;

        public ObjectFraming(IMessageCodec<ObjectFrame> codec, IMessageCodec<ReliableObjectFrame> reliableCodec, uint rawBytesMessageId)
        {
            Codec = codec ?? throw new ArgumentNullException(nameof(codec));
            ReliableCodec = reliableCodec ?? throw new ArgumentNullException(nameof(reliableCodec));
            RawBytesMessageId = rawBytesMessageId;
        }

        public IMessageCodec<ObjectFrame> Codec { get; }

        public IMessageCodec<ReliableObjectFrame> ReliableCodec { get; }

        public uint RawBytesMessageId { get; }

        internal static int ItemLength(bool reliable, uint previousObjectId, uint objectId, byte behaviourIndex, int bodyLength, bool variable) =>
            (reliable ? SeqHeader.Length : 0)
            + TransformItems.IdLength(previousObjectId, objectId)
            + 1
            + (behaviourIndex != 0 ? 1 : 0)
            + (variable ? sizeof(ushort) : 0)
            + bodyLength;

        internal static int MaxItemLength(int bodyLength) =>
            1 + sizeof(uint) + 1 + 1 + sizeof(ushort) + bodyLength;

        internal static int WriteItem(Span<byte> destination, bool reliable, ushort seq, uint previousObjectId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body, bool variable)
        {
            int length = 0;
            if (reliable)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(destination, seq);
                length += SeqHeader.Length;
            }

            length += TransformItems.WriteId(destination.Slice(length), previousObjectId, objectId);
            destination[length++] = behaviourIndex != 0 ? BehaviourIndexBit : (byte)0;
            if (behaviourIndex != 0)
            {
                destination[length++] = behaviourIndex;
            }

            if (variable)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(destination.Slice(length), (ushort)body.Length);
                length += sizeof(ushort);
            }

            body.CopyTo(destination.Slice(length));
            return length + body.Length;
        }

        internal static bool TryReadItem(ReadOnlySpan<byte> data, ref int offset, bool reliable, ushort bodyLength, ref uint previousObjectId, out ObjectFrameItem item)
        {
            item = default;
            int position = offset;
            ushort seq = 0;
            if (reliable)
            {
                if (data.Length - position < SeqHeader.Length)
                {
                    return false;
                }

                seq = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(position));
                position += SeqHeader.Length;
            }

            if (position >= data.Length)
            {
                return false;
            }

            byte step = data[position++];
            uint objectId;
            if (step != 0)
            {
                objectId = unchecked(previousObjectId + step);
            }
            else
            {
                if (data.Length - position < sizeof(uint))
                {
                    return false;
                }

                objectId = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(position));
                position += sizeof(uint);
            }

            if (position >= data.Length)
            {
                return false;
            }

            byte flags = data[position++];
            if ((flags & ReservedFlags) != 0)
            {
                return false;
            }

            byte behaviourIndex = 0;
            if ((flags & BehaviourIndexBit) != 0)
            {
                if (position >= data.Length)
                {
                    return false;
                }

                behaviourIndex = data[position++];
            }

            int length = bodyLength;
            if (bodyLength == VariableBodyLength)
            {
                if (data.Length - position < sizeof(ushort))
                {
                    return false;
                }

                length = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(position));
                position += sizeof(ushort);
            }

            if (data.Length - position < length)
            {
                return false;
            }

            item = new ObjectFrameItem(seq, objectId, behaviourIndex, position, length, position + length - offset);
            previousObjectId = objectId;
            offset = position + length;
            return true;
        }
    }

    internal readonly struct ObjectFrameItem
    {
        public ObjectFrameItem(ushort seq, uint objectId, byte behaviourIndex, int bodyOffset, int bodyLength, int length)
        {
            Seq = seq;
            ObjectId = objectId;
            BehaviourIndex = behaviourIndex;
            BodyOffset = bodyOffset;
            BodyLength = bodyLength;
            Length = length;
        }

        public ushort Seq { get; }

        public uint ObjectId { get; }

        public byte BehaviourIndex { get; }

        public int BodyOffset { get; }

        public int BodyLength { get; }

        public int Length { get; }
    }
}
