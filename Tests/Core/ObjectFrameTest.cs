using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ObjectFrameTest
    {
        private const uint MoveId = 0x2000_0010;
        private const uint HitId = 0x2000_0011;
        private const uint DeltaId = 0x2000_0012;
        private const uint ChatId = 0x2000_0013;
        private const uint PingId = 0x2000_0014;

        private static Schema LinkSchema() =>
            new Schema(0xCAFE, new[] { MoveId, HitId, DeltaId, ChatId, PingId }
                .Select(id => new MessageSchema(id, id, new ulong[] { id }))
                .ToArray());

        private sealed class Link
        {
            public readonly SessionOutbox Outbox;
            public readonly SessionInbox Inbox;
            public readonly ReliableChannel Receiving = new ReliableChannel(1024);
            public readonly List<string> Received = new List<string>();
            public readonly List<int> Dropped = new List<int>();
            public readonly List<SendDroppedArgs> SendDropped = new List<SendDroppedArgs>();
            public readonly List<List<BundleEntry>> Bundles = new List<List<BundleEntry>>();
            public readonly TrafficStatistics Sent = new TrafficStatistics(null);
            public readonly TrafficStatistics Arrived = new TrafficStatistics(null);
            public TimeSpan Now = TimeSpan.FromSeconds(10);

            public Link(int frameBudget = FomoxaWire.MaxDataFrameSize, int window = 1024)
            {
                var channels = new MessageChannels();
                channels.Set(HitId, Channel.ReliableOrdered);
                channels.Set(ChatId, Channel.ReliableOrdered);
                SessionProtocol protocol = TestBundles.Protocol(channels, frameBudget);
                protocol.Objects = new ObjectFraming(ObjectFrameNetAdapter.Instance, ReliableObjectFrameNetAdapter.Instance, DeltaId);
                var dispatcher = new MessageDispatcher(LinkSchema());
                foreach (uint id in new[] { MoveId, HitId, DeltaId })
                {
                    uint messageId = id;
                    dispatcher.RegisterObject(messageId, (peerId, objectId, behaviourIndex, body) =>
                        Received.Add($"{NameOf(messageId)} {objectId}/{behaviourIndex} {string.Join(",", body.ToArray())}"));
                }

                foreach (uint id in new[] { ChatId, PingId })
                {
                    uint messageId = id;
                    dispatcher.Register(messageId, (peerId, payload) =>
                        Received.Add($"{NameOf(messageId)} {payload.Length}"));
                }

                Outbox = new SessionOutbox(new OutgoingQueue(256, 1 << 20), protocol, new ReliableChannel(window)) { Traffic = Sent };
                Inbox = new SessionInbox(protocol, dispatcher, (peerId, length) => Dropped.Add(length)) { Traffic = Arrived };
            }

            public void Object(uint messageId, uint objectId, params byte[] body) => Indexed(messageId, objectId, 0, body);

            public void Indexed(uint messageId, uint objectId, byte behaviourIndex, params byte[] body) =>
                Assert.AreEqual(EnqueueResult.Queued, Outbox.EnqueueToObject(messageId, objectId, behaviourIndex, body));

            public void Plain(uint messageId, int length) =>
                Assert.AreEqual(EnqueueResult.Queued, Outbox.Enqueue(messageId, new byte[length]));

            public void Flush(Func<int, List<BundleEntry>, SendStatus> status = null, Func<int, bool> arrives = null)
            {
                Outbox.Flush((messageId, payload) =>
                {
                    int index = Bundles.Count;
                    byte[] copy = payload.ToArray();
                    List<BundleEntry> entries = Entries(messageId, copy);
                    SendStatus result = status?.Invoke(index, entries) ?? SendStatus.Sent;
                    if (result != SendStatus.Sent)
                    {
                        return result;
                    }

                    Assert.LessOrEqual(FomoxaWire.DataFrameHeaderSize + payload.Length, Outbox.FrameBudget);
                    Bundles.Add(entries);
                    if (arrives?.Invoke(index) ?? true)
                    {
                        Receive(messageId, copy);
                    }

                    return SendStatus.Sent;
                }, Now, 1, SendDropped.Add);
            }

            public bool TryReceive(uint messageId, byte[] payload)
            {
                if (!Inbox.TryRead(messageId, payload, Receiving))
                {
                    return false;
                }

                for (int index = 0; index < Inbox.Count; index++)
                {
                    Inbox.Deliver(index, 1, Receiving, Now);
                    while (Inbox.DeliverNextBuffered(1, Receiving))
                    {
                    }
                }

                Inbox.Release();
                return true;
            }

            public void Receive(uint messageId, byte[] payload) => Assert.IsTrue(TryReceive(messageId, payload));

            public void ReceiveBundle(params BundleEntry[] entries)
            {
                var bundle = new MessageBundle();
                bundle.Entries.AddRange(entries);
                Receive(TestBundles.MessageId, MessageBundleNetAdapter.Instance.Encode(bundle).ToArray());
            }

            public List<BundleEntry> OnlyBundle()
            {
                Assert.AreEqual(1, Bundles.Count);
                return Bundles[0];
            }
        }

        private static string NameOf(uint messageId)
        {
            switch (messageId)
            {
                case MoveId:
                    return "Move";
                case HitId:
                    return "Hit";
                case DeltaId:
                    return "Delta";
                case ChatId:
                    return "Chat";
                default:
                    return "Ping";
            }
        }

        private static List<BundleEntry> Entries(uint frameMessageId, byte[] frame)
        {
            Assert.AreEqual(TestBundles.MessageId, frameMessageId);
            var bundle = new MessageBundle();
            MessageBundleNetAdapter.Instance.Decode(frame, ref bundle);
            return bundle.Entries.ConvertAll(entry => new BundleEntry { MessageId = entry.MessageId, Data = entry.Data.ToArray() });
        }

        private static uint[] IdsOf(List<BundleEntry> entries) => entries.ConvertAll(entry => entry.MessageId).ToArray();

        private static ObjectFrame FrameOf(BundleEntry entry)
        {
            Assert.AreEqual(TestBundles.ObjectFrameId, entry.MessageId);
            var frame = new ObjectFrame();
            ObjectFrameNetAdapter.Instance.Decode(entry.Data, ref frame);
            frame.Items = frame.Items.ToArray();
            return frame;
        }

        private static BundleEntry FrameEntry(uint messageId, ushort bodyLength, params byte[] items) =>
            new BundleEntry
            {
                MessageId = TestBundles.ObjectFrameId,
                Data = ObjectFrameNetAdapter.Instance.Encode(new ObjectFrame { MessageId = messageId, BodyLength = bodyLength, Items = items }).ToArray(),
            };

        private static ReliableObjectFrame ReliableFrameOf(BundleEntry entry, out ushort seq)
        {
            Assert.AreEqual(TestBundles.ReliableObjectFrameId, entry.MessageId);
            seq = BinaryPrimitives.ReadUInt16LittleEndian(entry.Data.Span);
            var frame = new ReliableObjectFrame();
            ReliableObjectFrameNetAdapter.Instance.Decode(entry.Data.Slice(SeqHeader.Length), ref frame);
            frame.Items = frame.Items.ToArray();
            return frame;
        }

        private static BundleEntry ReliableFrameEntry(ushort seq, uint messageId, ushort bodyLength, params byte[] items)
        {
            byte[] encoded = ReliableObjectFrameNetAdapter.Instance.Encode(new ReliableObjectFrame { MessageId = messageId, BodyLength = bodyLength, Items = items }).ToArray();
            var data = new byte[SeqHeader.Length + encoded.Length];
            SeqHeader.Write(data, seq);
            encoded.CopyTo(data, SeqHeader.Length);
            return new BundleEntry { MessageId = TestBundles.ReliableObjectFrameId, Data = data };
        }

        private static BundleEntry ChatEntry(ushort seq, int length)
        {
            var data = new byte[SeqHeader.Length + length];
            SeqHeader.Write(data, seq);
            return new BundleEntry { MessageId = ChatId, Data = data };
        }

        private static BundleEntry PingEntry(int length) => new BundleEntry { MessageId = PingId, Data = new byte[length] };

        private static MessageTraffic Row(TrafficDirection direction, uint messageId)
        {
            Assert.IsTrue(direction.Messages.TryGetValue(messageId, out MessageTraffic row), $"no row for message {messageId:X8}");
            return row;
        }

        [Test]
        public void ObjectMessagesOfOneIdShareOneFrameSortedByObjectId()
        {
            var link = new Link();
            link.Object(MoveId, 9, 1, 2);
            link.Object(MoveId, 3, 3, 4);
            link.Object(MoveId, 4, 5, 6);

            link.Flush();

            List<BundleEntry> entries = link.OnlyBundle();
            Assert.AreEqual(new[] { TestBundles.ObjectFrameId }, IdsOf(entries));
            ObjectFrame frame = FrameOf(entries[0]);
            Assert.AreEqual(MoveId, frame.MessageId);
            Assert.AreEqual(2, frame.BodyLength);
            Assert.AreEqual(new byte[] { 3, 0, 3, 4, 1, 0, 5, 6, 5, 0, 1, 2 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Move 3/0 3,4", "Move 4/0 5,6", "Move 9/0 1,2" }, link.Received);
            Assert.AreEqual(0, link.Dropped.Count);
        }

        [Test]
        public void SingleObjectMessageKeepsItsEntry()
        {
            var link = new Link();
            link.Indexed(MoveId, 7, 2, 1, 2);
            link.Plain(PingId, 1);

            link.Flush();

            List<BundleEntry> entries = link.OnlyBundle();
            Assert.AreEqual(new[] { MoveId, PingId }, IdsOf(entries));
            Assert.AreEqual(new byte[] { 7, 0, 0, 0, 2, 1, 2 }, entries[0].Data.ToArray());
            Assert.AreEqual(new[] { "Move 7/2 1,2", "Ping 1" }, link.Received);
        }

        [Test]
        public void UnreliableGroupIsAContiguousRunOfOneId()
        {
            var link = new Link();
            link.Object(MoveId, 1, 1);
            link.Object(MoveId, 2, 2);
            link.Plain(PingId, 1);
            link.Object(MoveId, 3, 3);
            link.Object(DeltaId, 4, 1, 0, 0, 0, 4);

            link.Flush();

            Assert.AreEqual(new[] { TestBundles.ObjectFrameId, PingId, MoveId, DeltaId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(new[] { "Move 1/0 1", "Move 2/0 2", "Ping 1", "Move 3/0 3", "Delta 4/0 1,0,0,0,4" }, link.Received);
        }

        [Test]
        public void ReliableGroupTakesEveryMessageOfItsIdAndKeepsSeqOrderOnDelivery()
        {
            var link = new Link();
            link.Object(HitId, 5, 1);
            link.Plain(ChatId, 3);
            link.Object(HitId, 2, 2);

            link.Flush();

            List<BundleEntry> entries = link.OnlyBundle();
            Assert.AreEqual(new[] { TestBundles.ObjectFrameId, ChatId }, IdsOf(entries));
            ObjectFrame frame = FrameOf(entries[0]);
            Assert.AreEqual(HitId, frame.MessageId);
            Assert.AreEqual(1, frame.BodyLength);
            Assert.AreEqual(new byte[] { 2, 0, 2, 0, 2, 0, 0, 3, 0, 1 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Hit 5/0 1", "Chat 3", "Hit 2/0 2" }, link.Received);
            Assert.AreEqual(3, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(0, link.Outbox.Queue.Count);
            Assert.AreEqual(3, link.Receiving.NextExpected);
        }

        [Test]
        public void DifferentBodyLengthsWriteALengthInEveryItem()
        {
            var link = new Link();
            link.Object(MoveId, 1, 7);
            link.Object(MoveId, 2, 8, 9, 10);

            link.Flush();

            ObjectFrame frame = FrameOf(link.OnlyBundle()[0]);
            Assert.AreEqual(ObjectFraming.VariableBodyLength, frame.BodyLength);
            Assert.AreEqual(new byte[] { 1, 0, 1, 0, 7, 1, 0, 3, 0, 8, 9, 10 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Move 1/0 7", "Move 2/0 8,9,10" }, link.Received);
        }

        [Test]
        public void FarObjectIdIsWrittenInFullAndBehaviourIndexOnlyWhenNotZero()
        {
            var link = new Link();
            link.Object(MoveId, 1, 7);
            link.Indexed(MoveId, 1000, 3, 8);

            link.Flush();

            ObjectFrame frame = FrameOf(link.OnlyBundle()[0]);
            Assert.AreEqual(new byte[] { 1, 0, 7, 0, 0xE8, 0x03, 0, 0, 1, 3, 8 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Move 1/0 7", "Move 1000/3 8" }, link.Received);
        }

        [Test]
        public void RawBytesBodyTravelsWithoutItsLengthPrefix()
        {
            var link = new Link();
            link.Object(DeltaId, 1, 2, 0, 0, 0, 5, 6);
            link.Object(DeltaId, 2, 2, 0, 0, 0, 7, 8);

            link.Flush();

            ObjectFrame frame = FrameOf(link.OnlyBundle()[0]);
            Assert.AreEqual(2, frame.BodyLength);
            Assert.AreEqual(new byte[] { 1, 0, 5, 6, 1, 0, 7, 8 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Delta 1/0 2,0,0,0,5,6", "Delta 2/0 2,0,0,0,7,8" }, link.Received);
        }

        [Test]
        public void RawBytesBodyWithAWrongLengthPrefixKeepsItsEntry()
        {
            var link = new Link();
            link.Object(DeltaId, 1, 9, 0, 0, 0, 5, 6);
            link.Object(DeltaId, 2, 2, 0, 0, 0, 7, 8);

            link.Flush();

            Assert.AreEqual(new[] { DeltaId, DeltaId }, IdsOf(link.OnlyBundle()));
        }

        [Test]
        public void FrameBudgetSplitsAGroupIntoFramesThatEachStepFromZero()
        {
            var link = new Link(BundleFormat.MinFrameBudget + 40);
            for (uint objectId = 1; objectId <= 30; objectId++)
            {
                link.Object(MoveId, objectId, (byte)objectId, 0, 0, 0);
            }

            link.Flush();

            var frames = link.Bundles.SelectMany(entries => entries).Select(FrameOf).ToList();
            Assert.Greater(frames.Count, 1);
            uint first = 1;
            foreach (ObjectFrame frame in frames)
            {
                Assert.AreEqual(4, frame.BodyLength);
                Assert.AreEqual(first, frame.Items.Span[0]);
                first += (uint)(frame.Items.Length / 6);
            }

            Assert.AreEqual(31, first);
            Assert.AreEqual(30, link.Received.Count);
            Assert.AreEqual("Move 30/0 30,0,0,0", link.Received[29]);
        }

        [Test]
        public void UnsentReliableMessageBeforeASentOneIsTrackedAndRepeatedNextFlush()
        {
            const int FrameBudget = 1200;
            var link = new Link(FrameBudget);
            int chatLength = TestBundles.Format(FrameBudget).PayloadBudget - BundleFormat.BundleOverhead - BundleFormat.EntryOverhead - SeqHeader.Length - 40;
            link.Object(HitId, 1, new byte[100]);
            link.Plain(ChatId, chatLength);
            link.Object(HitId, 2, new byte[100]);

            link.Flush((index, entries) => index == 0 ? SendStatus.Sent : SendStatus.Congested);

            Assert.AreEqual(new[] { TestBundles.ObjectFrameId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(0, link.Outbox.Queue.Count);
            Assert.AreEqual(3, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(1, link.Received.Count);
            Assert.AreEqual(1, link.Receiving.BufferedCount);

            link.Now += TimeSpan.FromMilliseconds(1);
            link.Flush();

            Assert.AreEqual(new[] { ChatId }, IdsOf(link.Bundles[1]));
            Assert.AreEqual(2, link.Bundles.Count);
            Assert.AreEqual(new[] { "Hit 1/0 " + string.Join(",", new byte[100]), $"Chat {chatLength}", "Hit 2/0 " + string.Join(",", new byte[100]) }, link.Received);
            Assert.AreEqual(1, Row(link.Sent.Sent, ChatId).Repeated.Count);
            Assert.AreEqual(0, Row(link.Sent.Sent, ChatId).New.Count);
        }

        [Test]
        public void UnreliableMessageTooLargeForABundleOfOneBetweenGroupMembersIsDroppedAndReported()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Plain(PingId, 3);
            link.Object(HitId, 2, 2);

            link.Flush((index, entries) => entries.Exists(entry => entry.MessageId == PingId) ? SendStatus.TooLarge : SendStatus.Sent);

            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(1, link.SendDropped.Count);
            Assert.AreEqual(PingId, link.SendDropped[0].MessageId);
            Assert.AreEqual(3, link.SendDropped[0].PayloadLength);
            Assert.AreEqual(0, link.Outbox.Queue.Count);
            Assert.AreEqual(new[] { "Hit 1/0 1", "Hit 2/0 2" }, link.Received);
        }

        [Test]
        public void ReliableMessageTooLargeAfterALaterSeqWasSentKeepsItsSeqAndStopsTheFlush()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Plain(ChatId, 3);
            link.Object(HitId, 2, 2);
            link.Plain(PingId, 1);

            link.Flush((index, entries) => entries.Exists(entry => entry.MessageId == ChatId) ? SendStatus.TooLarge : SendStatus.Sent);

            Assert.AreEqual(new[] { TestBundles.ObjectFrameId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(0, link.SendDropped.Count);
            Assert.AreEqual(3, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(1, link.Outbox.Queue.Count);
            Assert.AreEqual(new[] { "Hit 1/0 1" }, link.Received);
            Assert.AreEqual(1, link.Receiving.BufferedCount);
        }

        [Test]
        public void LostItemsOfAPerItemFrameAreRepeatedAsTheirOwnEntries()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Plain(ChatId, 3);
            link.Object(HitId, 2, 2);

            link.Flush(arrives: index => false);
            link.Now += ReliableChannel.MaxRto;
            link.Flush();

            Assert.AreEqual(new[] { TestBundles.ObjectFrameId, ChatId }, IdsOf(link.Bundles[0]));
            Assert.AreEqual(new[] { HitId, ChatId, HitId }, IdsOf(link.Bundles[1]));
            Assert.AreEqual(new[] { "Hit 1/0 1", "Chat 3", "Hit 2/0 2" }, link.Received);
        }

        [Test]
        public void ContiguousReliableRunSharesOneSeqAndKeepsQueueOrder()
        {
            var link = new Link();
            link.Object(HitId, 9, 1);
            link.Object(HitId, 3, 2);
            link.Object(HitId, 4, 3);

            link.Flush();

            List<BundleEntry> entries = link.OnlyBundle();
            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId }, IdsOf(entries));
            ReliableObjectFrame frame = ReliableFrameOf(entries[0], out ushort seq);
            Assert.AreEqual(0, seq);
            Assert.AreEqual(HitId, frame.MessageId);
            Assert.AreEqual(1, frame.BodyLength);
            Assert.AreEqual(new byte[] { 9, 0, 1, 0, 3, 0, 0, 0, 0, 2, 1, 0, 3 }, frame.Items.ToArray());
            Assert.AreEqual(new[] { "Hit 9/0 1", "Hit 3/0 2", "Hit 4/0 3" }, link.Received);
            Assert.AreEqual(1, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(1, link.Outbox.Reliable.NextSendSeq);
            Assert.AreEqual(1, link.Receiving.NextExpected);
            Assert.AreEqual(0, link.Outbox.Queue.Count);
        }

        [Test]
        public void RunsTakeOneSeqAndTheRestOfTheGroupKeepsASeqPerItem()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Object(HitId, 2, 2);
            link.Plain(ChatId, 3);
            link.Object(HitId, 3, 3);
            link.Plain(ChatId, 4);
            link.Object(HitId, 4, 4);

            link.Flush();

            List<BundleEntry> entries = link.OnlyBundle();
            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId, ChatId, TestBundles.ObjectFrameId, ChatId }, IdsOf(entries));
            ReliableFrameOf(entries[0], out ushort runSeq);
            Assert.AreEqual(0, runSeq);
            Assert.AreEqual(1, BinaryPrimitives.ReadUInt16LittleEndian(entries[1].Data.Span));
            ObjectFrame rest = FrameOf(entries[2]);
            Assert.AreEqual(new byte[] { 2, 0, 3, 0, 3, 4, 0, 1, 0, 4 }, rest.Items.ToArray());
            Assert.AreEqual(3, BinaryPrimitives.ReadUInt16LittleEndian(entries[3].Data.Span));
            Assert.AreEqual(new[] { "Hit 1/0 1", "Hit 2/0 2", "Chat 3", "Hit 3/0 3", "Chat 4", "Hit 4/0 4" }, link.Received);
            Assert.AreEqual(5, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(5, link.Receiving.NextExpected);
        }

        [Test]
        public void UnreliableMessagesBetweenRunMembersDoNotCutTheRun()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Plain(PingId, 2);
            link.Object(HitId, 2, 2);

            link.Flush();

            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId, PingId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(new[] { "Hit 1/0 1", "Hit 2/0 2", "Ping 2" }, link.Received);
            Assert.AreEqual(1, link.Outbox.Reliable.InFlightCount);
        }

        [Test]
        public void FrameBudgetSplitsARunIntoFramesThatEachTakeASeq()
        {
            var link = new Link(BundleFormat.MinFrameBudget + 40);
            for (uint objectId = 1; objectId <= 30; objectId++)
            {
                link.Object(HitId, objectId, (byte)objectId, 0, 0, 0);
            }

            link.Flush();

            List<BundleEntry> sent = link.Bundles.SelectMany(entries => entries).ToList();
            Assert.Greater(sent.Count, 1);
            int items = 0;
            for (int index = 0; index < sent.Count; index++)
            {
                if (sent[index].MessageId == HitId)
                {
                    Assert.AreEqual(index, BinaryPrimitives.ReadUInt16LittleEndian(sent[index].Data.Span));
                    items++;
                    continue;
                }

                ReliableObjectFrame frame = ReliableFrameOf(sent[index], out ushort seq);
                Assert.AreEqual(index, seq);
                Assert.AreEqual(items + 1, frame.Items.Span[0]);
                items += frame.Items.Length / 6;
            }

            Assert.AreEqual(30, items);
            Assert.AreEqual(sent.Count, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(30, link.Received.Count);
            Assert.AreEqual("Hit 30/0 30,0,0,0", link.Received[29]);
        }

        [Test]
        public void SendWindowCountsARunAsOneSeq()
        {
            var link = new Link(window: 2);
            for (uint objectId = 1; objectId <= 5; objectId++)
            {
                link.Object(HitId, objectId, (byte)objectId);
            }

            link.Plain(ChatId, 1);
            link.Plain(ChatId, 2);

            link.Flush();

            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId, ChatId }, IdsOf(link.OnlyBundle()));
            Assert.AreEqual(2, link.Outbox.Reliable.InFlightCount);
            Assert.AreEqual(1, link.Outbox.Queue.Count);
            Assert.AreEqual(6, link.Received.Count);
        }

        [Test]
        public void LostReliableFrameIsRepeatedWithTheSameBytes()
        {
            var link = new Link();
            link.Object(HitId, 1, 1);
            link.Object(HitId, 2, 2);

            link.Flush(arrives: index => false);
            link.Now += ReliableChannel.MaxRto;
            link.Flush();

            Assert.AreEqual(2, link.Bundles.Count);
            Assert.AreEqual(new[] { TestBundles.ReliableObjectFrameId }, IdsOf(link.Bundles[1]));
            Assert.AreEqual(link.Bundles[0][0].Data.ToArray(), link.Bundles[1][0].Data.ToArray());
            Assert.AreEqual(new[] { "Hit 1/0 1", "Hit 2/0 2" }, link.Received);
            Assert.AreEqual(1, Row(link.Sent.Sent, TestBundles.ReliableObjectFrameId).Repeated.Count);
            Assert.AreEqual(link.Bundles[1][0].Data.Length, Row(link.Sent.Sent, TestBundles.ReliableObjectFrameId).Repeated.Bytes);
            Assert.AreEqual(2, Row(link.Sent.Sent, HitId).New.Count);
            Assert.AreEqual(1, link.Outbox.Reliable.InFlightCount);
        }

        [Test]
        public void TrafficCountsReliableFrameItemsUnderTheirOwnIdAndSeqWithTheFrameHeader()
        {
            var link = new Link();
            link.Object(HitId, 1, 1, 2);
            link.Object(HitId, 2, 3, 4);
            link.Object(HitId, 3, 5, 6);

            link.Flush();

            foreach (TrafficDirection direction in new[] { link.Sent.Sent, link.Arrived.Received })
            {
                Assert.AreEqual(3, Row(direction, HitId).New.Count);
                Assert.AreEqual(12, Row(direction, HitId).New.Bytes);
                Assert.AreEqual(1, Row(direction, TestBundles.ReliableObjectFrameId).New.Count);
                Assert.AreEqual(SeqHeader.Length + ObjectFraming.FrameHeaderLength, Row(direction, TestBundles.ReliableObjectFrameId).New.Bytes);
            }
        }

        [Test]
        public void DuplicateReliableFrameIsCountedUnderItsOwnIdAndNotDeliveredAgain()
        {
            var link = new Link();
            BundleEntry frame = ReliableFrameEntry(0, HitId, 1, 1, 0, 7, 1, 0, 8);

            link.ReceiveBundle(frame);
            link.ReceiveBundle(frame);

            Assert.AreEqual(new[] { "Hit 1/0 7", "Hit 2/0 8" }, link.Received);
            Assert.AreEqual(1, Row(link.Arrived.Received, TestBundles.ReliableObjectFrameId).Repeated.Count);
            Assert.AreEqual(frame.Data.Length, Row(link.Arrived.Received, TestBundles.ReliableObjectFrameId).Repeated.Bytes);
            Assert.AreEqual(2, Row(link.Arrived.Received, HitId).New.Count);
        }

        [Test]
        public void ReliableFrameAheadOfTheNextSeqIsBufferedThenDeliveredInOrder()
        {
            var link = new Link();

            link.ReceiveBundle(ReliableFrameEntry(1, HitId, 1, 1, 0, 7, 1, 0, 8));
            Assert.AreEqual(0, link.Received.Count);
            link.ReceiveBundle(ChatEntry(0, 3));

            Assert.AreEqual(new[] { "Chat 3", "Hit 1/0 7", "Hit 2/0 8" }, link.Received);
            Assert.AreEqual(2, link.Receiving.NextExpected);
        }

        [TestCase("undecodable")]
        [TestCase("not an object message")]
        [TestCase("unreliable object message")]
        [TestCase("empty")]
        [TestCase("cut item")]
        [TestCase("reserved flag")]
        public void MalformedReliableFrameIsDroppedAndItsSeqIsConsumed(string fault)
        {
            var link = new Link();
            BundleEntry frame;
            switch (fault)
            {
                case "undecodable":
                    frame = new BundleEntry { MessageId = TestBundles.ReliableObjectFrameId, Data = new byte[] { 0, 0, 1, 2, 3 } };
                    break;
                case "not an object message":
                    frame = ReliableFrameEntry(0, ChatId, 1, 1, 0, 7, 1, 0, 8);
                    break;
                case "unreliable object message":
                    frame = ReliableFrameEntry(0, MoveId, 1, 1, 0, 7, 1, 0, 8);
                    break;
                case "empty":
                    frame = ReliableFrameEntry(0, HitId, 1);
                    break;
                case "cut item":
                    frame = ReliableFrameEntry(0, HitId, 2, 1, 0, 7, 1, 0, 8);
                    break;
                default:
                    frame = ReliableFrameEntry(0, HitId, 1, 1, 0, 7, 1, 2, 8);
                    break;
            }

            link.ReceiveBundle(frame, ChatEntry(1, 3));

            Assert.AreEqual(new[] { "Chat 3" }, link.Received);
            Assert.AreEqual(new[] { frame.Data.Length }, link.Dropped);
            Assert.AreEqual(2, link.Receiving.NextExpected);
        }

        [Test]
        public void TrafficCountsItemsUnderTheirOwnIdAndTheFrameHeaderUnderObjectFrame()
        {
            var link = new Link();
            link.Object(MoveId, 1, 1, 2);
            link.Object(MoveId, 2, 3, 4);
            link.Object(MoveId, 3, 5, 6);

            link.Flush();

            foreach (TrafficDirection direction in new[] { link.Sent.Sent, link.Arrived.Received })
            {
                Assert.AreEqual(3, Row(direction, MoveId).New.Count);
                Assert.AreEqual(12, Row(direction, MoveId).New.Bytes);
                Assert.AreEqual(1, Row(direction, TestBundles.ObjectFrameId).New.Count);
                Assert.AreEqual(ObjectFraming.FrameHeaderLength, Row(direction, TestBundles.ObjectFrameId).New.Bytes);
            }
        }

        [TestCase("undecodable")]
        [TestCase("not an object message")]
        [TestCase("empty")]
        [TestCase("cut item")]
        [TestCase("reserved flag")]
        [TestCase("cut length")]
        public void MalformedFrameIsDroppedAndTheOtherEntriesAreDelivered(string fault)
        {
            var link = new Link();
            BundleEntry frame;
            switch (fault)
            {
                case "undecodable":
                    frame = new BundleEntry { MessageId = TestBundles.ObjectFrameId, Data = new byte[] { 1, 2, 3 } };
                    break;
                case "not an object message":
                    frame = FrameEntry(PingId, 1, 1, 0, 7, 1, 0, 8);
                    break;
                case "empty":
                    frame = FrameEntry(MoveId, 1);
                    break;
                case "cut item":
                    frame = FrameEntry(MoveId, 2, 1, 0, 7, 1, 0, 8);
                    break;
                case "reserved flag":
                    frame = FrameEntry(MoveId, 1, 1, 0, 7, 1, 2, 8);
                    break;
                default:
                    frame = FrameEntry(MoveId, ObjectFraming.VariableBodyLength, 1, 0, 1, 0, 7, 1, 0, 1);
                    break;
            }

            link.ReceiveBundle(PingEntry(1), frame, PingEntry(2));

            Assert.AreEqual(new[] { "Ping 1", "Ping 2" }, link.Received);
            Assert.AreEqual(new[] { frame.Data.Length }, link.Dropped);
        }

        [Test]
        public void HandBuiltFrameDeliversEveryItem()
        {
            var link = new Link();

            link.ReceiveBundle(FrameEntry(MoveId, 1, 4, 0, 7, 0, 0x00, 0x01, 0, 0, 1, 9, 8));

            Assert.AreEqual(new[] { "Move 4/0 7", "Move 256/9 8" }, link.Received);
            Assert.AreEqual(0, link.Dropped.Count);
        }

        [Test]
        public void ReliableItemOutsideTheWindowRejectsTheWholeBundle()
        {
            var link = new Link();
            var bundle = new MessageBundle();
            bundle.Entries.Add(PingEntry(1));
            bundle.Entries.Add(FrameEntry(HitId, 1, 0, 0, 1, 0, 7, 0x20, 0x4E, 1, 0, 8));

            Assert.IsFalse(link.TryReceive(TestBundles.MessageId, MessageBundleNetAdapter.Instance.Encode(bundle).ToArray()));
            Assert.AreEqual(0, link.Received.Count);
        }
    }
}
