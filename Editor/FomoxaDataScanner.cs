using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Fomoxa.Networking;
using UnityEditor;
using UnityEditor.Compilation;
using Assembly = UnityEditor.Compilation.Assembly;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaDataScanner
    {
        private const string Explicit = "; declare it as a [Network] model instead";
        private const BindingFlags DeclaredFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private static readonly Regex BackingField = new Regex("^<(.+)>k__BackingField$");

        private static readonly Regex ModelAttribute = new Regex(@"\bNetwork(Attribute)?\s*[\],(]");

        private static readonly HashSet<string> GeneratedNamespaces = new HashSet<string>(StringComparer.Ordinal)
        {
            FomoxaGenerator.RpcModelsNamespace,
            FomoxaGenerator.StateModelsNamespace,
            FomoxaGenerator.MessageModelsNamespace,
            FomoxaDataModels.Namespace,
        };

        public static IReadOnlyList<Type> TypesForThisEditor() => ProjectTypes(TypeCache.GetTypesWithAttribute<NetworkDataAttribute>());

        public static IReadOnlyList<Type> ModelsForThisEditor() =>
            ProjectTypes(TypeCache.GetTypesWithAttribute<NetworkAttribute>()).Where(type => !GeneratedNamespaces.Contains(type.Namespace ?? "")).ToList();

        public static IReadOnlyList<DataDeclaration> Scan(IEnumerable<Type> types, IEnumerable<Type> models, out string error)
        {
            List<Type> data = types.Distinct().OrderBy(type => type.Name, StringComparer.Ordinal).ThenBy(type => type.FullName, StringComparer.Ordinal).ToList();
            var errors = new List<string>();
            foreach (IGrouping<string, Type> same in data.Concat(models).Distinct().GroupBy(type => type.Name).Where(group => group.Count() > 1 && group.Any(data.Contains)))
            {
                errors.Add($"two network classes are named {same.Key}: {string.Join(" and ", same.Select(Readable))}; the message id comes from the class name without its namespace, so rename one of them");
            }

            var declarations = new List<DataDeclaration>();
            var nested = new Dictionary<Type, List<MemberInfo>>();
            foreach (Type type in data)
            {
                string problem = TypeProblem(type);
                if (problem != null)
                {
                    errors.Add($"[NetworkData] {Readable(type)}: {problem}");
                    continue;
                }

                var fields = new List<RpcField>();
                nested[type] = new List<MemberInfo>();
                foreach (MemberInfo member in SentMembers(type))
                {
                    Type memberType = TypeOf(member);
                    string declared = member.GetCustomAttribute<NetworkTypeAttribute>(false)?.WireType;
                    if (!TryDescribe(memberType, declared, out string wireType, out string typeName, out string memberProblem))
                    {
                        errors.Add($"[NetworkData] {Readable(type)}.{member.Name} has the type {FomoxaWireTypes.Readable(memberType)}: {memberProblem}");
                        continue;
                    }

                    if (FomoxaWireTypes.IsData(memberType))
                    {
                        nested[type].Add(member);
                    }

                    fields.Add(new RpcField(member.Name, wireType, typeName, Initializer(memberType, typeName)));
                }

                declarations.Add(new DataDeclaration(Readable(type), fields));
            }

            foreach (Type type in nested.Keys.Where(type => Contains(type, type, nested, new HashSet<Type>())))
            {
                errors.Add($"[NetworkData] {Readable(type)} contains itself through {string.Join(", ", nested[type].Select(member => member.Name))}, so its data never ends; send a List<{type.Name}> instead");
            }

            error = errors.Count == 0 ? null : string.Join("\n", errors);
            return error == null ? declarations : null;
        }

        public static string FindUnreachable(IEnumerable<Type> types, string generatedFolder)
        {
            string generated = CompilationPipeline.GetAssemblyNameFromScriptPath(generatedFolder.TrimEnd('/', '\\') + "/" + FomoxaGenerator.AdaptersFileName);
            Assembly[] assemblies = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies);
            Assembly owner = assemblies.FirstOrDefault(assembly => assembly.name == Path.GetFileNameWithoutExtension(generated ?? ""));
            return owner == null
                ? null
                : FindUnreachable(types, owner.name, new HashSet<string>(owner.assemblyReferences.Select(reference => reference.name)), new HashSet<string>(assemblies.Select(assembly => assembly.name)));
        }

        public static string FindUnreachable(IEnumerable<Type> types, string generatedAssembly, ICollection<string> references, ICollection<string> projectAssemblies)
        {
            foreach (Type type in types)
            {
                foreach (Type used in new[] { type }.Concat(SentMembers(type).Select(TypeOf).Select(Leaf)))
                {
                    string assembly = used.Assembly.GetName().Name;
                    if (assembly != generatedAssembly && projectAssemblies.Contains(assembly) && !references.Contains(assembly))
                    {
                        return $"[NetworkData] {Readable(type)} uses {Readable(used)} of the assembly {assembly}, which the assembly {generatedAssembly} of the Generated Folder does not reference; add the reference to its assembly definition, or move the type";
                    }
                }
            }

            return null;
        }

        public static IReadOnlyList<string> RemovedModels(string projectRoot, string modelsFolder, IEnumerable<Type> models, IReadOnlyList<string> compilerErrors)
        {
            List<Type> suspects = models.Where(type => compilerErrors.Any(error => error.Contains("'" + type.Name + "'") || error.Contains("'" + FomoxaUnityCodecs.CodecClass(type.Name, FomoxaGenerator.SystemCodec) + "'"))).ToList();
            string folder = Path.Combine(projectRoot, modelsFolder);
            if (suspects.Count == 0 || !Directory.Exists(folder))
            {
                return suspects.Select(Readable).ToList();
            }

            List<string> sources = Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
            return suspects
                .Where(type => !sources.Any(source => DeclaresModel(source, type.Name)))
                .Select(Readable)
                .ToList();
        }

        private static bool DeclaresModel(string source, string name)
        {
            Match declaration = Regex.Match(source, @"\bclass\s+" + Regex.Escape(name) + @"\b");
            return declaration.Success
                && ModelAttribute.IsMatch(source.Substring(0, declaration.Index).Split('{', '}', ';').Last());
        }

        public static bool UsesAny(IEnumerable<RpcField> fields, IReadOnlyList<string> types) =>
            types.Count > 0 && fields.Any(field => field.TypeName.Split('<', '>', ',', ' ', '[', ']').Any(name => name.StartsWith("global::", StringComparison.Ordinal) && types.Contains(name.Substring("global::".Length))));

        private static IReadOnlyList<Type> ProjectTypes(IEnumerable<Type> types)
        {
            var assemblies = new HashSet<string>(CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(assembly => assembly.name));
            return types
                .Where(type => assemblies.Contains(type.Assembly.GetName().Name) && UnityEditor.PackageManager.PackageInfo.FindForAssembly(type.Assembly) == null)
                .ToList();
        }

        private static string TypeProblem(Type type)
        {
            if (type.GetCustomAttribute<NetworkAttribute>(false) != null)
            {
                return "the class carries [Network] too; keep one of them";
            }

            if (type.GetMethod("<Clone>$") != null)
            {
                return "a record cannot be network data; use a class";
            }

            if (type.IsNested)
            {
                return "the class is inside another type; move it out";
            }

            if (!type.IsPublic)
            {
                return "the class must be public, because the generated code reads and writes it";
            }

            if (type.IsGenericType)
            {
                return "the class is generic" + Explicit;
            }

            if (type.BaseType != typeof(object))
            {
                return "the class has a base class" + Explicit;
            }

            if (type.IsAbstract)
            {
                return "the class is " + (type.IsSealed ? "static" : "abstract") + Explicit;
            }

            return type.GetConstructor(Type.EmptyTypes) == null
                ? "the class needs a public constructor without parameters, because the generated code creates instances of it"
                : null;
        }

        private static IEnumerable<MemberInfo> SentMembers(Type type)
        {
            foreach (FieldInfo field in type.GetFields(DeclaredFields).OrderBy(field => field.MetadataToken))
            {
                Match backing = BackingField.Match(field.Name);
                MemberInfo member = backing.Success ? AutomaticProperty(type, backing.Groups[1].Value) : field.IsPublic && !field.IsInitOnly ? field : null;
                if (member != null && member.GetCustomAttribute<NetworkIgnoreAttribute>(false) == null)
                {
                    yield return member;
                }
            }
        }

        private static MemberInfo AutomaticProperty(Type type, string name)
        {
            PropertyInfo property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            return property?.GetGetMethod() != null && property.GetSetMethod() != null && !IsInitOnly(property.GetSetMethod()) ? property : null;
        }

        private static bool IsInitOnly(MethodInfo setter) =>
            setter.ReturnParameter.GetRequiredCustomModifiers().Any(modifier => modifier.Name == "IsExternalInit");

        private static Type TypeOf(MemberInfo member) => member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType;

        private static Type Leaf(Type type) => type.IsArray ? Leaf(type.GetElementType()) : type.IsGenericType ? Leaf(type.GetGenericArguments()[0]) : type;

        private static bool TryDescribe(Type type, string declared, out string wireType, out string typeName, out string problem)
        {
            problem = null;
            if (declared != null)
            {
                wireType = declared;
                typeName = FomoxaWireTypes.ModelTypeName(type);
                problem = FomoxaWireTypes.IsWireTypeText(declared) ? null : $"[NetworkType(\"{declared}\")] is not a wire type";
                return problem == null;
            }

            wireType = null;
            typeName = null;
            if (type.IsEnum)
            {
                return TryDescribe(Enum.GetUnderlyingType(type), null, out wireType, out typeName, out problem);
            }

            if (type.IsArray)
            {
                problem = type == typeof(byte[]) ? "use ReadOnlyMemory<byte>" : "use List<T> for a field with several elements";
            }
            else if (Nullable.GetUnderlyingType(type) != null)
            {
                problem = "a nullable field cannot travel; send a bool next to it, or mark the field [NetworkIgnore]";
            }
            else if (type == typeof(ReadOnlyMemory<byte>))
            {
                wireType = "bytes";
                typeName = FomoxaWireTypes.ModelTypeName(type);
            }
            else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                return TryDescribeList(type.GetGenericArguments()[0], out wireType, out typeName, out problem);
            }
            else if (type.IsGenericType)
            {
                problem = type.GetGenericTypeDefinition() == typeof(ReadOnlyMemory<>) ? "only ReadOnlyMemory<byte> can travel" : "the only generic types that travel are List<T> and ReadOnlyMemory<byte>";
            }
            else if (!FomoxaWireTypes.TryInfer(type, false, null, out wireType, out typeName, out _))
            {
                problem = "it is not a primitive, an enum, a Unity type, a [NetworkData] class or a [Network] model; mark the field [NetworkIgnore], or give it [NetworkType(\"...\")]";
            }

            return problem == null;
        }

        private static bool TryDescribeList(Type element, out string wireType, out string typeName, out string problem)
        {
            wireType = null;
            typeName = null;
            if (element.IsGenericType && element.GetGenericTypeDefinition() == typeof(List<>))
            {
                problem = "a list of lists cannot travel; put the inner list in a [NetworkData] class and send a list of that class";
                return false;
            }

            if (element.FullName != null && FomoxaUnityTypes.TryGetWireTypeName(element.FullName, out _))
            {
                problem = "a list of Unity types cannot travel; put the value in a [NetworkData] class and send a list of that class";
                return false;
            }

            if (!TryDescribe(element, null, out string elementWireType, out string elementTypeName, out problem))
            {
                return false;
            }

            wireType = "Array<" + elementWireType + ">";
            typeName = "global::System.Collections.Generic.List<" + elementTypeName + ">";
            return true;
        }

        private static string Initializer(Type type, string typeName)
        {
            if (type == typeof(string))
            {
                return "string.Empty";
            }

            return type.IsClass && !type.IsArray && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null ? "new " + typeName + "()" : null;
        }

        private static bool Contains(Type root, Type type, Dictionary<Type, List<MemberInfo>> nested, HashSet<Type> seen) =>
            nested.TryGetValue(type, out List<MemberInfo> members)
            && members.Select(TypeOf).Any(member => member == root || (seen.Add(member) && Contains(root, member, nested, seen)));

        private static string Readable(Type type) => FomoxaWireTypes.Readable(type);
    }
}
