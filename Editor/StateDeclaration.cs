using System;
using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    public readonly struct StateDeclaration
    {
        public StateDeclaration(string type, string model, bool onlyWhenDirty, IReadOnlyList<RpcField> fields)
        {
            Type = type;
            Model = model;
            OnlyWhenDirty = onlyWhenDirty;
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Type { get; }

        public string Model { get; }

        public bool OnlyWhenDirty { get; }

        public IReadOnlyList<RpcField> Fields { get; }
    }
}
