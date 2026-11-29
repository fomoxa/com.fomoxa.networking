using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ObjectFrameNetAdapter : IMessageCodec<ObjectFrame>
    {
        public static readonly ObjectFrameNetAdapter Instance = new ObjectFrameNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ObjectFrameNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ObjectFrame value)
        {
            writer.Clear();
            ObjectFrameNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ObjectFrame value)
        {
            var reader = new Reader(payload);
            try
            {
                ObjectFrameNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
