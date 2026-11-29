using System;
using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Networking.Objects
{
    internal delegate void TransformFrameSender(ulong peerId, ReadOnlySpan<byte> payload);

    internal sealed class TransformFrames
    {
        public const int FrameOverhead = sizeof(uint) + sizeof(uint);

        private readonly IMessageCodec<TransformFrame> codec;
        private readonly Func<ulong, int> budgetOf;
        private readonly TransformFrameSender send;
        private readonly Dictionary<ulong, PeerFrame> frames = new Dictionary<ulong, PeerFrame>();
        private readonly List<PeerFrame> active = new List<PeerFrame>();
        private readonly Stack<PeerFrame> spare = new Stack<PeerFrame>();
        private readonly List<ItemBody> bodies = new List<ItemBody>();
        private readonly TransformFrame frame = new TransformFrame();
        private byte[] bodyBuffer = new byte[1024];
        private int bodyLength;
        private uint tick;

        public TransformFrames(IMessageCodec<TransformFrame> codec, Func<ulong, int> budgetOf, TransformFrameSender send)
        {
            this.codec = codec ?? throw new ArgumentNullException(nameof(codec));
            this.budgetOf = budgetOf ?? throw new ArgumentNullException(nameof(budgetOf));
            this.send = send ?? throw new ArgumentNullException(nameof(send));
        }

        public void Begin(uint frameTick) => tick = frameTick;

        public void SetItem(uint objectId, byte behaviourIndex, byte generation, byte mask, byte positionAxes, in Vector3 position, in Quaternion rotation, in Vector3 scale)
        {
            if (bodyBuffer.Length - bodyLength < TransformItems.MaxBodyLength)
            {
                Array.Resize(ref bodyBuffer, Math.Max(bodyBuffer.Length * 2, bodyLength + TransformItems.MaxBodyLength));
            }

            int length = TransformItems.WriteBody(bodyBuffer.AsSpan(bodyLength), behaviourIndex, generation, mask, positionAxes, position, rotation, scale);
            bodies.Add(new ItemBody(objectId, bodyLength, length));
            bodyLength += length;
        }

        public void AddTo(ulong peerId)
        {
            if (bodies.Count == 0)
            {
                throw new InvalidOperationException("no transform item is set");
            }

            if (!frames.TryGetValue(peerId, out PeerFrame peer))
            {
                peer = spare.Count > 0 ? spare.Pop() : new PeerFrame();
                peer.Reset(peerId, DataLimit(budgetOf(peerId)));
                frames.Add(peerId, peer);
                active.Add(peer);
            }

            int item = bodies.Count - 1;
            peer.Add(((ulong)bodies[item].ObjectId << 32) | (uint)item);
        }

        public void Flush()
        {
            foreach (PeerFrame peer in active)
            {
                Write(peer);
                spare.Push(peer);
            }

            active.Clear();
            frames.Clear();
            bodies.Clear();
            bodyLength = 0;
        }

        internal static int DataLimit(int frameBudget) =>
            Math.Max(TransformItems.MaxLength, frameBudget - FomoxaWire.DataFrameHeaderSize - BundleFormat.BundleOverhead - BundleFormat.EntryOverhead - FrameOverhead);

        private void Write(PeerFrame peer)
        {
            peer.SortItems();
            uint previousObjectId = 0;
            foreach (ulong key in peer.Items)
            {
                ItemBody body = bodies[(int)(uint)key];
                int length = TransformItems.IdLength(previousObjectId, body.ObjectId) + body.Length;
                if (peer.Length > 0 && peer.Length + length > peer.Limit)
                {
                    Send(peer);
                    previousObjectId = 0;
                }

                peer.Reserve(TransformItems.MaxIdLength + body.Length);
                peer.Length += TransformItems.WriteId(peer.Buffer.AsSpan(peer.Length), previousObjectId, body.ObjectId);
                bodyBuffer.AsSpan(body.Offset, body.Length).CopyTo(peer.Buffer.AsSpan(peer.Length));
                peer.Length += body.Length;
                previousObjectId = body.ObjectId;
            }

            if (peer.Length > 0)
            {
                Send(peer);
            }
        }

        private void Send(PeerFrame peer)
        {
            frame.Tick = tick;
            frame.Items = new ReadOnlyMemory<byte>(peer.Buffer, 0, peer.Length);
            send(peer.PeerId, codec.Encode(frame).Span);
            frame.Items = default;
            peer.Length = 0;
        }

        private readonly struct ItemBody
        {
            public ItemBody(uint objectId, int offset, int length)
            {
                ObjectId = objectId;
                Offset = offset;
                Length = length;
            }

            public uint ObjectId { get; }

            public int Offset { get; }

            public int Length { get; }
        }

        private sealed class PeerFrame
        {
            private bool sorted = true;

            public ulong PeerId { get; private set; }

            public int Limit { get; private set; }

            public List<ulong> Items { get; } = new List<ulong>();

            public byte[] Buffer { get; private set; } = new byte[256];

            public int Length { get; set; }

            public void Reset(ulong peerId, int limit)
            {
                PeerId = peerId;
                Limit = limit;
                Length = 0;
                Items.Clear();
                sorted = true;
            }

            public void Add(ulong key)
            {
                sorted &= Items.Count == 0 || Items[Items.Count - 1] < key;
                Items.Add(key);
            }

            public void SortItems()
            {
                if (!sorted)
                {
                    Items.Sort();
                }
            }

            public void Reserve(int length)
            {
                if (Buffer.Length - Length < length)
                {
                    var grown = new byte[Math.Max(Buffer.Length * 2, Length + length)];
                    Buffer.AsSpan(0, Length).CopyTo(grown);
                    Buffer = grown;
                }
            }
        }
    }
}
