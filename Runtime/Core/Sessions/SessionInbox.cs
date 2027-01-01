using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Networking.Sessions
{
    internal sealed class SessionInbox
    {
        private readonly SessionProtocol protocol;
        private readonly MessageDispatcher dispatcher;
        private readonly BundleReader reader;
        private readonly Action<ulong, int> entryDropped;
        private ReliableAck ack = new ReliableAck();
        private PeerLeave leave = new PeerLeave();
        private FragmentStart fragmentStart = new FragmentStart();
        private FragmentPart fragmentPart = new FragmentPart();
        private SessionClose close = new SessionClose();
        private PeerTransfer transfer = new PeerTransfer();
        private ObjectFrame objectFrame = new ObjectFrame();
        private readonly List<ReceivedUnit> units = new List<ReceivedUnit>();
        private readonly List<ObjectFrameItem> frameItems = new List<ObjectFrameItem>();
        private ReliableObjectFrame reliableFrame = new ReliableObjectFrame();
        private ReliableObjectFrame countedFrame = new ReliableObjectFrame();
        private readonly List<ObjectFrameItem> pendingItems = new List<ObjectFrameItem>();
        private readonly List<ObjectFrameItem> countedItems = new List<ObjectFrameItem>();
        private ReadOnlyMemory<byte> pendingData;
        private uint pendingMessageId;
        private int pendingNext;
        private byte[] rebuilt = new byte[256];
        private int rebuiltLength;
        private bool leaving;
        private bool closed;
        private SessionCloseReason closeReason;
        private bool acceptsTransfer;
        private bool transferred;
        private bool violated;
        private bool refused;
        private bool accepts;
        private uint acceptanceId;
        private Func<bool> accepted;
        private uint failedMessageId;
        private Exception failure;
        private bool failureReported;
        private Func<ulong, uint, Exception, bool> keepsPeerAfter;

        public SessionInbox(SessionProtocol protocol, MessageDispatcher dispatcher, Action<ulong, int> entryDropped)
        {
            this.protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
            this.entryDropped = entryDropped ?? throw new ArgumentNullException(nameof(entryDropped));
            reader = new BundleReader(protocol.Bundle);
        }

        public int Count => units.Count;

        public bool HasFailed => failure != null || violated || refused;

        public bool IsClosed => closed || transferred;

        public bool Gated { get; set; }

        public TrafficStatistics Traffic { get; internal set; }

        public void SetAcceptance(uint messageId, Func<bool> onAccepted)
        {
            accepted = onAccepted ?? throw new ArgumentNullException(nameof(onAccepted));
            acceptanceId = messageId;
            accepts = true;
        }

        internal void KeepPeerWhen(Func<ulong, uint, Exception, bool> decide)
        {
            keepsPeerAfter = decide ?? throw new ArgumentNullException(nameof(decide));
        }

        public void AcceptTransfer()
        {
            acceptsTransfer = true;
        }

        public bool TryRead(uint messageId, ReadOnlyMemory<byte> payload, ReliableChannel reliable)
        {
            leaving = false;
            ClearPending();
            if (!reader.TryRead(messageId, payload))
            {
                return false;
            }

            for (int index = 0; index < reader.Count; index++)
            {
                if (!IsWellFormed(reader.MessageIdAt(index), reader.DataAt(index), reliable))
                {
                    reader.Release();
                    return false;
                }
            }

            units.Clear();
            rebuiltLength = 0;
            for (int index = 0; index < reader.Count; index++)
            {
                uint entryId = reader.MessageIdAt(index);
                ReadOnlyMemory<byte> entryData = reader.DataAt(index);
                if (protocol.Objects != null && entryId == protocol.Objects.Codec.MessageId)
                {
                    if (!AddFrame(entryData, reliable))
                    {
                        units.Clear();
                        reader.Release();
                        return false;
                    }

                    continue;
                }

                units.Add(new ReceivedUnit(ReceivedKind.Entry, entryId, entryData, entryData.Length));
            }

            Traffic?.Received.AddBundle(payload.Length);
            return true;
        }

        public void Deliver(int index, ulong peerId, ReliableChannel reliable, TimeSpan now)
        {
            ReceivedUnit unit = units[index];
            uint messageId = unit.MessageId;
            ReadOnlyMemory<byte> data = unit.Data;
            int counted = unit.CountedLength;
            if (unit.Kind == ReceivedKind.FrameHeader)
            {
                Traffic?.Received.Add(TrafficKind.New, messageId, counted);
                return;
            }

            if (unit.Kind == ReceivedKind.DroppedFrame)
            {
                entryDropped(peerId, counted);
                return;
            }

            if (messageId == protocol.AckCodec.MessageId)
            {
                Traffic?.Received.Add(TrafficKind.Ack, messageId, data.Length);
                protocol.AckCodec.Decode(data, ref ack);
                reliable.OnAck(ack.Next, ack.Received, now);
                return;
            }

            if (messageId == protocol.LeaveCodec.MessageId)
            {
                Traffic?.Received.Add(TrafficKind.New, messageId, data.Length);
                if (Gated)
                {
                    refused = true;
                    return;
                }

                leaving = true;
                return;
            }

            if (!protocol.Channels.IsReliable(messageId))
            {
                Traffic?.Received.Add(TrafficKind.New, messageId, counted);
                Dispatch(peerId, messageId, data);
                return;
            }

            reliable.MarkReceived();
            ushort seq = SeqHeader.Read(data.Span);
            ReadOnlyMemory<byte> afterSeq = data.Slice(SeqHeader.Length);
            switch (reliable.Classify(seq))
            {
                case ReliableVerdict.Deliver:
                    CountArrival(messageId, afterSeq, counted);
                    reliable.Advance();
                    DeliverReliable(peerId, messageId, afterSeq, reliable);
                    break;
                case ReliableVerdict.Buffer:
                    CountArrival(messageId, afterSeq, counted);
                    reliable.Store(seq, messageId, afterSeq.Span);
                    break;
                case ReliableVerdict.Duplicate:
                    Traffic?.Received.Add(TrafficKind.Repeated, messageId, counted);
                    break;
            }
        }

        public bool DeliverNextBuffered(ulong peerId, ReliableChannel reliable)
        {
            if (pendingNext < pendingItems.Count)
            {
                DeliverPendingItem(peerId);
                return true;
            }

            if (!reliable.TryTakeNext(out uint messageId, out byte[] data))
            {
                return false;
            }

            DeliverReliable(peerId, messageId, data, reliable);
            return true;
        }

        public bool TakeFailure(out uint messageId, out Exception exception) => TakeFailure(out messageId, out exception, out _);

        internal bool TakeFailure(out uint messageId, out Exception exception, out bool reported)
        {
            messageId = failedMessageId;
            exception = failure;
            reported = failureReported;
            failure = null;
            failureReported = false;
            return exception != null;
        }

        public bool TakeRefusal()
        {
            bool taken = refused;
            refused = false;
            return taken;
        }

        public bool TakeViolation()
        {
            bool taken = violated;
            violated = false;
            return taken;
        }

        public bool TakeClose(out SessionCloseReason reason)
        {
            reason = closeReason;
            bool taken = closed;
            closed = false;
            closeReason = SessionCloseReason.Unspecified;
            return taken;
        }

        public bool TakeTransfer(out PeerTransfer target)
        {
            target = transfer;
            bool taken = transferred;
            transferred = false;
            return taken;
        }

        public bool TakeLeave()
        {
            bool taken = leaving;
            leaving = false;
            return taken;
        }

        public void Release()
        {
            ClearPending();
            units.Clear();
            reader.Release();
        }

        private bool AddFrame(ReadOnlyMemory<byte> data, ReliableChannel reliable)
        {
            if (!TryReadFrame(data, out bool isReliable))
            {
                units.Add(new ReceivedUnit(ReceivedKind.DroppedFrame, 0, default, data.Length));
                return true;
            }

            if (isReliable)
            {
                foreach (ObjectFrameItem item in frameItems)
                {
                    if (reliable.Classify(item.Seq) == ReliableVerdict.OutOfWindow)
                    {
                        return false;
                    }
                }
            }

            uint messageId = objectFrame.MessageId;
            bool raw = messageId == protocol.Objects.RawBytesMessageId;
            ReadOnlySpan<byte> items = objectFrame.Items.Span;
            units.Add(new ReceivedUnit(ReceivedKind.FrameHeader, protocol.Objects.Codec.MessageId, default, ObjectFraming.FrameHeaderLength));
            foreach (ObjectFrameItem item in frameItems)
            {
                int length = (isReliable ? SeqHeader.Length : 0) + ObjectHeader.UnreliableLength + (raw ? ObjectFraming.BytesLengthPrefix : 0) + item.BodyLength;
                if (rebuilt.Length - rebuiltLength < length)
                {
                    rebuilt = new byte[Math.Max(rebuilt.Length * 2, length)];
                    rebuiltLength = 0;
                }

                Span<byte> target = rebuilt.AsSpan(rebuiltLength, length);
                int position = 0;
                if (isReliable)
                {
                    SeqHeader.Write(target, item.Seq);
                    position += SeqHeader.Length;
                }

                ObjectHeader.WriteUnreliable(target.Slice(position), item.ObjectId, item.BehaviourIndex);
                position += ObjectHeader.UnreliableLength;
                if (raw)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(target.Slice(position), (uint)item.BodyLength);
                    position += ObjectFraming.BytesLengthPrefix;
                }

                items.Slice(item.BodyOffset, item.BodyLength).CopyTo(target.Slice(position));
                units.Add(new ReceivedUnit(ReceivedKind.Entry, messageId, new ReadOnlyMemory<byte>(rebuilt, rebuiltLength, length), item.Length));
                rebuiltLength += length;
            }

            return true;
        }

        private bool TryReadFrame(ReadOnlyMemory<byte> data, out bool isReliable)
        {
            isReliable = false;
            frameItems.Clear();
            try
            {
                protocol.Objects.Codec.Decode(data, ref objectFrame);
            }
            catch (MessageDecodeException)
            {
                return false;
            }

            if (!dispatcher.IsObjectMessage(objectFrame.MessageId))
            {
                return false;
            }

            isReliable = protocol.Channels.IsReliable(objectFrame.MessageId);
            ReadOnlySpan<byte> items = objectFrame.Items.Span;
            int offset = 0;
            uint previousObjectId = 0;
            while (offset < items.Length)
            {
                if (!ObjectFraming.TryReadItem(items, ref offset, isReliable, objectFrame.BodyLength, ref previousObjectId, out ObjectFrameItem item))
                {
                    frameItems.Clear();
                    return false;
                }

                frameItems.Add(item);
            }

            return frameItems.Count > 0;
        }

        private void DeliverReliable(ulong peerId, uint messageId, ReadOnlyMemory<byte> data, ReliableChannel reliable)
        {
            if (messageId == protocol.CloseCodec.MessageId)
            {
                protocol.CloseCodec.Decode(data, ref close);
                closed = true;
                closeReason = (SessionCloseReason)close.Reason;
                return;
            }

            if (acceptsTransfer && messageId == protocol.TransferCodec.MessageId)
            {
                ReceiveTransfer(peerId, data);
                return;
            }

            if (protocol.Objects != null && messageId == protocol.Objects.ReliableCodec.MessageId)
            {
                BeginReliableFrame(peerId, data);
                return;
            }

            if (!protocol.IsFragment(messageId))
            {
                Dispatch(peerId, messageId, data);
                return;
            }

            if (!Assemble(messageId, data, reliable.Fragments))
            {
                violated = true;
                return;
            }

            if (!reliable.Fragments.TryTake(out uint assembledId, out byte[] assembled))
            {
                return;
            }

            if (!IsAssembledWellFormed(assembledId, assembled))
            {
                violated = true;
                return;
            }

            Traffic?.Received.Add(TrafficKind.Split, assembledId, assembled.Length);
            Dispatch(peerId, assembledId, assembled);
        }

        private void BeginReliableFrame(ulong peerId, ReadOnlyMemory<byte> data)
        {
            ClearPending();
            if (!TryReadReliableFrame(data, ref reliableFrame, pendingItems))
            {
                pendingItems.Clear();
                entryDropped(peerId, data.Length + SeqHeader.Length);
                return;
            }

            pendingMessageId = reliableFrame.MessageId;
            pendingData = reliableFrame.Items;
        }

        private void DeliverPendingItem(ulong peerId)
        {
            ObjectFrameItem item = pendingItems[pendingNext++];
            bool raw = pendingMessageId == protocol.Objects.RawBytesMessageId;
            int length = ObjectHeader.UnreliableLength + (raw ? ObjectFraming.BytesLengthPrefix : 0) + item.BodyLength;
            if (rebuilt.Length - rebuiltLength < length)
            {
                rebuilt = new byte[Math.Max(rebuilt.Length * 2, length)];
                rebuiltLength = 0;
            }

            Span<byte> target = rebuilt.AsSpan(rebuiltLength, length);
            ObjectHeader.WriteUnreliable(target, item.ObjectId, item.BehaviourIndex);
            int position = ObjectHeader.UnreliableLength;
            if (raw)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(target.Slice(position), (uint)item.BodyLength);
                position += ObjectFraming.BytesLengthPrefix;
            }

            pendingData.Span.Slice(item.BodyOffset, item.BodyLength).CopyTo(target.Slice(position));
            var rebuiltData = new ReadOnlyMemory<byte>(rebuilt, rebuiltLength, length);
            rebuiltLength += length;
            uint messageId = pendingMessageId;
            if (pendingNext == pendingItems.Count)
            {
                ClearPending();
            }

            Dispatch(peerId, messageId, rebuiltData);
        }

        private void ClearPending()
        {
            pendingItems.Clear();
            pendingNext = 0;
            pendingData = default;
            pendingMessageId = 0;
        }

        private bool TryReadReliableFrame(ReadOnlyMemory<byte> data, ref ReliableObjectFrame target, List<ObjectFrameItem> into)
        {
            into.Clear();
            try
            {
                protocol.Objects.ReliableCodec.Decode(data, ref target);
            }
            catch (MessageDecodeException)
            {
                return false;
            }

            if (!dispatcher.IsObjectMessage(target.MessageId) || !protocol.Channels.IsReliable(target.MessageId))
            {
                return false;
            }

            ReadOnlySpan<byte> frameItemsData = target.Items.Span;
            int offset = 0;
            uint previousObjectId = 0;
            while (offset < frameItemsData.Length)
            {
                if (!ObjectFraming.TryReadItem(frameItemsData, ref offset, false, target.BodyLength, ref previousObjectId, out ObjectFrameItem item))
                {
                    into.Clear();
                    return false;
                }

                into.Add(item);
            }

            return into.Count > 0;
        }

        private void CountArrival(uint messageId, ReadOnlyMemory<byte> afterSeq, int counted)
        {
            if (Traffic == null)
            {
                return;
            }

            if (protocol.Objects == null || messageId != protocol.Objects.ReliableCodec.MessageId
                || !TryReadReliableFrame(afterSeq, ref countedFrame, countedItems))
            {
                Traffic.Received.Add(ArrivalKindOf(messageId), messageId, counted);
                return;
            }

            Traffic.Received.Add(TrafficKind.New, messageId, SeqHeader.Length + ObjectFraming.FrameHeaderLength);
            foreach (ObjectFrameItem item in countedItems)
            {
                Traffic.Received.Add(TrafficKind.New, countedFrame.MessageId, item.Length);
            }

            countedFrame.Items = default;
            countedItems.Clear();
        }

        private TrafficKind ArrivalKindOf(uint messageId) =>
            protocol.IsFragment(messageId) ? TrafficKind.Fragment : TrafficKind.New;

        private void ReceiveTransfer(ulong peerId, ReadOnlyMemory<byte> data)
        {
            if (Gated)
            {
                refused = true;
                return;
            }

            try
            {
                protocol.TransferCodec.Decode(data, ref transfer);
                transfer.Ticket = transfer.Ticket.ToArray();
                transfer.Connection = transfer.Connection.ToArray();
                transferred = true;
            }
            catch (MessageDecodeException)
            {
                entryDropped(peerId, data.Length + SeqHeader.Length);
            }
        }

        private bool Assemble(uint messageId, ReadOnlyMemory<byte> data, FragmentAssembler fragments)
        {
            try
            {
                if (messageId == protocol.FragmentStartCodec.MessageId)
                {
                    protocol.FragmentStartCodec.Decode(data, ref fragmentStart);
                    bool started = fragments.Start(fragmentStart.MessageId, fragmentStart.Length, fragmentStart.Data.Span);
                    fragmentStart.Data = default;
                    return started;
                }

                protocol.FragmentPartCodec.Decode(data, ref fragmentPart);
                bool appended = fragments.Append(fragmentPart.Data.Span);
                fragmentPart.Data = default;
                return appended;
            }
            catch (MessageDecodeException)
            {
                return false;
            }
        }

        private bool IsAssembledWellFormed(uint messageId, byte[] data) =>
            protocol.Channels.IsReliable(messageId)
            && !protocol.IsFragment(messageId)
            && data.Length >= (dispatcher.IsObjectMessage(messageId) ? ObjectHeader.UnreliableLength : 0);

        private void Dispatch(ulong peerId, uint messageId, ReadOnlyMemory<byte> data)
        {
            bool authenticating = false;
            if (Gated)
            {
                authenticating = dispatcher.IsAuthenticationMessage(messageId);
                if (!authenticating)
                {
                    if (!accepts || messageId != acceptanceId)
                    {
                        refused = true;
                        return;
                    }

                    Gated = false;
                    if (!accepted())
                    {
                        return;
                    }
                }
            }

            try
            {
                if (authenticating)
                {
                    dispatcher.DispatchAuthentication(peerId, messageId, data);
                }
                else
                {
                    dispatcher.Dispatch(peerId, messageId, data);
                }
            }
            catch (MessageDecodeException)
            {
                entryDropped(peerId, data.Length + (protocol.Channels.IsReliable(messageId) ? SeqHeader.Length : 0));
            }
            catch (Exception exception)
            {
                bool decides = !authenticating && keepsPeerAfter != null;
                if (decides && keepsPeerAfter(peerId, messageId, exception))
                {
                    return;
                }

                failedMessageId = messageId;
                failure = exception;
                failureReported = decides;
            }
        }

        private enum ReceivedKind
        {
            Entry,
            FrameHeader,
            DroppedFrame,
        }

        private readonly struct ReceivedUnit
        {
            public ReceivedUnit(ReceivedKind kind, uint messageId, ReadOnlyMemory<byte> data, int countedLength)
            {
                Kind = kind;
                MessageId = messageId;
                Data = data;
                CountedLength = countedLength;
            }

            public ReceivedKind Kind { get; }

            public uint MessageId { get; }

            public ReadOnlyMemory<byte> Data { get; }

            public int CountedLength { get; }
        }

        private bool IsWellFormed(uint messageId, ReadOnlyMemory<byte> data, ReliableChannel reliable)
        {
            if (messageId == protocol.AckCodec.MessageId)
            {
                try
                {
                    protocol.AckCodec.Decode(data, ref ack);
                    return true;
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            if (messageId == protocol.LeaveCodec.MessageId)
            {
                try
                {
                    protocol.LeaveCodec.Decode(data, ref leave);
                    return true;
                }
                catch (MessageDecodeException)
                {
                    return false;
                }
            }

            bool isReliable = protocol.Channels.IsReliable(messageId);
            int headerLength = (isReliable ? SeqHeader.Length : 0)
                + (dispatcher.IsObjectMessage(messageId) ? ObjectHeader.UnreliableLength : 0);
            if (data.Length < headerLength)
            {
                return false;
            }

            return !isReliable || reliable.Classify(SeqHeader.Read(data.Span)) != ReliableVerdict.OutOfWindow;
        }
    }
}
