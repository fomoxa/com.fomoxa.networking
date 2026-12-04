using System;
using Fomoxa.Networking.Messaging;

namespace BundleFixture
{
    public sealed class ObjectNestedSpawnNetAdapter : IMessageCodec<ObjectNestedSpawn>
    {
        public static readonly ObjectNestedSpawnNetAdapter Instance = new ObjectNestedSpawnNetAdapter();

        private readonly Writer writer = new Writer();

        public uint MessageId => ObjectNestedSpawnNetCodec.MessageId;

        public ReadOnlyMemory<byte> Encode(ObjectNestedSpawn value)
        {
            writer.Clear();
            ObjectNestedSpawnNetCodec.Encode(writer, value);
            return writer.WrittenMemory;
        }

        public void Decode(ReadOnlyMemory<byte> payload, ref ObjectNestedSpawn value)
        {
            var reader = new Reader(payload);
            try
            {
                ObjectNestedSpawnNetCodec.Decode(ref reader, ref value);
            }
            catch (DecodeException error)
            {
                throw new MessageDecodeException(error.Message, error);
            }
        }
    }
}
