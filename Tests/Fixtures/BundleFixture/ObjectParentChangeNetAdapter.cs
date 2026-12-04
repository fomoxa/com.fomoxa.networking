using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ObjectParentChangeNetAdapter : IMessageCodec<ObjectParentChange>
    {
        public static readonly ObjectParentChangeNetAdapter Instance = new ObjectParentChangeNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ObjectParentChangeNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ObjectParentChange value)
        {
            writer.Clear();
            ObjectParentChangeNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ObjectParentChange value)
        {
            var reader = new Reader(payload);
            try
            {
                ObjectParentChangeNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
