using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class OwnershipRequestNetAdapter : IMessageCodec<OwnershipRequest>
    {
        public static readonly OwnershipRequestNetAdapter Instance = new OwnershipRequestNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => OwnershipRequestNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(OwnershipRequest value)
        {
            writer.Clear();
            OwnershipRequestNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref OwnershipRequest value)
        {
            var reader = new Reader(payload);
            try
            {
                OwnershipRequestNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
