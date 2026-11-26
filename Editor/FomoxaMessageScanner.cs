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
                .Concat(TypeCache.GetMethodsWithAttribute<ServerAuthenticationMessageAttribute>())
                .Concat(TypeCache.GetMethodsWithAttribute<ClientAuthenticationMessageAttribute>())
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
                if (!TryReadAttribute(method, out MessageKind kind, out string declaredModel, out Channel channel, out error))
                {
                    if (error != null)
                    {
                        return null;
                    }

                    continue;
                }

                Type type = method.DeclaringType;
                string attributeName = kind.Attribute;
                string where = Describe(method);
                if (!kind.Root.IsAssignableFrom(type))
                {
                    error = $"[{attributeName}] {where} is not a method of a {kind.Root.Name}";
                    return null;
                }

                if (type.ContainsGenericParameters || method.IsGenericMethodDefinition)
                {
                    error = $"[{attributeName}] {where} is generic; a message is a non-generic method of a non-generic {kind.Root.Name}";
                    return null;
                }

                ParameterInfo[] values = kind.Values(method.GetParameters());
                if (values == null)
                {
                    error = $"[{attributeName}] {where} does not take a {kind.Leading.Name} as its first parameter";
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

        private static bool TryReadAttribute(MethodInfo method, out MessageKind kind, out string model, out Channel channel, out string error)
        {
            var found = new List<(MessageKind Kind, string Model, Channel Channel)>();
            ServerMessageAttribute server = method.GetCustomAttribute<ServerMessageAttribute>(false);
            if (server != null)
            {
                found.Add((MessageKind.Server, server.Model, server.Channel));
            }

            ClientMessageAttribute client = method.GetCustomAttribute<ClientMessageAttribute>(false);
            if (client != null)
            {
                found.Add((MessageKind.Client, client.Model, client.Channel));
            }

            ServerAuthenticationMessageAttribute serverAuthentication = method.GetCustomAttribute<ServerAuthenticationMessageAttribute>(false);
            if (serverAuthentication != null)
            {
                found.Add((MessageKind.ServerAuthentication, serverAuthentication.Model, serverAuthentication.Channel));
            }

            ClientAuthenticationMessageAttribute clientAuthentication = method.GetCustomAttribute<ClientAuthenticationMessageAttribute>(false);
            if (clientAuthentication != null)
            {
                found.Add((MessageKind.ClientAuthentication, clientAuthentication.Model, clientAuthentication.Channel));
            }

            kind = null;
            model = null;
            channel = default;
            if (found.Count > 1)
            {
                error = $"{Describe(method)} carries {string.Join(" and ", found.Select(entry => "[" + entry.Kind.Attribute + "]"))}; a message method carries one of them";
                return false;
            }

            error = null;
            if (found.Count == 0)
            {
                return false;
            }

            (kind, model, channel) = found[0];
            return true;
        }

        private sealed class MessageKind
        {
            public static readonly MessageKind Server = new MessageKind("ServerMessage", typeof(NetworkMessageBehaviour), typeof(ulong), false);
            public static readonly MessageKind Client = new MessageKind("ClientMessage", typeof(NetworkMessageBehaviour), null, false);
            public static readonly MessageKind ServerAuthentication = new MessageKind("ServerAuthenticationMessage", typeof(NetworkAuthenticator), typeof(ServerAuthenticationContext), true);
            public static readonly MessageKind ClientAuthentication = new MessageKind("ClientAuthenticationMessage", typeof(NetworkAuthenticator), typeof(ClientAuthenticationContext), true);

            private readonly bool leadingRequired;

            private MessageKind(string attribute, Type root, Type leading, bool leadingRequired)
            {
                Attribute = attribute;
                Root = root;
                Leading = leading;
                this.leadingRequired = leadingRequired;
            }

            public string Attribute { get; }

            public Type Root { get; }

            public Type Leading { get; }

            public ParameterInfo[] Values(ParameterInfo[] parameters)
            {
                bool leads = Leading != null && parameters.Length > 0 && parameters[0].ParameterType == Leading;
                if (leadingRequired && !leads)
                {
                    return null;
                }

                return leads ? parameters.Skip(1).ToArray() : parameters;
            }
        }

        private static string Describe(MethodInfo method) => method.DeclaringType.FullName + "." + method.Name;
    }
}
