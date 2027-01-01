using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Networking.Sessions
{
    internal sealed class SessionOutbox
    {
        private readonly OutgoingQueue queue;
        private readonly SessionProtocol protocol;
        private readonly ReliableChannel reliable;
        private readonly BundleFormat bundle;
        private readonly BundleWriter writer;
        private readonly List<OutgoingEntry> entries = new List<OutgoingEntry>();
        private readonly List<QueuedMessage> collected = new List<QueuedMessage>();
        private readonly List<OutgoingEntry> wire = new List<OutgoingEntry>();
        private readonly List<int> wireSource = new List<int>();
        private readonly List<int> frameMembers = new List<int>();
        private readonly List<int> frameMemberLengths = new List<int>();
        private readonly List<bool> sent = new List<bool>();
        private readonly List<bool> handled = new List<bool>();
        private readonly List<int> groupOf = new List<int>();
        private readonly List<FrameGroup> groups = new List<FrameGroup>();
        private readonly Stack<FrameGroup> spareGroups = new Stack<FrameGroup>();
        private readonly Dictionary<uint, int> reliableGroups = new Dictionary<uint, int>();
        private readonly List<ulong> order = new List<ulong>();
        private readonly ObjectFrame frame = new ObjectFrame();
        private readonly ReliableObjectFrame reliableFrame = new ReliableObjectFrame();
        private readonly List<int> runOf = new List<int>();
        private readonly List<FrameGroup> runs = new List<FrameGroup>();
        private readonly List<int> chunkOf = new List<int>();
        private readonly List<RunChunk> chunks = new List<RunChunk>();
        private readonly List<int> chunkMembers = new List<int>();
        private readonly List<bool> alone = new List<bool>();
        private byte[] items = new byte[256];
        private readonly ReliableAck ack = new ReliableAck();
        private readonly FragmentStart fragmentStart = new FragmentStart();
        private readonly FragmentPart fragmentPart = new FragmentPart();
        private readonly List<QueuedMessage> leftovers = new List<QueuedMessage>();
        private readonly List<QueuedMessage> held = new List<QueuedMessage>();
        private OutgoingQueue authentication;
        private bool gated;
        private byte[] splitting;
        private int splitOffset;

        public SessionOutbox(OutgoingQueue queue, SessionProtocol protocol, ReliableChannel reliable)
            : this(queue, protocol, reliable, protocol?.Bundle)
        {
        }

        public SessionOutbox(OutgoingQueue queue, SessionProtocol protocol, ReliableChannel reliable, BundleFormat bundle)
        {
            this.queue = queue ?? throw new ArgumentNullException(nameof(queue));
            this.protocol = protocol ?? throw new ArgumentNullException(nameof(protocol));
            this.reliable = reliable ?? throw new ArgumentNullException(nameof(reliable));
            this.bundle = bundle ?? throw new ArgumentNullException(nameof(bundle));
            writer = new BundleWriter(bundle);
            FrameBudget = bundle.FrameBudget;
        }

        public int FrameBudget { get; }

        public OutgoingQueue Queue => queue;

        public ReliableChannel Reliable => reliable;

        public bool IsGated => gated;

        public TrafficStatistics Traffic { get; internal set; }

        public int ActiveCount => Active?.Count ?? 0;

        private OutgoingQueue Active => gated ? authentication : queue;

        public EnqueueResult Enqueue(uint messageId, ReadOnlySpan<byte> payload) => Enqueue(queue, messageId, payload);

        public EnqueueResult EnqueueAuthentication(uint messageId, ReadOnlySpan<byte> payload) =>
            Enqueue(AuthenticationQueue(), messageId, payload);

        public EnqueueResult EnqueueActiveUnbounded(uint messageId, ReadOnlySpan<byte> payload) =>
            EnqueueUnbounded(gated ? AuthenticationQueue() : queue, messageId, payload);

        public void Gate()
        {
            gated = true;
        }

        public void OpenGate(bool keepLeftovers)
        {
            gated = false;
            if (authentication == null)
            {
                return;
            }

            leftovers.Clear();
            if (keepLeftovers)
            {
                authentication.MoveAllTo(leftovers);
            }
            else if (splitting != null && authentication.Count > 0 && ReferenceEquals(HeadOf(authentication).Payload, splitting))
            {
                leftovers.Add(HeadOf(authentication));
            }

            authentication = null;
            if (leftovers.Count == 0)
            {
                return;
            }

            held.Clear();
            queue.MoveAllTo(held);
            queue.AppendAll(leftovers);
            queue.AppendAll(held);
            leftovers.Clear();
            held.Clear();
        }

        public int Clear() => queue.Clear() + (authentication?.Clear() ?? 0);

        private OutgoingQueue AuthenticationQueue() =>
            authentication ??= new OutgoingQueue(queue.Capacity, queue.ByteCapacity);

        private EnqueueResult Enqueue(OutgoingQueue target, uint messageId, ReadOnlySpan<byte> payload)
        {
            bool isReliable = protocol.Channels.IsReliable(messageId);
            if (isReliable && CannotReassemble(SeqHeader.Length + payload.Length))
            {
                return EnqueueResult.TooLargeForReassembly;
            }

            Span<byte> header = stackalloc byte[SeqHeader.Length];
            return target.Enqueue(messageId, isReliable ? header : Span<byte>.Empty, payload);
        }

        public EnqueueResult EnqueueUnbounded(uint messageId, ReadOnlySpan<byte> payload) => EnqueueUnbounded(queue, messageId, payload);

        private EnqueueResult EnqueueUnbounded(OutgoingQueue target, uint messageId, ReadOnlySpan<byte> payload)
        {
            Span<byte> header = stackalloc byte[SeqHeader.Length];
            return target.EnqueueUnbounded(messageId, protocol.Channels.IsReliable(messageId) ? header : Span<byte>.Empty, payload);
        }

        public EnqueueResult EnqueueToObject(uint messageId, uint objectId, byte behaviourIndex, ReadOnlySpan<byte> body)
        {
            int seqLength = protocol.Channels.IsReliable(messageId) ? SeqHeader.Length : 0;
            if (seqLength > 0 && CannotReassemble(seqLength + ObjectHeader.UnreliableLength + body.Length))
            {
                return EnqueueResult.TooLargeForReassembly;
            }

            Span<byte> header = stackalloc byte[SeqHeader.Length + ObjectHeader.UnreliableLength];
            ObjectHeader.WriteUnreliable(header.Slice(seqLength), objectId, behaviourIndex);
            return queue.EnqueueToObject(messageId, header.Slice(0, seqLength + ObjectHeader.UnreliableLength), body);
        }

        public int Flush(MessageSender sender, TimeSpan now, ulong peerId, Action<SendDroppedArgs> dropped)
        {
            while (true)
            {
                Collect(now);
                FlushOutcome outcome = SendCollected(sender, now, peerId, dropped, out int discarded);
                if (outcome == FlushOutcome.Rebuild || (outcome == FlushOutcome.Drained && DropUnsplittableHead(peerId, dropped)))
                {
                    continue;
                }

                return discarded;
            }
        }

        private bool NeedsSplit(int dataLength) =>
            BundleFormat.BundleOverhead + BundleFormat.EntryOverhead + dataLength > bundle.PayloadBudget;

        private bool CannotReassemble(int dataLength) =>
            NeedsSplit(dataLength) && dataLength - SeqHeader.Length > Fragments.MaxLength;

        private bool IsUnsplittable(QueuedMessage message) =>
            protocol.Channels.IsReliable(message.MessageId) && CannotReassemble(message.Payload.Length);

        private void Collect(TimeSpan now)
        {
            entries.Clear();
            collected.Clear();
            if (reliable.AckPending)
            {
                reliable.WriteAck(ack);
                entries.Add(OutgoingEntry.Ack(protocol.AckCodec.MessageId, protocol.AckCodec.Encode(ack)));
            }

            reliable.CollectDue(now, entries);
            OutgoingQueue active = Active;
            if (active == null)
            {
                return;
            }

            int tentative = 0;
            bool runOpen = false;
            uint runMessageId = 0;
            int runChunkLength = 0;
            foreach (QueuedMessage message in active)
            {
                int queueIndex = collected.Count;
                collected.Add(message);
                if (!protocol.Channels.IsReliable(message.MessageId))
                {
                    entries.Add(OutgoingEntry.Queued(message.MessageId, message.Payload, queueIndex));
                    continue;
                }

                if (NeedsSplit(message.Payload.Length))
                {
                    runOpen = false;
                    if (IsUnsplittable(message) || !CollectFragments(message, queueIndex, ref tentative))
                    {
                        if (entries.Count == 0 || entries[entries.Count - 1].QueueIndex != queueIndex)
                        {
                            collected.RemoveAt(queueIndex);
                        }

                        break;
                    }

                    continue;
                }

                int runItemLength = RunItemLength(message);
                if (runOpen && runItemLength > 0 && message.MessageId == runMessageId && runChunkLength + runItemLength <= ReliableFrameDataLimit)
                {
                    runChunkLength += runItemLength;
                    entries.Add(OutgoingEntry.Queued(message.MessageId, message.Payload, queueIndex));
                    continue;
                }

                if (!reliable.CanSend(tentative))
                {
                    collected.RemoveAt(queueIndex);
                    break;
                }

                tentative++;
                runOpen = runItemLength > 0;
                runMessageId = message.MessageId;
                runChunkLength = runItemLength;
                entries.Add(OutgoingEntry.Queued(message.MessageId, message.Payload, queueIndex));
            }
        }

        private int RunItemLength(QueuedMessage message)
        {
            if (protocol.Objects == null || !message.ToObject
                || !TryBodyOf(message.MessageId, message.Payload, out ReadOnlySpan<byte> body)
                || !IsGroupableBody(message.MessageId, body))
            {
                return 0;
            }

            return ObjectFraming.MaxItemLength(body.Length);
        }

        private bool CollectFragments(QueuedMessage message, int queueIndex, ref int tentative)
        {
            ReadOnlyMemory<byte> content = message.Payload.AsMemory(SeqHeader.Length);
            int offset = ReferenceEquals(message.Payload, splitting) ? splitOffset : 0;
            int room = bundle.PayloadBudget - BundleFormat.BundleOverhead - BundleFormat.EntryOverhead - SeqHeader.Length;
            while (offset < content.Length)
            {
                if (!reliable.CanSend(tentative))
                {
                    return false;
                }

                IMessageCodec<FragmentStart> startCodec = protocol.FragmentStartCodec;
                IMessageCodec<FragmentPart> partCodec = protocol.FragmentPartCodec;
                ReadOnlyMemory<byte> encoded;
                uint fragmentId;
                int end;
                if (offset == 0)
                {
                    end = Math.Min(content.Length, room - Fragments.StartOverhead);
                    fragmentStart.MessageId = message.MessageId;
                    fragmentStart.Length = (uint)content.Length;
                    fragmentStart.Data = content.Slice(0, end);
                    encoded = startCodec.Encode(fragmentStart);
                    fragmentStart.Data = default;
                    fragmentId = startCodec.MessageId;
                }
                else
                {
                    end = Math.Min(content.Length, offset + room - Fragments.PartOverhead);
                    fragmentPart.Data = content.Slice(offset, end - offset);
                    encoded = partCodec.Encode(fragmentPart);
                    fragmentPart.Data = default;
                    fragmentId = partCodec.MessageId;
                }

                var data = new byte[SeqHeader.Length + encoded.Length];
                encoded.Span.CopyTo(data.AsSpan(SeqHeader.Length));
                tentative++;
                entries.Add(OutgoingEntry.Fragment(fragmentId, data, end, queueIndex));
                offset = end;
            }

            return true;
        }

        private FlushOutcome SendCollected(MessageSender sender, TimeSpan now, ulong peerId, Action<SendDroppedArgs> dropped, out int discarded)
        {
            BuildWire();
            FlushOutcome outcome = SendWire(sender, now, out discarded, out int tooLarge);
            if (Finish(now, tooLarge))
            {
                QueuedMessage message = collected[entries[tooLarge].QueueIndex];
                dropped?.Invoke(new SendDroppedArgs(peerId, message.MessageId, message.Payload.Length, SendStatus.TooLarge));
            }
            else if (tooLarge >= 0)
            {
                outcome = FlushOutcome.Stop;
            }

            if (outcome == FlushOutcome.Stop && discarded < 0)
            {
                discarded = Active?.Clear() ?? 0;
            }

            return outcome;
        }

        private FlushOutcome SendWire(MessageSender sender, TimeSpan now, out int discarded, out int tooLarge)
        {
            discarded = 0;
            tooLarge = -1;
            int start = 0;
            int maxEntries = int.MaxValue;
            while (start < wire.Count)
            {
                int count = writer.Fit(wire, start, maxEntries);
                ReadOnlyMemory<byte> written = writer.Write(wire, start, count);
                SendStatus status = sender(writer.MessageId, written.Span);
                switch (status)
                {
                    case SendStatus.Sent:
                        Traffic?.Sent.AddBundle(written.Length);
                        Commit(start, count, now);
                        start += count;
                        maxEntries = int.MaxValue;
                        continue;
                    case SendStatus.TooLarge when count > 1:
                        maxEntries = count / 2;
                        continue;
                    case SendStatus.TooLarge:
                        switch (wire[start].Kind)
                        {
                            case OutgoingKind.Ack:
                                reliable.AckSent();
                                start++;
                                maxEntries = int.MaxValue;
                                continue;
                            case OutgoingKind.Retransmit:
                            case OutgoingKind.Fragment:
                            case OutgoingKind.Frame:
                            case OutgoingKind.ReliableFrame:
                                return FlushOutcome.Stop;
                            default:
                                tooLarge = wireSource[start];
                                return FlushOutcome.Rebuild;
                        }
                    case SendStatus.Closed:
                        discarded = -1;
                        return FlushOutcome.Stop;
                    default:
                        return FlushOutcome.Stop;
                }
            }

            return FlushOutcome.Drained;
        }

        private bool DropUnsplittableHead(ulong peerId, Action<SendDroppedArgs> dropped)
        {
            if (ActiveCount == 0 || !IsUnsplittable(HeadOfQueue()))
            {
                return false;
            }

            Active.TryDropNext(out uint messageId, out int payloadLength);
            dropped?.Invoke(new SendDroppedArgs(peerId, messageId, payloadLength, SendStatus.TooLarge));
            return true;
        }

        private void Commit(int start, int count, TimeSpan now)
        {
            for (int index = start; index < start + count; index++)
            {
                OutgoingEntry entry = wire[index];
                switch (entry.Kind)
                {
                    case OutgoingKind.Ack:
                        Traffic?.Sent.Add(TrafficKind.Ack, entry.MessageId, entry.Data.Length);
                        reliable.AckSent();
                        break;
                    case OutgoingKind.Retransmit:
                        Traffic?.Sent.Add(TrafficKind.Repeated, entry.MessageId, entry.Data.Length);
                        reliable.MarkResent(entry.InFlightIndex, now);
                        break;
                    case OutgoingKind.Frame:
                    case OutgoingKind.ReliableFrame:
                        Traffic?.Sent.Add(TrafficKind.New, entry.MessageId, entry.Kind == OutgoingKind.Frame ? ObjectFraming.FrameHeaderLength : SeqHeader.Length + ObjectFraming.FrameHeaderLength);
                        for (int member = entry.MemberStart; member < entry.MemberStart + entry.MemberCount; member++)
                        {
                            int source = frameMembers[member];
                            Traffic?.Sent.Add(TrafficKind.New, entries[source].MessageId, frameMemberLengths[member]);
                            sent[source] = true;
                        }

                        break;
                    default:
                        Traffic?.Sent.Add(TrafficKindOf(entry.Kind), entry.MessageId, entry.Data.Length);
                        sent[wireSource[index]] = true;
                        break;
                }
            }
        }

        private bool Finish(TimeSpan now, int tooLarge)
        {
            int last = -1;
            for (int index = 0; index < entries.Count; index++)
            {
                if (entries[index].QueueIndex >= 0 && sent[index])
                {
                    last = index;
                }
            }

            bool dropsTooLarge = tooLarge >= 0 && (tooLarge > last || !protocol.Channels.IsReliable(entries[tooLarge].MessageId));
            if (last < 0 && !dropsTooLarge)
            {
                return false;
            }

            handled.Clear();
            for (int index = 0; index < collected.Count; index++)
            {
                handled.Add(false);
            }

            if (dropsTooLarge)
            {
                handled[entries[tooLarge].QueueIndex] = true;
            }

            for (int index = 0; index <= last; index++)
            {
                OutgoingEntry entry = entries[index];
                if (entry.QueueIndex < 0 || (dropsTooLarge && index == tooLarge))
                {
                    continue;
                }

                bool isReliable = entry.Kind == OutgoingKind.Fragment || protocol.Channels.IsReliable(entry.MessageId);
                int chunk = chunkOf.Count > index ? chunkOf[index] : -1;
                if (chunk >= 0)
                {
                    FinishChunk(chunks[chunk], index, now);
                    continue;
                }

                if (isReliable)
                {
                    if (sent[index])
                    {
                        reliable.Track(entry.MessageId, entry.Data, now);
                    }
                    else
                    {
                        reliable.TrackUnsent(entry.MessageId, entry.Data, now);
                    }
                }

                if (entry.Kind == OutgoingKind.Fragment)
                {
                    FinishFragment(entry);
                    continue;
                }

                handled[entry.QueueIndex] = isReliable || sent[index];
            }

            Active.Remove(handled);
            return dropsTooLarge;
        }

        private void FinishChunk(RunChunk chunk, int index, TimeSpan now)
        {
            if (chunkMembers[chunk.MemberStart] != index)
            {
                return;
            }

            if (sent[index])
            {
                reliable.Track(protocol.Objects.ReliableCodec.MessageId, chunk.Data, now);
            }
            else
            {
                reliable.TrackUnsent(protocol.Objects.ReliableCodec.MessageId, chunk.Data, now);
            }

            for (int member = chunk.MemberStart; member < chunk.MemberStart + chunk.MemberCount; member++)
            {
                handled[entries[chunkMembers[member]].QueueIndex] = true;
            }
        }

        private void FinishFragment(OutgoingEntry entry)
        {
            QueuedMessage message = collected[entry.QueueIndex];
            if (entry.SplitEnd < message.Payload.Length - SeqHeader.Length)
            {
                splitting = message.Payload;
                splitOffset = entry.SplitEnd;
                return;
            }

            handled[entry.QueueIndex] = true;
            splitting = null;
            splitOffset = 0;
            Traffic?.Sent.Add(TrafficKind.Split, message.MessageId, message.Payload.Length - SeqHeader.Length);
        }

        private void BuildWire()
        {
            wire.Clear();
            wireSource.Clear();
            frameMembers.Clear();
            frameMemberLengths.Clear();
            sent.Clear();
            for (int index = 0; index < entries.Count; index++)
            {
                sent.Add(false);
            }

            chunkOf.Clear();
            chunks.Clear();
            chunkMembers.Clear();
            if (protocol.Objects == null)
            {
                AssignSeqs();
                for (int index = 0; index < entries.Count; index++)
                {
                    AddPlain(index);
                }

                return;
            }

            FindRuns();
            ChunkRuns();
            AssignSeqs();
            GroupEntries();
            for (int index = 0; index < entries.Count; index++)
            {
                int chunk = chunkOf[index];
                if (chunk >= 0)
                {
                    if (chunkMembers[chunks[chunk].MemberStart] == index)
                    {
                        AddReliableChunk(chunk);
                    }

                    continue;
                }

                int group = groupOf[index];
                if (group < 0 || groups[group].Members.Count < 2)
                {
                    AddPlain(index);
                }
                else if (groups[group].Members[0] == index)
                {
                    AddFrames(groups[group]);
                }
            }

            ReleaseGroups();
        }

        private void FindRuns()
        {
            runOf.Clear();
            int lastReliable = -1;
            for (int index = 0; index < entries.Count; index++)
            {
                OutgoingEntry entry = entries[index];
                int run = -1;
                bool isReliable = entry.QueueIndex >= 0 && (entry.Kind == OutgoingKind.Fragment || protocol.Channels.IsReliable(entry.MessageId));
                if (isReliable && IsGroupable(entry))
                {
                    int previous = lastReliable >= 0 ? runOf[lastReliable] : -1;
                    run = previous >= 0 && runs[previous].MessageId == entry.MessageId ? previous : NewRun(entry.MessageId);
                    runs[run].Members.Add(index);
                }

                if (isReliable)
                {
                    lastReliable = index;
                }

                runOf.Add(run);
            }
        }

        private int NewRun(uint messageId)
        {
            FrameGroup run = spareGroups.Count > 0 ? spareGroups.Pop() : new FrameGroup();
            run.MessageId = messageId;
            run.Reliable = true;
            run.Members.Clear();
            runs.Add(run);
            return runs.Count - 1;
        }

        private void ChunkRuns()
        {
            alone.Clear();
            for (int index = 0; index < entries.Count; index++)
            {
                chunkOf.Add(-1);
                alone.Add(false);
            }

            foreach (FrameGroup run in runs)
            {
                if (run.Members.Count < 2)
                {
                    continue;
                }

                bool variable = !SameBodyLengths(run.Members, 0, run.Members.Count);
                int chunkStart = 0;
                int chunkLength = 0;
                uint previousObjectId = 0;
                for (int position = 0; position < run.Members.Count; position++)
                {
                    OutgoingEntry entry = entries[run.Members[position]];
                    int length = RunItemLengthOf(entry, previousObjectId, variable);
                    if (position > chunkStart && chunkLength + length > ReliableFrameDataLimit)
                    {
                        AddRunChunk(run, chunkStart, position);
                        chunkStart = position;
                        chunkLength = 0;
                        previousObjectId = 0;
                        length = RunItemLengthOf(entry, previousObjectId, variable);
                    }

                    chunkLength += length;
                    previousObjectId = ObjectIdOf(entry);
                }

                AddRunChunk(run, chunkStart, run.Members.Count);
            }

            foreach (FrameGroup run in runs)
            {
                spareGroups.Push(run);
            }

            runs.Clear();
        }

        private void AddRunChunk(FrameGroup run, int start, int end)
        {
            if (end - start < 2)
            {
                alone[run.Members[start]] = true;
                return;
            }

            int chunk = chunks.Count;
            chunks.Add(new RunChunk(run.MessageId, chunkMembers.Count, end - start));
            for (int position = start; position < end; position++)
            {
                chunkOf[run.Members[position]] = chunk;
                chunkMembers.Add(run.Members[position]);
            }
        }

        private void AssignSeqs()
        {
            int next = 0;
            for (int index = 0; index < entries.Count; index++)
            {
                OutgoingEntry entry = entries[index];
                if (entry.QueueIndex < 0 || (entry.Kind != OutgoingKind.Fragment && !protocol.Channels.IsReliable(entry.MessageId)))
                {
                    continue;
                }

                ushort seq = (ushort)(reliable.NextSendSeq + next);
                int chunk = chunkOf.Count > index ? chunkOf[index] : -1;
                if (chunk < 0)
                {
                    SeqHeader.Write(MemoryMarshal.AsMemory(entry.Data).Span, seq);
                    next++;
                }
                else if (chunkMembers[chunks[chunk].MemberStart] == index)
                {
                    chunks[chunk] = chunks[chunk].WithSeq(seq);
                    next++;
                }
            }
        }

        private void GroupEntries()
        {
            groupOf.Clear();
            int run = -1;
            for (int index = 0; index < entries.Count; index++)
            {
                OutgoingEntry entry = entries[index];
                int group = -1;
                if (chunkOf[index] < 0 && !alone[index] && IsGroupable(entry))
                {
                    if (protocol.Channels.IsReliable(entry.MessageId))
                    {
                        if (!reliableGroups.TryGetValue(entry.MessageId, out group))
                        {
                            group = NewGroup(entry.MessageId, true);
                            reliableGroups.Add(entry.MessageId, group);
                        }
                    }
                    else
                    {
                        group = run >= 0 && groups[run].MessageId == entry.MessageId ? run : NewGroup(entry.MessageId, false);
                    }

                    groups[group].Members.Add(index);
                }

                run = group >= 0 && !groups[group].Reliable ? group : (entry.QueueIndex >= 0 ? -1 : run);
                groupOf.Add(group);
            }
        }

        private bool IsGroupable(OutgoingEntry entry) =>
            entry.Kind == OutgoingKind.Queued
            && collected[entry.QueueIndex].ToObject
            && TryBodyOf(entry, out ReadOnlySpan<byte> body)
            && IsGroupableBody(entry.MessageId, body);

        private bool IsGroupableBody(uint messageId, ReadOnlySpan<byte> body)
        {
            if (body.Length >= ObjectFraming.VariableBodyLength)
            {
                return false;
            }

            int lengthAlone = ObjectFraming.ItemLength(protocol.Channels.IsReliable(messageId), 0, uint.MaxValue, 1, body.Length, true);
            return lengthAlone <= FrameDataLimit;
        }

        private ReadOnlySpan<byte> BodyOf(OutgoingEntry entry)
        {
            TryBodyOf(entry, out ReadOnlySpan<byte> body);
            return body;
        }

        private bool TryBodyOf(OutgoingEntry entry, out ReadOnlySpan<byte> body) => TryBodyOf(entry.MessageId, entry.Data.Span, out body);

        private bool TryBodyOf(uint messageId, ReadOnlySpan<byte> data, out ReadOnlySpan<byte> body)
        {
            int headerLength = (protocol.Channels.IsReliable(messageId) ? SeqHeader.Length : 0) + ObjectHeader.UnreliableLength;
            body = data.Slice(headerLength);
            if (messageId != protocol.Objects.RawBytesMessageId)
            {
                return true;
            }

            if (body.Length < ObjectFraming.BytesLengthPrefix
                || BinaryPrimitives.ReadUInt32LittleEndian(body) != (uint)(body.Length - ObjectFraming.BytesLengthPrefix))
            {
                return false;
            }

            body = body.Slice(ObjectFraming.BytesLengthPrefix);
            return true;
        }

        private int FrameDataLimit =>
            bundle.PayloadBudget - BundleFormat.BundleOverhead - BundleFormat.EntryOverhead - ObjectFraming.FrameHeaderLength;

        private int ReliableFrameDataLimit => FrameDataLimit - SeqHeader.Length;

        private void AddPlain(int index)
        {
            wire.Add(entries[index]);
            wireSource.Add(index);
        }

        private void AddFrames(FrameGroup group)
        {
            order.Clear();
            foreach (int member in group.Members)
            {
                order.Add(((ulong)ObjectIdOf(entries[member]) << 32) | (uint)member);
            }

            order.Sort();
            bool variable = !SameBodyLengths(0, order.Count);
            int chunkStart = 0;
            int chunkLength = 0;
            uint previousObjectId = 0;
            for (int position = 0; position < order.Count; position++)
            {
                OutgoingEntry entry = entries[(int)(uint)order[position]];
                int length = ItemLengthOf(entry, previousObjectId, variable);
                if (position > chunkStart && chunkLength + length > FrameDataLimit)
                {
                    AddChunk(group, chunkStart, position);
                    chunkStart = position;
                    chunkLength = 0;
                    previousObjectId = 0;
                    length = ItemLengthOf(entry, previousObjectId, variable);
                }

                chunkLength += length;
                previousObjectId = ObjectIdOf(entry);
            }

            AddChunk(group, chunkStart, order.Count);
        }

        private void AddChunk(FrameGroup group, int start, int end)
        {
            if (end - start < 2)
            {
                for (int position = start; position < end; position++)
                {
                    AddPlain((int)(uint)order[position]);
                }

                return;
            }

            bool variable = !SameBodyLengths(start, end);
            int memberStart = frameMembers.Count;
            int length = 0;
            uint previousObjectId = 0;
            for (int position = start; position < end; position++)
            {
                int index = (int)(uint)order[position];
                OutgoingEntry entry = entries[index];
                ReadOnlySpan<byte> body = BodyOf(entry);
                int itemLength = ItemLengthOf(entry, previousObjectId, variable);
                if (items.Length - length < itemLength)
                {
                    Array.Resize(ref items, Math.Max(items.Length * 2, length + itemLength));
                }

                bool isReliable = group.Reliable;
                ushort seq = isReliable ? SeqHeader.Read(entry.Data.Span) : (ushort)0;
                int headerAt = isReliable ? SeqHeader.Length : 0;
                ReadOnlySpan<byte> header = entry.Data.Span.Slice(headerAt);
                length += ObjectFraming.WriteItem(items.AsSpan(length), isReliable, seq, previousObjectId, ObjectHeader.ReadObjectId(header), ObjectHeader.ReadBehaviourIndex(header), body, variable);
                frameMembers.Add(index);
                frameMemberLengths.Add(itemLength);
                previousObjectId = ObjectIdOf(entry);
            }

            frame.MessageId = group.MessageId;
            frame.BodyLength = variable ? ObjectFraming.VariableBodyLength : (ushort)BodyOf(entries[(int)(uint)order[start]]).Length;
            frame.Items = new ReadOnlyMemory<byte>(items, 0, length);
            byte[] encoded = protocol.Objects.Codec.Encode(frame).ToArray();
            frame.Items = default;
            wire.Add(OutgoingEntry.Frame(protocol.Objects.Codec.MessageId, encoded, memberStart, end - start));
            wireSource.Add(-1);
        }

        private void AddReliableChunk(int chunk)
        {
            RunChunk run = chunks[chunk];
            int end = run.MemberStart + run.MemberCount;
            bool variable = !SameBodyLengths(chunkMembers, run.MemberStart, end);
            int memberStart = frameMembers.Count;
            int length = 0;
            uint previousObjectId = 0;
            for (int member = run.MemberStart; member < end; member++)
            {
                int index = chunkMembers[member];
                OutgoingEntry entry = entries[index];
                ReadOnlySpan<byte> body = BodyOf(entry);
                int itemLength = RunItemLengthOf(entry, previousObjectId, variable);
                if (items.Length - length < itemLength)
                {
                    Array.Resize(ref items, Math.Max(items.Length * 2, length + itemLength));
                }

                ReadOnlySpan<byte> header = entry.Data.Span.Slice(SeqHeader.Length);
                length += ObjectFraming.WriteItem(items.AsSpan(length), false, 0, previousObjectId, ObjectHeader.ReadObjectId(header), ObjectHeader.ReadBehaviourIndex(header), body, variable);
                frameMembers.Add(index);
                frameMemberLengths.Add(itemLength);
                previousObjectId = ObjectIdOf(entry);
            }

            reliableFrame.MessageId = run.MessageId;
            reliableFrame.BodyLength = variable ? ObjectFraming.VariableBodyLength : (ushort)BodyOf(entries[chunkMembers[run.MemberStart]]).Length;
            reliableFrame.Items = new ReadOnlyMemory<byte>(items, 0, length);
            ReadOnlyMemory<byte> encoded = protocol.Objects.ReliableCodec.Encode(reliableFrame);
            reliableFrame.Items = default;
            var data = new byte[SeqHeader.Length + encoded.Length];
            SeqHeader.Write(data, run.Seq);
            encoded.Span.CopyTo(data.AsSpan(SeqHeader.Length));
            chunks[chunk] = run.WithData(data);
            wire.Add(OutgoingEntry.ReliableFrame(protocol.Objects.ReliableCodec.MessageId, data, memberStart, run.MemberCount));
            wireSource.Add(-1);
        }

        private int RunItemLengthOf(OutgoingEntry entry, uint previousObjectId, bool variable)
        {
            ReadOnlySpan<byte> header = entry.Data.Span.Slice(SeqHeader.Length);
            return ObjectFraming.ItemLength(false, previousObjectId, ObjectHeader.ReadObjectId(header), ObjectHeader.ReadBehaviourIndex(header), BodyOf(entry).Length, variable);
        }

        private bool SameBodyLengths(List<int> members, int start, int end)
        {
            int length = BodyOf(entries[members[start]]).Length;
            for (int position = start + 1; position < end; position++)
            {
                if (BodyOf(entries[members[position]]).Length != length)
                {
                    return false;
                }
            }

            return true;
        }

        private bool SameBodyLengths(int start, int end)
        {
            int length = BodyOf(entries[(int)(uint)order[start]]).Length;
            for (int position = start + 1; position < end; position++)
            {
                if (BodyOf(entries[(int)(uint)order[position]]).Length != length)
                {
                    return false;
                }
            }

            return true;
        }

        private int ItemLengthOf(OutgoingEntry entry, uint previousObjectId, bool variable)
        {
            bool isReliable = protocol.Channels.IsReliable(entry.MessageId);
            ReadOnlySpan<byte> header = entry.Data.Span.Slice(isReliable ? SeqHeader.Length : 0);
            return ObjectFraming.ItemLength(isReliable, previousObjectId, ObjectHeader.ReadObjectId(header), ObjectHeader.ReadBehaviourIndex(header), BodyOf(entry).Length, variable);
        }

        private uint ObjectIdOf(OutgoingEntry entry) =>
            ObjectHeader.ReadObjectId(entry.Data.Span.Slice(protocol.Channels.IsReliable(entry.MessageId) ? SeqHeader.Length : 0));

        private int NewGroup(uint messageId, bool isReliable)
        {
            FrameGroup group = spareGroups.Count > 0 ? spareGroups.Pop() : new FrameGroup();
            group.MessageId = messageId;
            group.Reliable = isReliable;
            group.Members.Clear();
            groups.Add(group);
            return groups.Count - 1;
        }

        private void ReleaseGroups()
        {
            foreach (FrameGroup group in groups)
            {
                spareGroups.Push(group);
            }

            groups.Clear();
            reliableGroups.Clear();
        }

        private static TrafficKind TrafficKindOf(OutgoingKind kind)
        {
            switch (kind)
            {
                case OutgoingKind.Ack:
                    return TrafficKind.Ack;
                case OutgoingKind.Retransmit:
                    return TrafficKind.Repeated;
                case OutgoingKind.Fragment:
                    return TrafficKind.Fragment;
                default:
                    return TrafficKind.New;
            }
        }

        private QueuedMessage HeadOfQueue() => HeadOf(Active);

        private static QueuedMessage HeadOf(OutgoingQueue source)
        {
            foreach (QueuedMessage message in source)
            {
                return message;
            }

            throw new InvalidOperationException("the outgoing queue is empty");
        }

        private sealed class FrameGroup
        {
            public uint MessageId { get; set; }

            public bool Reliable { get; set; }

            public List<int> Members { get; } = new List<int>();
        }

        private readonly struct RunChunk
        {
            public RunChunk(uint messageId, int memberStart, int memberCount, ushort seq = 0, ReadOnlyMemory<byte> data = default)
            {
                MessageId = messageId;
                MemberStart = memberStart;
                MemberCount = memberCount;
                Seq = seq;
                Data = data;
            }

            public uint MessageId { get; }

            public int MemberStart { get; }

            public int MemberCount { get; }

            public ushort Seq { get; }

            public ReadOnlyMemory<byte> Data { get; }

            public RunChunk WithSeq(ushort seq) => new RunChunk(MessageId, MemberStart, MemberCount, seq, Data);

            public RunChunk WithData(ReadOnlyMemory<byte> data) => new RunChunk(MessageId, MemberStart, MemberCount, Seq, data);
        }

        private enum FlushOutcome
        {
            Stop,
            Rebuild,
            Drained,
        }
    }
}
