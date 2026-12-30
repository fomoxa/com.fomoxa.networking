using System;
using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    public sealed class DataDeclaration
    {
        public DataDeclaration(string type, string source, IReadOnlyList<RpcField> fields)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            Source = source ?? throw new ArgumentNullException(nameof(source));
            Fields = fields ?? throw new ArgumentNullException(nameof(fields));
        }

        public string Type { get; }

        public string Source { get; }

        public IReadOnlyList<RpcField> Fields { get; }

        public string Model => Type.Substring(Type.LastIndexOf('.') + 1);

        public string Namespace => Type.Length == Model.Length ? "" : Type.Substring(0, Type.Length - Model.Length - 1);
    }

    public sealed class DataEnum
    {
        public DataEnum(string type, string integerType, string wireType)
        {
            Type = type ?? throw new ArgumentNullException(nameof(type));
            IntegerType = integerType ?? throw new ArgumentNullException(nameof(integerType));
            WireType = wireType ?? throw new ArgumentNullException(nameof(wireType));
        }

        public string Type { get; }

        public string IntegerType { get; }

        public string WireType { get; }

        public string Name => Type.Substring(Type.LastIndexOf('.') + 1) + char.ToUpperInvariant(WireType[0]) + WireType.Substring(1);
    }

    public sealed class DataDeclarations
    {
        public static readonly DataDeclarations None = new DataDeclarations(Array.Empty<DataDeclaration>(), Array.Empty<DataEnum>(), Array.Empty<string>());

        public DataDeclarations(IReadOnlyList<DataDeclaration> classes, IReadOnlyList<DataEnum> enums, IReadOnlyList<string> explicitModels)
        {
            Classes = classes ?? throw new ArgumentNullException(nameof(classes));
            Enums = enums ?? throw new ArgumentNullException(nameof(enums));
            ExplicitModels = explicitModels ?? throw new ArgumentNullException(nameof(explicitModels));
        }

        public IReadOnlyList<DataDeclaration> Classes { get; }

        public IReadOnlyList<DataEnum> Enums { get; }

        public IReadOnlyList<string> ExplicitModels { get; }
    }
}
