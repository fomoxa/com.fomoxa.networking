using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class TransformAuthorityNetAdapter : IMessageCodec<TransformAuthority>
    {
        public static readonly TransformAuthorityNetAdapter Instance = new TransformAuthorityNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => TransformAuthorityNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(TransformAuthority value)
        {
            writer.Clear();
            TransformAuthorityNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref TransformAuthority value)
        {
            var reader = new Reader(payload);
            try
            {
                TransformAuthorityNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
