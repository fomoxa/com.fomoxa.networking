using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class TransformFrameNetAdapter : IMessageCodec<TransformFrame>
    {
        public static readonly TransformFrameNetAdapter Instance = new TransformFrameNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => TransformFrameNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(TransformFrame value)
        {
            writer.Clear();
            TransformFrameNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref TransformFrame value)
        {
            var reader = new Reader(payload);
            try
            {
                TransformFrameNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
