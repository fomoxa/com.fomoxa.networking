using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class OwnershipAnswerNetAdapter : IMessageCodec<OwnershipAnswer>
    {
        public static readonly OwnershipAnswerNetAdapter Instance = new OwnershipAnswerNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => OwnershipAnswerNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(OwnershipAnswer value)
        {
            writer.Clear();
            OwnershipAnswerNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref OwnershipAnswer value)
        {
            var reader = new Reader(payload);
            try
            {
                OwnershipAnswerNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
