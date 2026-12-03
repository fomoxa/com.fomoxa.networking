using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ReliableObjectFrameNetAdapter : IMessageCodec<ReliableObjectFrame>
    {
        public static readonly ReliableObjectFrameNetAdapter Instance = new ReliableObjectFrameNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ReliableObjectFrameNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ReliableObjectFrame value)
        {
            writer.Clear();
            ReliableObjectFrameNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ReliableObjectFrame value)
        {
            var reader = new Reader(payload);
            try
            {
                ReliableObjectFrameNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
