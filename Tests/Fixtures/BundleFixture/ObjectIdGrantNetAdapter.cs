using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ObjectIdGrantNetAdapter : IMessageCodec<ObjectIdGrant>
    {
        public static readonly ObjectIdGrantNetAdapter Instance = new ObjectIdGrantNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ObjectIdGrantNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ObjectIdGrant value)
        {
            writer.Clear();
            ObjectIdGrantNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ObjectIdGrant value)
        {
            var reader = new Reader(payload);
            try
            {
                ObjectIdGrantNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
