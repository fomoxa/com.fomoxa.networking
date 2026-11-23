using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System;
using Fomoxa.Networking;
using UnityEditor.Compilation;
using UnityEditor;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaRpcScanner
    {
        private static readonly string[] PackageAssemblyPrefixes = { "Fomoxa.Unity", "Fomoxa.Networking" };
        private const string NetworkRpcName = "NetworkRpc";
        private const string NetworkAttributeName = "Fomoxa.NetworkAttribute";

        private static readonly Dictionary<Type, (string WireType, string TypeName)> Primitives = new Dictionary<Type, (string, string)>
        {
            [typeof(bool)] = ("bool", "bool"),
            [typeof(sbyte)] = ("i8", "sbyte"),
            [typeof(byte)] = ("u8", "byte"),
            [typeof(short)] = ("i16", "short"),
            [typeof(ushort)] = ("u16", "ushort"),
            [typeof(int)] = ("i32", "int"),
            [typeof(uint)] = ("u32", "uint"),
            [typeof(long)] = ("i64", "long"),
            [typeof(ulong)] = ("u64", "ulong"),
            [typeof(float)] = ("f32", "float"),
            [typeof(double)] = ("f64", "double"),
            [typeof(string)] = ("string", "string"),
        };

        private static readonly Regex Identifier = new Regex(@"^[A-Za-z_][A-Za-z0-9_]*$");

        public static IReadOnlyList<MethodInfo> MethodsForThisEditor()
        {
            var assemblies = new HashSet<string>(
                CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                    .Select(assembly => assembly.name)
                    .Where(name => !PackageAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))));
            return TypeCache.GetMethodsWithAttribute<NetworkRpcAttribute>()
                .Concat(TypeCache.GetMethodsWithAttribute<ServerRpcAttribute>())
                .Concat(TypeCache.GetMethodsWithAttribute<ClientRpcAttribute>())
                .Distinct()
                .Where(method => assemblies.Contains(method.DeclaringType.Assembly.GetName().Name))
                .ToList();
        }

        public static IReadOnlyList<RpcDeclaration> Scan(IEnumerable<MethodInfo> methods, out string error)
        {
            var declarations = new List<RpcDeclaration>();
            var byModel = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
            foreach (MethodInfo method in methods
                .Distinct()
                .OrderBy(method => method.DeclaringType.FullName, StringComparer.Ordinal)
                .ThenBy(method => method.Name, StringComparer.Ordinal))
            {
                if (!TryReadAttribute(method, out string attributeName, out string declaredModel, out Channel channel, out ParameterInfo[] values))
                {
                    continue;
                }

                Type type = method.DeclaringType;
                string where = Describe(method);
                if (!typeof(NetworkBehaviour).IsAssignableFrom(type))
                {
                    error = $"[{attributeName}] {where} is not a method of a NetworkBehaviour";
                    return null;
                }

                if (type.ContainsGenericParameters || method.IsGenericMethodDefinition)
                {
                    error = $"[{attributeName}] {where} is generic; an RPC is a non-generic method of a non-generic NetworkBehaviour";
                    return null;
                }

                if (attributeName == NetworkRpcName && method.GetParameters().Length != 0)
                {
                    error = $"[{attributeName}] {where} has parameters; an RPC with a parameter takes a [Network] model and is registered with its adapter";
                    return null;
                }

                string model = declaredModel ?? type.Name + method.Name;
                if (!Identifier.IsMatch(model))
                {
                    error = $"[{attributeName}] {where} names its model \"{model}\", which is not a C# identifier";
                    return null;
                }

                if (byModel.TryGetValue(model, out MethodInfo other))
                {
                    error = $"[{attributeName}] {Describe(other)} and {where} both name their model \"{model}\"; give one of them another name with [{attributeName}(\"...\")]";
                    return null;
                }

                if (!TryReadFields(attributeName, where, model, values, out List<RpcField> fields, out error))
                {
                    return null;
                }

                byModel.Add(model, method);
                declarations.Add(new RpcDeclaration(type.FullName, method.Name, model, channel, fields));
            }

            error = null;
            return declarations;
        }

        private static bool TryReadAttribute(MethodInfo method, out string attributeName, out string model, out Channel channel, out ParameterInfo[] values)
        {
            NetworkRpcAttribute networkRpc = method.GetCustomAttribute<NetworkRpcAttribute>(false);
            if (networkRpc != null)
            {
                attributeName = NetworkRpcName;
                model = networkRpc.Model;
                channel = networkRpc.Channel;
                values = Array.Empty<ParameterInfo>();
                return true;
            }

            ParameterInfo[] parameters = method.GetParameters();
            ServerRpcAttribute serverRpc = method.GetCustomAttribute<ServerRpcAttribute>(false);
            if (serverRpc != null)
            {
                values = parameters.Length > 0 && parameters[0].ParameterType == typeof(ulong) ? parameters.Skip(1).ToArray() : parameters;
                attributeName = "ServerRpc";
                model = serverRpc.Model;
                channel = serverRpc.Channel;
                return !IsModelRpc(values);
            }

            ClientRpcAttribute clientRpc = method.GetCustomAttribute<ClientRpcAttribute>(false);
            if (clientRpc != null)
            {
                values = parameters;
                attributeName = "ClientRpc";
                model = clientRpc.Model;
                channel = clientRpc.Channel;
                return !IsModelRpc(values);
            }

            attributeName = null;
            model = null;
            channel = default;
            values = null;
            return false;
        }

        private static bool IsModelRpc(ParameterInfo[] values) => values.Length == 1 && IsModel(values[0].ParameterType);

        private static bool IsModel(Type type) =>
            type.GetCustomAttributesData().Any(attribute => attribute.AttributeType.FullName == NetworkAttributeName);

        private static bool TryReadFields(string attributeName, string where, string model, ParameterInfo[] values, out List<RpcField> fields, out string error)
        {
            fields = new List<RpcField>(values.Length);
            var byName = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ParameterInfo value in values)
            {
                Type type = value.ParameterType;
                if (type.IsByRef)
                {
                    error = $"[{attributeName}] {where}: the parameter {value.Name} is passed by reference; an RPC parameter is a value";
                    return false;
                }

                if (!TryWireType(value, out string wireType, out string typeName, out string initializer))
                {
                    error = $"[{attributeName}] {where}: the parameter {value.Name} has the type {CSharpName(type).Replace("global::", "")}, whose wire type com.fomoxa.networking cannot infer; give the parameter [NetworkType(\"...\")]";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(wireType) || wireType.Any(character => character == '"' || character == '\\' || char.IsControl(character)))
                {
                    error = $"[{attributeName}] {where}: the parameter {value.Name} has [NetworkType(\"{wireType}\")], which is not a wire type";
                    return false;
                }

                string name = FomoxaUnityCodecs.PascalCase(value.Name);
                if (!Identifier.IsMatch(name))
                {
                    error = $"[{attributeName}] {where}: the parameter {value.Name} gives no field name; rename the parameter";
                    return false;
                }

                if (name == model)
                {
                    error = $"[{attributeName}] {where}: the parameter {value.Name} gives the field {name}, the name of its model; rename the parameter or the model";
                    return false;
                }

                if (byName.TryGetValue(name, out string other))
                {
                    error = $"[{attributeName}] {where}: the parameters {other} and {value.Name} both give the field {name}; rename one of them";
                    return false;
                }

                byName.Add(name, value.Name);
                fields.Add(new RpcField(name, wireType, typeName, initializer));
            }

            error = null;
            return true;
        }

        private static bool TryWireType(ParameterInfo value, out string wireType, out string typeName, out string initializer)
        {
            Type type = value.ParameterType;
            bool isPrimitive = Primitives.TryGetValue(type, out (string WireType, string TypeName) primitive);
            typeName = isPrimitive ? primitive.TypeName : CSharpName(type);
            initializer = type == typeof(string)
                ? "string.Empty"
                : type.IsClass && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) != null ? "new " + typeName + "()" : null;

            NetworkTypeAttribute declared = value.GetCustomAttribute<NetworkTypeAttribute>(false);
            if (declared != null)
            {
                wireType = declared.WireType;
                return true;
            }

            if (isPrimitive)
            {
                wireType = primitive.WireType;
                return true;
            }

            if (type.FullName != null && FomoxaUnityTypes.TryGetWireTypeName(type.FullName, out wireType))
            {
                return true;
            }

            if (IsModel(type))
            {
                wireType = type.Name;
                return true;
            }

            wireType = null;
            return false;
        }

        private static string CSharpName(Type type)
        {
            if (type.IsArray)
            {
                return CSharpName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
            }

            if (type.IsGenericType)
            {
                string definition = type.GetGenericTypeDefinition().FullName;
                return "global::" + definition.Substring(0, definition.IndexOf('`')).Replace('+', '.')
                    + "<" + string.Join(", ", type.GetGenericArguments().Select(CSharpName)) + ">";
            }

            return "global::" + type.FullName.Replace('+', '.');
        }

        private static string Describe(MethodInfo method) => method.DeclaringType.FullName + "." + method.Name;
    }
}
