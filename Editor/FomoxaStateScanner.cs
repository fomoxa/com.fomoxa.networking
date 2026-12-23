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

        private static readonly string[] PackageAssemblyPrefixes = { "Fomoxa.Unity", "Fomoxa.Networking" };
        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$");

        private static readonly Kind[] Kinds =
        {
            new Kind(StateKind.State, typeof(NetworkStateAttribute), "NetworkState", "state", "State", "NetworkStateModel", "OnRegisterGeneratedState"),
            new Kind(StateKind.Input, typeof(NetworkInputAttribute), "NetworkInput", "input", "Input", "NetworkInputModel", "OnRegisterGeneratedInput"),
            new Kind(StateKind.Reconcile, typeof(NetworkReconcileAttribute), "NetworkReconcile", "reconcile", "Reconcile", "NetworkReconcileModel", "OnRegisterGeneratedInput"),
        };

        public static IReadOnlyList<Type> TypesForThisEditor()
        {
            var assemblies = new HashSet<string>(
                CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                    .Select(assembly => assembly.name)
                    .Where(name => !PackageAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))));
            return TypeCache.GetFieldsWithAttribute<NetworkStateAttribute>()
                .Concat(TypeCache.GetFieldsWithAttribute<NetworkInputAttribute>())
                .Concat(TypeCache.GetFieldsWithAttribute<NetworkReconcileAttribute>())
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
                foreach (Kind kind in Kinds)
                {
                    List<FieldInfo> fields = TaggedFields(type, kind.Attribute);
                    if (fields.Count == 0)
                    {
                        continue;
                    }

                    if (!typeof(NetworkBehaviour).IsAssignableFrom(type))
                    {
                        error = $"[{kind.Label}] {Describe(fields[0])} is not a field of a NetworkBehaviour";
                        return null;
                    }

                    List<FieldInfo> values = kind.Value == StateKind.State ? fields.Where(field => !IsCollection(field.FieldType)).ToList() : fields;
                    if (type.IsAbstract || type.ContainsGenericParameters || values.Count == 0)
                    {
                        continue;
                    }

                    string model = ModelName(type, kind, out bool onlyWhenDirty);
                    if (!Identifier.IsMatch(model))
                    {
                        error = $"[{kind.ModelLabel}] {type.FullName} names its model \"{model}\", which is not a C# identifier";
                        return null;
                    }

                    if (byModel.TryGetValue(model, out Type other))
                    {
                        error = $"{other.FullName} and {type.FullName} both name their {kind.Noun} model \"{model}\"; give one of them another name with [{kind.ModelLabel}(\"...\")]";
                        return null;
                    }

                    if (!TryReadFields(kind, model, values, out List<RpcField> modelFields, out error))
                    {
                        return null;
                    }

                    byModel.Add(model, type);
                    declarations.Add(new StateDeclaration(type.FullName, model, kind.Value, onlyWhenDirty, modelFields));
                }
            }

            error = null;
            return declarations;
        }

        public static IReadOnlyList<string> CheckRegistered(IEnumerable<Type> types)
        {
            var errors = new List<string>();
            foreach (Type type in types.Distinct().OrderBy(type => type.FullName, StringComparer.Ordinal))
            {
                if (type.IsAbstract || type.ContainsGenericParameters || !typeof(NetworkBehaviour).IsAssignableFrom(type))
                {
                    continue;
                }

                NetworkStateModelAttribute options = type.GetCustomAttribute<NetworkStateModelAttribute>(false);
                if (options != null && options.SendInterval < 1)
                {
                    errors.Add($"[NetworkStateModel] {type.FullName}: SendInterval is {options.SendInterval}; it is at least 1 tick");
                }

                foreach (Kind kind in Kinds.Where(kind => kind.Value != StateKind.Reconcile))
                {
                    if (TaggedFields(type, kind.Attribute).Count > 0 && type.GetMethod(kind.Registration, DeclaredMethods) == null)
                    {
                        errors.Add($"[{kind.Label}] fields of {type.FullName}: the source generator of com.fomoxa.networking has not registered them; {type.FullName} and every base type with [{kind.Label}] fields must be partial and compiled with the generator, and the Console must show no FOMOXA errors");
                    }
                }
            }

            return errors;
        }

        private static string ModelName(Type type, Kind kind, out bool onlyWhenDirty)
        {
            onlyWhenDirty = false;
            switch (kind.Value)
            {
                case StateKind.Input:
                    return type.GetCustomAttribute<NetworkInputModelAttribute>(false)?.Model ?? type.Name + kind.Suffix;
                case StateKind.Reconcile:
                    return type.GetCustomAttribute<NetworkReconcileModelAttribute>(false)?.Model ?? type.Name + kind.Suffix;
                default:
                    NetworkStateModelAttribute options = type.GetCustomAttribute<NetworkStateModelAttribute>(false);
                    onlyWhenDirty = options?.OnlyWhenDirty ?? false;
                    return options?.Model ?? type.Name + kind.Suffix;
            }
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

        private static List<FieldInfo> TaggedFields(Type type, Type attribute)
        {
            var chain = new List<Type>();
            for (Type current = type; current != null && current != typeof(NetworkBehaviour); current = current.BaseType)
            {
                chain.Insert(0, current);
            }

            return chain
                .SelectMany(link => link.GetFields(DeclaredFields)
                    .Where(field => field.GetCustomAttribute(attribute, false) != null)
                    .OrderBy(field => field.MetadataToken))
                .ToList();
        }

        private static string WireTypeOf(FieldInfo field, Kind kind)
        {
            switch (field.GetCustomAttribute(kind.Attribute, false))
            {
                case NetworkInputAttribute input:
                    return input.WireType;
                case NetworkReconcileAttribute reconcile:
                    return reconcile.WireType;
                case NetworkStateAttribute state:
                    return state.WireType;
                default:
                    return null;
            }
        }

        private static bool TryReadFields(Kind kind, string model, List<FieldInfo> fields, out List<RpcField> modelFields, out string error)
        {
            modelFields = new List<RpcField>(fields.Count);
            var byName = new Dictionary<string, FieldInfo>(StringComparer.Ordinal);
            foreach (FieldInfo field in fields)
            {
                string where = Describe(field);
                if (field.IsStatic)
                {
                    error = $"[{kind.Label}] {where} is static; a {kind.Noun} field belongs to an instance";
                    return false;
                }

                if (field.IsInitOnly)
                {
                    error = $"[{kind.Label}] {where} is readonly; the package writes received values into it";
                    return false;
                }

                string declared = WireTypeOf(field, kind);
                if (!FomoxaWireTypes.TryInfer(field.FieldType, declared != null, declared, out string wireType, out string typeName, out string initializer))
                {
                    error = $"[{kind.Label}] {where} has the type {FomoxaWireTypes.Readable(field.FieldType)}, whose wire type com.fomoxa.networking cannot infer; give it [{kind.Label}(\"...\")]";
                    return false;
                }

                if (!FomoxaWireTypes.IsWireTypeText(wireType))
                {
                    error = $"[{kind.Label}] {where} has [{kind.Label}(\"{wireType}\")], which is not a wire type";
                    return false;
                }

                string name = FomoxaUnityCodecs.PascalCase(field.Name);
                if (!Identifier.IsMatch(name))
                {
                    error = $"[{kind.Label}] {where} gives no field name; rename the field";
                    return false;
                }

                if (name == model)
                {
                    error = $"[{kind.Label}] {where} gives the field {name}, the name of its model; rename the field or the model";
                    return false;
                }

                if (byName.TryGetValue(name, out FieldInfo other))
                {
                    error = $"[{kind.Label}] {Describe(other)} and {where} both give the field {name} of the {kind.Noun} model {model}; rename one of them";
                    return false;
                }

                byName.Add(name, field);
                modelFields.Add(new RpcField(name, wireType, typeName, initializer));
            }

            error = null;
            return true;
        }

        private static string Describe(FieldInfo field) => field.DeclaringType.FullName + "." + field.Name;

        private sealed class Kind
        {
            public Kind(StateKind value, Type attribute, string label, string noun, string suffix, string modelLabel, string registration)
            {
                Value = value;
                Attribute = attribute;
                Label = label;
                Noun = noun;
                Suffix = suffix;
                ModelLabel = modelLabel;
                Registration = registration;
            }

            public StateKind Value { get; }

            public Type Attribute { get; }

            public string Label { get; }

            public string Noun { get; }

            public string Suffix { get; }

            public string ModelLabel { get; }

            public string Registration { get; }
        }
    }
}
