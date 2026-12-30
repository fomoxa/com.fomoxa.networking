using System.Collections.Generic;

namespace Fomoxa.Unity.Editor
{
    internal sealed class DataSourceFile
    {
        public DataSourceFile(string path)
        {
            Path = path;
        }

        public string Path { get; }

        public HashSet<string> Aliases { get; } = new HashSet<string>();

        public List<DataSourceClass> Classes { get; } = new List<DataSourceClass>();

        public List<DataSourceEnum> Enums { get; } = new List<DataSourceEnum>();
    }

    internal sealed class DataSourceClass
    {
        public DataSourceClass(DataSourceFile file, string namespaceName, string name, int line)
        {
            File = file;
            Namespace = namespaceName;
            Name = name;
            Line = line;
        }

        public DataSourceFile File { get; }

        public string Namespace { get; }

        public string Name { get; }

        public int Line { get; }

        public bool IsData { get; set; }

        public bool IsModel { get; set; }

        public string Problem { get; set; }

        public bool HasParameterlessConstructor { get; set; }

        public bool HasOtherConstructor { get; set; }

        public List<DataSourceField> Fields { get; } = new List<DataSourceField>();

        public string FullName => Namespace.Length == 0 ? Name : Namespace + "." + Name;

        public string Where => $"{File.Path}({Line}): [NetworkData] {FullName}";
    }

    internal sealed class DataSourceField
    {
        public DataSourceField(string name, IReadOnlyList<CSharpToken> type, int line, string declaredWireType, string problem)
        {
            Name = name;
            Type = type;
            Line = line;
            DeclaredWireType = declaredWireType;
            Problem = problem;
        }

        public string Name { get; }

        public IReadOnlyList<CSharpToken> Type { get; }

        public int Line { get; }

        public string DeclaredWireType { get; }

        public string Problem { get; }
    }

    internal sealed class DataSourceEnum
    {
        public DataSourceEnum(DataSourceFile file, string fullName, string name, string underlying, bool isPublic, int line)
        {
            File = file;
            FullName = fullName;
            Name = name;
            Underlying = underlying;
            IsPublic = isPublic;
            Line = line;
        }

        public DataSourceFile File { get; }

        public string FullName { get; }

        public string Name { get; }

        public string Underlying { get; }

        public bool IsPublic { get; }

        public int Line { get; }
    }
}
