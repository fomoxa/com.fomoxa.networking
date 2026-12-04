using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class AnimatorAuthorityNetAdapter : IMessageCodec<AnimatorAuthority>
    {
        public static readonly AnimatorAuthorityNetAdapter Instance = new AnimatorAuthorityNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => AnimatorAuthorityNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(AnimatorAuthority value)
        {
            writer.Clear();
            AnimatorAuthorityNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref AnimatorAuthority value)
        {
            var reader = new Reader(payload);
            try
            {
                AnimatorAuthorityNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
