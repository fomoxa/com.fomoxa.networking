using System;

namespace Fomoxa.Networking.Messaging
{
    internal enum OutgoingKind
    {
        Queued,
        Ack,
        Retransmit,
        Fragment,
        Frame,
        ReliableFrame,
    }

    internal readonly struct OutgoingEntry
    {
        private OutgoingEntry(OutgoingKind kind, uint messageId, ReadOnlyMemory<byte> data, int inFlightIndex, int splitEnd, int queueIndex = -1, int memberStart = 0, int memberCount = 0)
        {
            Kind = kind;
            MessageId = messageId;
            Data = data;
            InFlightIndex = inFlightIndex;
            SplitEnd = splitEnd;
            QueueIndex = queueIndex;
            MemberStart = memberStart;
            MemberCount = memberCount;
        }

        public OutgoingKind Kind { get; }

        public uint MessageId { get; }

        public ReadOnlyMemory<byte> Data { get; }

        public int InFlightIndex { get; }

        public int SplitEnd { get; }

        public int QueueIndex { get; }

        public int MemberStart { get; }

        public int MemberCount { get; }

        public static OutgoingEntry Queued(uint messageId, byte[] data) => new OutgoingEntry(OutgoingKind.Queued, messageId, data, -1, 0);

        public static OutgoingEntry Queued(uint messageId, byte[] data, int queueIndex) => new OutgoingEntry(OutgoingKind.Queued, messageId, data, -1, 0, queueIndex);

        public static OutgoingEntry Ack(uint messageId, ReadOnlyMemory<byte> data) => new OutgoingEntry(OutgoingKind.Ack, messageId, data, -1, 0);

        public static OutgoingEntry Retransmit(uint messageId, ReadOnlyMemory<byte> data, int inFlightIndex) =>
            new OutgoingEntry(OutgoingKind.Retransmit, messageId, data, inFlightIndex, 0);

        public static OutgoingEntry Fragment(uint messageId, byte[] data, int splitEnd) =>
            new OutgoingEntry(OutgoingKind.Fragment, messageId, data, -1, splitEnd);

        public static OutgoingEntry Fragment(uint messageId, byte[] data, int splitEnd, int queueIndex) =>
            new OutgoingEntry(OutgoingKind.Fragment, messageId, data, -1, splitEnd, queueIndex);

        public static OutgoingEntry Frame(uint messageId, ReadOnlyMemory<byte> data, int memberStart, int memberCount) =>
            new OutgoingEntry(OutgoingKind.Frame, messageId, data, -1, 0, -1, memberStart, memberCount);

        public static OutgoingEntry ReliableFrame(uint messageId, ReadOnlyMemory<byte> data, int memberStart, int memberCount) =>
            new OutgoingEntry(OutgoingKind.ReliableFrame, messageId, data, -1, 0, -1, memberStart, memberCount);
    }
}
