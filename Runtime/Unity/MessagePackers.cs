using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;

namespace Fomoxa.Unity
{
    internal sealed class MessagePackers
    {
        private readonly Type declaringType;
        private readonly Dictionary<string, RpcPacker> packers = new Dictionary<string, RpcPacker>(StringComparer.Ordinal);

        public MessagePackers(Type declaringType)
        {
            this.declaringType = declaringType;
        }

        public void Add<TValues, TModel>(string message, IMessageCodec<TModel> codec, Action<TValues, TModel> pack)
            where TModel : class, new()
        {
            if (message == null)
            {
                throw new ArgumentNullException(nameof(message));
            }

            if (codec == null)
            {
                throw new ArgumentNullException(nameof(codec));
            }

            if (pack == null)
            {
                throw new ArgumentNullException(nameof(pack));
            }

            if (!packers.TryAdd(message, new RpcPacker<TValues, TModel>(codec, pack)))
            {
                throw new HandlerRegistrationException($"{declaringType.FullName}.{message} already has a generated message model");
            }
        }

        public RpcPacker<TValues> Of<TValues>(string message)
        {
            if (!packers.TryGetValue(message, out RpcPacker packer))
            {
                throw new InvalidOperationException($"{declaringType.FullName}.{message} has no generated message model for its parameters; run Tools > Fomoxa > Generate");
            }

            return packer as RpcPacker<TValues>
                ?? throw new ArgumentException($"{declaringType.FullName}.{message} takes {packer.ValuesType}, not {typeof(TValues)}", "values");
        }
    }
}
