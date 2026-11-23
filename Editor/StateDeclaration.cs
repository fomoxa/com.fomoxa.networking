using System;
using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    public enum StateKind
    {
        State,
        Input,
        Reconcile,
    }

    public readonly struct StateDeclaration
    {
        public StateDeclaration(string type, string model, bool onlyWhenDirty, IReadOnlyList<RpcField> fields)
            : this(type, model, StateKind.State, onlyWhenDirty, fields)
        {
        }

        public StateDeclaration(string type, string model, StateKind kind, bool onlyWhenDirty, IReadOnlyList<RpcField> fields)
        {
            Type = type;
            Model = model;
            Kind = kind;
            OnlyWhenDirty = onlyWhenDirty;
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Type { get; }

        public string Model { get; }

        public StateKind Kind { get; }

        public bool OnlyWhenDirty { get; }

        public IReadOnlyList<RpcField> Fields { get; }
    }
}
