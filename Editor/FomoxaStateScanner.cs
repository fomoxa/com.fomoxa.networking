using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Fomoxa.Networking;
using UnityEditor;
using UnityEditor.Compilation;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaStateScanner
    {
        private const BindingFlags DeclaredFields = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        private const BindingFlags DeclaredMethods = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private const string GeneratedRegistration = "OnRegisterGeneratedState";

        private static readonly string[] PackageAssemblyPrefixes = { "Fomoxa.Unity", "Fomoxa.Networking" };
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$");

        public static IReadOnlyList<Type> TypesForThisEditor()
        {
            var assemblies = new HashSet<string>(
                CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                    .Select(assembly => assembly.name)
                    .Where(name => !PackageAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))));
            return TypeCache.GetFieldsWithAttribute<NetworkStateAttribute>()
                .Select(field => field.DeclaringType)
                .Distinct()
                .SelectMany(type => new[] { type }.Concat(TypeCache.GetTypesDerivedFrom(type)))
                .Distinct()
                .Where(type => assemblies.Contains(type.Assembly.GetName().Name))
                .ToList();
        }

        public static IReadOnlyList<StateDeclaration> Scan(IEnumerable<Type> types, out string error)
        {
            var declarations = new List<StateDeclaration>();
            var byModel = new Dictionary<string, Type>(StringComparer.Ordinal);
            foreach (Type type in types.Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal))
            {
                List<FieldInfo> fields = StateFields(type);
                if (fields.Count == 0)
                {
                    continue;
                }

                if (!typeof(NetworkBehaviour).IsAssignableFrom(type))
                {
                    error = $"[NetworkState] {Describe(fields[0])} is not a field of a NetworkBehaviour";
                    return null;
                }

                List<FieldInfo> values = fields.Where(field => !IsCollection(field.FieldType)).ToList();
                if (type.IsAbstract || type.ContainsGenericParameters || values.Count == 0)
                {
                    continue;
                }

                NetworkStateModelAttribute options = type.GetCustomAttribute<NetworkStateModelAttribute>(false);
                string model = options?.Model ?? type.Name + "State";
                if (!Identifier.IsMatch(model))
                {
                    error = $"[NetworkStateModel] {type.FullName} names its model \"{model}\", which is not a C# identifier";
                    return null;
                }

                if (byModel.TryGetValue(model, out Type other))
                {
                    error = $"{other.FullName} and {type.FullName} both name their state model \"{model}\"; give one of them another name with [NetworkStateModel(\"...\")]";
                    return null;
                }

                if (!TryReadFields(model, values, out List<RpcField> stateFields, out error))
                {
                    return null;
                }

                byModel.Add(model, type);
                declarations.Add(new StateDeclaration(type.FullName, model, options?.OnlyWhenDirty ?? false, stateFields));
            }

            error = null;
            return declarations;
        }

        public static IReadOnlyList<string> CheckRegistered(IEnumerable<Type> types)
        {
            var errors = new List<string>();
            foreach (Type type in types.Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal))
            {
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(NetworkBehaviour).IsAssignableFrom(type) || StateFields(type).Count == 0)
                {
                    continue;
                }

                if (type.GetMethod(GeneratedRegistration, DeclaredMethods) == null)
                {
                    errors.Add($"[NetworkState] fields of {type.FullName}: the source generator of com.fomoxa.networking has not registered them; {type.FullName} and every base type with [NetworkState] fields must be partial and compiled with the generator, and the Console must show no FOMOXA errors");
                }
            }

            return errors;
        }

        private static bool IsCollection(Type type)
        {
            if (!type.IsGenericType)
            {
                return false;
            }

            Type definition = type.GetGenericTypeDefinition();
            return definition == typeof(NetworkList<>) || definition == typeof(NetworkDictionary<,>) || definition == typeof(NetworkSet<>);
        }

        private static List<FieldInfo> StateFields(Type type)
        {
            var chain = new List<Type>();
            for (Type current = type; current != null && current != typeof(NetworkBehaviour); current = current.BaseType)
            {
                chain.Insert(0, current);
            }

            return chain
                .SelectMany(link => link.GetFields(DeclaredFields)
                    .Where(field => field.GetCustomAttribute<NetworkStateAttribute>(false) != null)
                    .OrderBy(field => field.MetadataToken))
                .ToList();
        }

        private static bool TryReadFields(string model, List<FieldInfo> fields, out List<RpcField> stateFields, out string error)
        {
            stateFields = new List<RpcField>(fields.Count);
            var byName = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            foreach (FieldInfo field in fields)
            {
                string where = Describe(field);
                if (field.IsStatic)
                {
                    error = $"[NetworkState] {where} is static; a state field belongs to an instance";
                    return false;
                }

                if (field.IsInitOnly)
                {
                    error = $"[NetworkState] {where} is readonly; the client writes received state into it";
                    return false;
                }

                NetworkStateAttribute attribute = field.GetCustomAttribute<NetworkStateAttribute>(false);
                if (!FomoxaWireTypes.TryInfer(field.FieldType, attribute.WireType != null, attribute.WireType, out string wireType, out string typeName, out string initializer))
                {
                    error = $"[NetworkState] {where} has the type {FomoxaWireTypes.Readable(field.FieldType)}, whose wire type com.fomoxa.networking cannot infer; give it [NetworkState(\"...\")]";
                    return false;
                }

                if (!FomoxaWireTypes.IsWireTypeText(wireType))
                {
                    error = $"[NetworkState] {where} has [NetworkState(\"{wireType}\")], which is not a wire type";
                    return false;
                }

                string name = FomoxaUnityCodecs.PascalCase(field.Name);
                if (!Identifier.IsMatch(name))
                {
                    error = $"[NetworkState] {where} gives no field name; rename the field";
                    return false;
                }

                if (name == model)
                {
                    error = $"[NetworkState] {where} gives the field {name}, the name of its model; rename the field or the model";
                    return false;
                }

                if (byName.TryGetValue(name, out FieldInfo other))
                {
                    error = $"[NetworkState] {Describe(other)} and {where} both give the field {name} of the state model {model}; rename one of them";
                    return false;
                }

                byName.Add(name, field);
                stateFields.Add(new RpcField(name, wireType, typeName, initializer));
            }

            error = null;
            return true;
        }

        private static string Describe(FieldInfo field) => field.DeclaringType.FullName + "." + field.Name;
    }
}
