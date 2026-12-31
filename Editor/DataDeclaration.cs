using System;
using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    public sealed class DataDeclaration
    {
        public DataDeclaration(string type, IReadOnlyList<RpcField> fields)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Type { get; }

        public IReadOnlyList<RpcField> Fields { get; }

        public string Model => Type.Substring(Type.LastIndexOf('.') + 1);
    }
}
