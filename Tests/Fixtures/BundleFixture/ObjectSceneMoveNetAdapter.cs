using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ObjectSceneMoveNetAdapter : IMessageCodec<ObjectSceneMove>
    {
        public static readonly ObjectSceneMoveNetAdapter Instance = new ObjectSceneMoveNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ObjectSceneMoveNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ObjectSceneMove value)
        {
            writer.Clear();
            ObjectSceneMoveNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ObjectSceneMove value)
        {
            var reader = new Reader(payload);
            try
            {
                ObjectSceneMoveNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
