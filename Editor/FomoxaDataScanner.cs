using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fomoxa.Networking;
using UnityEditor;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaDataScanner
    {
        private const string Marker = "NetworkData";

        private static readonly Dictionary<string, string> Integers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["sbyte"] = "i8",
            ["byte"] = "u8",
            ["short"] = "i16",
            ["ushort"] = "u16",
            ["int"] = "i32",
            ["uint"] = "u32",
            ["long"] = "i64",
            ["ulong"] = "u64",
        };

        private static readonly Dictionary<string, string> Primitives = new Dictionary<string, string>(Integers, StringComparer.Ordinal)
        {
            ["bool"] = "bool",
            ["float"] = "f32",
            ["double"] = "f64",
            ["string"] = "string",
        };

        public static DataDeclarations Scan(string projectRoot, string modelsFolder, out string error)
        {
            var files = new List<DataSourceFile>();
            string folder = Path.Combine(projectRoot, modelsFolder);
            foreach (string path in Directory.Exists(folder)
                ? Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal)
                : Enumerable.Empty<string>())
            {
                string shown = (modelsFolder.TrimEnd('/', '\\') + path.Substring(folder.TrimEnd('/', '\\').Length)).Replace('\\', '/');
                string text = File.ReadAllText(path);
                try
                {
                    files.Add(DataSourceParser.Parse(shown, text));
                }
                catch (FormatException exception) when (text.Contains(Marker))
                {
                    error = $"cannot read {shown}: {exception.Message}";
                    return null;
                }
                catch (FormatException)
                {
                }
            }

            return Resolve(files, out error);
        }

        public static string FindOutsideModelsFolder(DataDeclarations declarations, string modelsFolder, IEnumerable<Type> types)
        {
            string outside = CompiledOnly(declarations, types).FirstOrDefault();
            return outside == null
                ? null
                : $"[NetworkData] {outside} is not in the Models Folder; move its file into {modelsFolder}, so that the package and a console server find it";
        }

        public static IReadOnlyList<string> CompiledOnly(DataDeclarations declarations, IEnumerable<Type> types)
        {
            var known = new HashSet<string>(declarations.Classes.Select(declaration => declaration.Type), StringComparer.Ordinal);
            return types.Select(type => type.FullName.Replace('+', '.')).Where(type => !known.Contains(type)).OrderBy(type => type, StringComparer.Ordinal).ToList();
        }

        public static IReadOnlyList<string> Removed(DataDeclarations declarations, IEnumerable<Type> dataTypes, IEnumerable<Type> modelTypes, IReadOnlyList<string> compilerErrors)
        {
            var known = new HashSet<string>(declarations.ExplicitModels.Concat(declarations.Classes.Select(declaration => declaration.Type)), StringComparer.Ordinal);
            return CompiledOnly(declarations, dataTypes)
                .Concat(modelTypes
                    .Where(type => compilerErrors.Any(error => error.Contains("'" + type.Name + "'")))
                    .Select(type => type.FullName.Replace('+', '.'))
                    .Where(type => !known.Contains(type)))
                .ToList();
        }

        public static bool UsesAny(IEnumerable<RpcField> fields, IReadOnlyList<string> types) =>
            types.Count > 0 && fields.Any(field => field.TypeName.Split('<', '>', ',', ' ', '[', ']').Any(name => name.StartsWith("global::", StringComparison.Ordinal) && types.Contains(name.Substring("global::".Length))));

        public static IReadOnlyList<Type> TypesForThisEditor() =>
            TypeCache.GetTypesWithAttribute<NetworkDataAttribute>()
                .Where(type => UnityEditor.PackageManager.PackageInfo.FindForAssembly(type.Assembly) == null)
                .ToList();

        private static DataDeclarations Resolve(IReadOnlyList<DataSourceFile> files, out string error)
        {
            List<DataSourceClass> classes = files.SelectMany(file => file.Classes).ToList();
            List<DataSourceClass> data = classes.Where(type => type.IsData).ToList();
            List<DataSourceEnum> enums = files.SelectMany(file => file.Enums).ToList();
            var used = new SortedDictionary<string, DataEnum>(StringComparer.Ordinal);
            var errors = new List<string>();
            foreach (DataSourceClass type in data.Where(type => type.Problem != null))
            {
                errors.Add($"{type.Where}: {type.Problem}");
            }

            foreach (IGrouping<string, DataSourceClass> same in classes.GroupBy(type => type.Name).Where(group => group.Count() > 1 && group.Any(type => type.IsData)))
            {
                errors.Add($"two network classes are named {same.Key}: {string.Join(" and ", same.Select(type => $"{type.FullName} in {type.File.Path}({type.Line})"))}; the message id comes from the class name without its namespace, so rename one of them");
            }

            var declarations = new List<DataDeclaration>();
            foreach (DataSourceClass type in data.Where(type => type.Problem == null).OrderBy(type => type.Name, StringComparer.Ordinal))
            {
                if (type.HasOtherConstructor && !type.HasParameterlessConstructor)
                {
                    errors.Add($"{type.Where}: the class needs a constructor without parameters, because the generated code creates instances of it");
                }

                var fields = new List<RpcField>();
                foreach (DataSourceField field in type.Fields)
                {
                    string shown = string.Concat(field.Type.Select(token => token.Text));
                    string problem = field.Problem;
                    string wireType = problem == null ? field.DeclaredWireType ?? WireType(type, field.Type, classes, enums, used, out problem) : null;
                    if (wireType == null)
                    {
                        errors.Add($"{type.File.Path}({field.Line}): [NetworkData] {type.FullName}.{field.Name} has the type {shown}: {problem}");
                        continue;
                    }

                    fields.Add(new RpcField(field.Name, wireType, shown, null));
                }

                declarations.Add(new DataDeclaration(type.FullName, type.File.Path, fields));
            }

            foreach (string name in used.Values.Select(value => value.Name).Where(name => classes.Any(type => type.Name == name)))
            {
                errors.Add($"the class name {name} is the name that com.fomoxa.networking gives an enum on the wire; rename the class");
            }

            error = errors.Count == 0 ? null : string.Join("\n", errors);
            return error == null ? new DataDeclarations(declarations, used.Values.ToList(), classes.Where(type => type.IsModel).Select(type => type.FullName).ToList()) : null;
        }

        private static string WireType(DataSourceClass owner, IReadOnlyList<CSharpToken> type, IReadOnlyList<DataSourceClass> classes, IReadOnlyList<DataSourceEnum> enums, SortedDictionary<string, DataEnum> used, out string problem)
        {
            problem = null;
            CSharpToken last = type[type.Count - 1];
            if (last.Is("?"))
            {
                problem = "a nullable field cannot travel; send a bool next to it, or mark the field [NetworkIgnore]";
                return null;
            }

            if (last.Is("]"))
            {
                problem = type.Count == 3 && type[0].IsWord("byte") ? "use ReadOnlyMemory<byte>" : "use List<T> for a field with several elements";
                return null;
            }

            int open = type.ToList().FindIndex(token => token.Is("<"));
            string name = DottedName(open < 0 ? type : type.Take(open).ToList());
            if (name == null)
            {
                problem = "this form of type cannot travel; mark the field [NetworkIgnore], or give it [NetworkType(\"...\")]";
                return null;
            }

            if (owner.File.Aliases.Contains(name))
            {
                problem = $"{name} is a using alias in this file; write the type itself";
                return null;
            }

            if (open >= 0)
            {
                List<CSharpToken> element = type.Skip(open + 1).Take(type.Count - open - 2).ToList();
                if (name == "ReadOnlyMemory" || name == "System.ReadOnlyMemory")
                {
                    problem = element.Count == 1 && element[0].IsWord("byte") ? null : "only ReadOnlyMemory<byte> can travel";
                    return problem == null ? "bytes" : null;
                }

                if (name != "List" && name != "System.Collections.Generic.List")
                {
                    problem = "the only generic types that travel are List<T> and ReadOnlyMemory<byte>";
                    return null;
                }

                return ElementWireType(owner, element, classes, enums, used, out problem);
            }

            if (Primitives.TryGetValue(name, out string primitive))
            {
                return primitive;
            }

            if (Matches(classes, candidate => candidate.FullName, name).Count > 0)
            {
                return name.Substring(name.LastIndexOf('.') + 1);
            }

            List<DataSourceEnum> found = Matches(enums, candidate => candidate.FullName, name);
            if (found.Count > 0)
            {
                return EnumWireType(owner, name, found, used, out problem);
            }

            string simple = name.Substring(name.LastIndexOf('.') + 1);
            if (FomoxaUnityTypes.TryGet(simple, out FomoxaUnityType unity) && (name == simple || name == unity.FullTypeName))
            {
                return simple;
            }

            problem = "it is not a primitive, a Unity type, or a [NetworkData] class, a [Network] model or an enum in the Models Folder; move its declaration there, mark the field [NetworkIgnore], or give it [NetworkType(\"...\")]";
            return null;
        }

        private static string ElementWireType(DataSourceClass owner, IReadOnlyList<CSharpToken> element, IReadOnlyList<DataSourceClass> classes, IReadOnlyList<DataSourceEnum> enums, SortedDictionary<string, DataEnum> used, out string problem)
        {
            string wireType = WireType(owner, element, classes, enums, new SortedDictionary<string, DataEnum>(StringComparer.Ordinal), out problem);
            if (wireType == null)
            {
                return null;
            }

            string leaf = wireType;
            while (leaf.StartsWith("Array<", StringComparison.Ordinal))
            {
                leaf = leaf.Substring("Array<".Length, leaf.Length - "Array<".Length - 1);
            }

            if (leaf == "bytes" || Primitives.ContainsValue(leaf) || classes.Any(type => type.Name == leaf))
            {
                return "Array<" + wireType + ">";
            }

            problem = "a list of enums or Unity types cannot travel; put the value in a [NetworkData] class and send a list of that class";
            return null;
        }

        private static string EnumWireType(DataSourceClass owner, string name, List<DataSourceEnum> found, SortedDictionary<string, DataEnum> used, out string problem)
        {
            problem = null;
            if (found.Count > 1)
            {
                problem = $"several enums match {name}: {string.Join(" and ", found.Select(candidate => $"{candidate.FullName} in {candidate.File.Path}({candidate.Line})"))}; write its full name";
                return null;
            }

            DataSourceEnum type = found[0];
            if (!type.IsPublic)
            {
                problem = "the enum must be public, because the generated code reads and writes it";
                return null;
            }

            if (type.File.Aliases.Contains(type.Underlying) || !Integers.TryGetValue(type.Underlying, out string wireType))
            {
                problem = $"the underlying type {type.Underlying} of the enum is not written as sbyte, byte, short, ushort, int, uint, long or ulong";
                return null;
            }

            var value = new DataEnum(type.FullName, type.Underlying, wireType);
            if (used.TryGetValue(value.Name, out DataEnum other) && other.Type != value.Type)
            {
                problem = $"the enums {other.Type} and {value.Type} have the same name; rename one of them";
                return null;
            }

            used[value.Name] = value;
            return value.Name;
        }

        private static List<T> Matches<T>(IEnumerable<T> candidates, Func<T, string> fullName, string name) =>
            candidates.Where(candidate => fullName(candidate) == name || fullName(candidate).EndsWith("." + name, StringComparison.Ordinal)).ToList();

        private static string DottedName(IReadOnlyList<CSharpToken> type)
        {
            int start = type.Count > 2 && type[0].IsWord("global") && type[1].Is("::") ? 2 : 0;
            for (int index = start; index < type.Count; index++)
            {
                bool named = (index - start) % 2 == 0;
                if (named ? type[index].Kind != CSharpTokenKind.Name : !type[index].Is("."))
                {
                    return null;
                }
            }

            return (type.Count - start) % 2 == 1 ? string.Concat(type.Skip(start).Select(token => token.Text)) : null;
        }
    }
}
