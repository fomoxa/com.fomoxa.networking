using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed partial class FomoxaMessageScannerTest
    {
        private sealed partial class Lobby : NetworkMessageBehaviour
        {
            [ServerMessage]
            private void Join(ulong peerId, string name, int team)
            {
            }

            [ClientMessage("LobbyWelcome", Channel = Channel.Unreliable)]
            private void Greet(ulong host, Vector3 spawn)
            {
            }

            [ServerMessage]
            private void Ready()
            {
            }

            private void NotAMessage()
            {
            }
        }

        private sealed partial class Room : NetworkMessageBehaviour
        {
            [ServerMessage]
            private void Join(string name)
            {
            }
        }

        private sealed partial class Clash : NetworkMessageBehaviour
        {
            [ClientMessage("LobbyJoin")]
            private void Enter()
            {
            }
        }

        private sealed partial class Typed : NetworkMessageBehaviour
        {
            [ClientMessage]
            private void Show([NetworkType("Array<u32>")] List<uint> values)
            {
            }
        }

        private sealed partial class Gate : NetworkAuthenticator
        {
            [ServerAuthenticationMessage]
            private void Enter(ServerAuthenticationContext context, string name, int team)
            {
            }

            [ClientAuthenticationMessage("GateWelcome", Channel = Channel.Unreliable)]
            private void Greet(ClientAuthenticationContext context, ulong host)
            {
            }
        }

        private sealed partial class GateClash : NetworkAuthenticator
        {
            [ClientAuthenticationMessage("LobbyJoin")]
            private void Enter(ClientAuthenticationContext context)
            {
            }
        }

        [Test]
        public void DefaultModelIsTypeAndMethodNameAndValuesBecomeFields()
        {
            IReadOnlyList<MessageDeclaration> messages = Scan(typeof(Lobby));

            Assert.AreEqual(new[] { "Greet", "Join", "Ready" }, messages.Select(message => message.Method));
            Assert.AreEqual(new[] { "LobbyWelcome", "LobbyJoin", "LobbyReady" }, messages.Select(message => message.Model));
            Assert.AreEqual(new[] { Channel.Unreliable, Channel.ReliableOrdered, Channel.ReliableOrdered }, messages.Select(message => message.Channel));
            Assert.AreEqual(typeof(Lobby).FullName, messages[0].Type);
            Assert.AreEqual(new[] { "Host", "Spawn" }, messages[0].Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "u64", "Vector3" }, messages[0].Fields.Select(field => field.WireType));
            Assert.AreEqual(new[] { "Name", "Team" }, messages[1].Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "string", "i32" }, messages[1].Fields.Select(field => field.WireType));
            Assert.IsEmpty(messages[2].Fields);
        }

        [Test]
        public void TheFirstUlongOfAServerMessageIsThePeerIdAndOtherwiseAValue()
        {
            Assert.AreEqual(new[] { "Name", "Team" }, Scan(typeof(Lobby)).Single(message => message.Method == "Join").Fields.Select(field => field.Name));
            Assert.AreEqual("Host", Scan(typeof(Lobby)).Single(message => message.Method == "Greet").Fields[0].Name);
        }

        [Test]
        public void NetworkTypeOverridesTheWireType()
        {
            Assert.AreEqual("Array<u32>", Scan(typeof(Typed)).Single().Fields[0].WireType);
        }

        [Test]
        public void SameMethodNameInTwoTypesGivesTwoModels()
        {
            CollectionAssert.AreEquivalent(
                new[] { "LobbyWelcome", "LobbyJoin", "LobbyReady", "RoomJoin" },
                Scan(typeof(Lobby), typeof(Room)).Select(message => message.Model));
        }

        [Test]
        public void TwoMessagesWithOneModelNameAreAnError()
        {
            Assert.AreEqual(
                $"[ServerMessage] {typeof(Clash).FullName}.Enter and {typeof(Lobby).FullName}.Join both name their model \"LobbyJoin\"; give one of them another name with [ServerMessage(\"...\")]",
                Error(Methods(typeof(Clash), typeof(Lobby)), Array.Empty<string>()));
        }

        [Test]
        public void AModelNameAnRpcOrAStateUsesIsAnError()
        {
            Assert.AreEqual(
                $"[ServerMessage] {typeof(Room).FullName}.Join names its model \"RoomJoin\", which an RPC or a state already uses; give the message another name with [ServerMessage(\"...\")]",
                Error(Methods(typeof(Room)), new[] { "RoomJoin" }));
        }

        [Test]
        public void AnAuthenticationMessageLeavesItsContextOutOfTheModel()
        {
            IReadOnlyList<MessageDeclaration> messages = Scan(typeof(Gate));

            Assert.AreEqual(new[] { "Enter", "Greet" }, messages.Select(message => message.Method));
            Assert.AreEqual(new[] { "GateEnter", "GateWelcome" }, messages.Select(message => message.Model));
            Assert.AreEqual(new[] { Channel.ReliableOrdered, Channel.Unreliable }, messages.Select(message => message.Channel));
            Assert.AreEqual(new[] { "Name", "Team" }, messages[0].Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "Host" }, messages[1].Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "u64" }, messages[1].Fields.Select(field => field.WireType));
        }

        [Test]
        public void AnAuthenticationMessageAndAMessageWithOneModelNameAreAnError()
        {
            Assert.AreEqual(
                $"[ServerMessage] {typeof(GateClash).FullName}.Enter and {typeof(Lobby).FullName}.Join both name their model \"LobbyJoin\"; give one of them another name with [ServerMessage(\"...\")]",
                Error(Methods(typeof(GateClash), typeof(Lobby)), Array.Empty<string>()));
        }

        [Test]
        public void TheEditorDoesNotScanThePackageOrTestAssemblies()
        {
            IReadOnlyList<MethodInfo> methods = FomoxaMessageScanner.MethodsForThisEditor();

            CollectionAssert.DoesNotContain(methods.Select(method => method.DeclaringType), typeof(Lobby));
            CollectionAssert.DoesNotContain(methods.Select(method => method.DeclaringType), typeof(ChatMessageBehaviour));
            Assert.IsFalse(methods.Any(method => method.DeclaringType.Assembly.GetName().Name.StartsWith("Fomoxa.Unity", StringComparison.Ordinal)));
        }

        private static IReadOnlyList<MessageDeclaration> Scan(params Type[] types)
        {
            IReadOnlyList<MessageDeclaration> messages = FomoxaMessageScanner.Scan(Methods(types), Array.Empty<string>(), out string error);
            Assert.IsNull(error);
            return messages;
        }

        private static string Error(IEnumerable<MethodInfo> methods, IEnumerable<string> otherModels)
        {
            Assert.IsNull(FomoxaMessageScanner.Scan(methods, otherModels, out string error));
            return error;
        }

        private static IEnumerable<MethodInfo> Methods(params Type[] types) =>
            types.SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
    }
}
