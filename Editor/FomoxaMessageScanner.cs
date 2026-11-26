using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fomoxa.Networking;
using UnityEditor;
using UnityEditor.Compilation;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaMessageScanner
    {
        public static IReadOnlyList<MethodInfo> MethodsForThisEditor()
        {
            var assemblies = new HashSet<string>(
                CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                    .Select(assembly => assembly.name)
                    .Where(name => !FomoxaRpcScanner.PackageAssemblyPrefixes.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal))));
            return TypeCache.GetMethodsWithAttribute<ServerMessageAttribute>()
                .Concat(TypeCache.GetMethodsWithAttribute<ClientMessageAttribute>())
                .Distinct()
                .Where(method => assemblies.Contains(method.DeclaringType.Assembly.GetName().Name))
                .ToList();
        }

        public static IReadOnlyList<MessageDeclaration> Scan(IEnumerable<MethodInfo> methods, IEnumerable<string> otherModels, out string error)
        {
            var taken = new HashSet<string>(otherModels, StringComparer.Ordinal);
            var declarations = new List<MessageDeclaration>();
            var byModel = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
            foreach (MethodInfo method in methods
                .Distinct()
                .OrderBy(method => method.DeclaringType.FullName, StringComparer.Ordinal)
                .ThenBy(method => method.Name, StringComparer.Ordinal))
            {
                if (!TryReadAttribute(method, out string attributeName, out string declaredModel, out Channel channel, out ParameterInfo[] values, out error))
                {
                    if (error != null)
                    {
                        return null;
                    }

                    continue;
                }

                Type type = method.DeclaringType;
                string where = Describe(method);
                if (!typeof(NetworkMessageBehaviour).IsAssignableFrom(type))
                {
                    error = $"[{attributeName}] {where} is not a method of a NetworkMessageBehaviour";
                    return null;
                }

                if (type.ContainsGenericParameters || method.IsGenericMethodDefinition)
                {
                    error = $"[{attributeName}] {where} is generic; a message is a non-generic method of a non-generic NetworkMessageBehaviour";
                    return null;
                }

                string model = declaredModel ?? type.Name + method.Name;
                if (!FomoxaRpcScanner.Identifier.IsMatch(model))
                {
                    error = $"[{attributeName}] {where} names its model \"{model}\", which is not a C# identifier";
                    return null;
                }

                if (byModel.TryGetValue(model, out MethodInfo other))
                {
                    error = $"[{attributeName}] {Describe(other)} and {where} both name their model \"{model}\"; give one of them another name with [{attributeName}(\"...\")]";
                    return null;
                }

                if (taken.Contains(model))
                {
                    error = $"[{attributeName}] {where} names its model \"{model}\", which an RPC or a state already uses; give the message another name with [{attributeName}(\"...\")]";
                    return null;
                }

                if (!FomoxaRpcScanner.TryReadFields(attributeName, where, model, "a message", values, out List<RpcField> fields, out error))
                {
                    return null;
                }

                byModel.Add(model, method);
                declarations.Add(new MessageDeclaration(type.FullName, method.Name, model, channel, fields));
            }

            error = null;
            return declarations;
        }

        private static bool TryReadAttribute(MethodInfo method, out string attributeName, out string model, out Channel channel, out ParameterInfo[] values, out string error)
        {
            ParameterInfo[] parameters = method.GetParameters();
            ServerMessageAttribute server = method.GetCustomAttribute<ServerMessageAttribute>(false);
            ClientMessageAttribute client = method.GetCustomAttribute<ClientMessageAttribute>(false);
            if (server != null && client != null)
            {
                error = $"{Describe(method)} carries [ServerMessage] and [ClientMessage]; a message method carries one of them";
                attributeName = null;
                model = null;
                channel = default;
                values = null;
                return false;
            }

            error = null;
            if (server != null)
            {
                values = parameters.Length > 0 && parameters[0].ParameterType == typeof(ulong) ? parameters.Skip(1).ToArray() : parameters;
                attributeName = "ServerMessage";
                model = server.Model;
                channel = server.Channel;
                return true;
            }

            if (client != null)
            {
                values = parameters;
                attributeName = "ClientMessage";
                model = client.Model;
                channel = client.Channel;
                return true;
            }

            attributeName = null;
            model = null;
            channel = default;
            values = null;
            return false;
        }

        private static string Describe(MethodInfo method) => method.DeclaringType.FullName + "." + method.Name;
    }
}
