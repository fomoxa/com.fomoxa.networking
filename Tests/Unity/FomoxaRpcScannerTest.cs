using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed partial class FomoxaRpcScannerTest
    {
        private sealed partial class Player : NetworkBehaviour
        {
            [ServerRpc]
            private void Jump()
            {
            }

            [ClientRpc("PlayerWave", Channel = Channel.Unreliable)]
            private void Greet()
            {
            }

            private void NotAnRpc()
            {
            }
        }

        private sealed partial class Vehicle : NetworkBehaviour
        {
            [ServerRpc]
            private void Jump()
            {
            }
        }

        private sealed partial class Clash : NetworkBehaviour
        {
            [ServerRpc("PlayerJump")]
            private void Leap()
            {
            }
        }

        private sealed partial class BadName : NetworkBehaviour
        {
            [ServerRpc("Not-A-Name")]
            private void Jump()
            {
            }
        }

        private sealed partial class Generic<T> : NetworkBehaviour
        {
            [ServerRpc]
            private void Jump()
            {
            }
        }

        private sealed partial class Attributed : NetworkBehaviour
        {
            [ServerRpc]
            private void Jump()
            {
            }

            [ServerRpc("AttributedLeap", Channel = Channel.Unreliable)]
            private void Hop(ulong peerId)
            {
            }

            [ClientRpc]
            private void Ping()
            {
            }

            [ServerRpc]
            private void Fire(ulong peerId, GeneratedValue value)
            {
            }

            [ClientRpc]
            private void Announce(GeneratedNotice notice)
            {
            }
        }

        private sealed partial class Gun : NetworkBehaviour
        {
            [ServerRpc]
            private void Fire(ulong peerId, Vector3 at, int count, string label, GeneratedNotice notice)
            {
            }

            [ServerRpc(Channel = Channel.Unreliable)]
            private void Aim(float yaw, [NetworkType("Array<u32>")] List<uint> targets)
            {
            }

            [ServerRpc]
            private void Select(ulong itemId)
            {
            }

            [ClientRpc("GunAnnounced")]
            private void Announce(ulong value, GeneratedNotice notice)
            {
            }

            [ServerRpc]
            private void Reload(GeneratedNotice notice)
            {
            }
        }

        private sealed partial class Uninferable : NetworkBehaviour
        {
            [ServerRpc]
            private void Drop(decimal amount)
            {
            }
        }

        private sealed partial class UninferableList : NetworkBehaviour
        {
            [ServerRpc]
            private void Mark(List<uint> targets)
            {
            }
        }

        private sealed partial class SameField : NetworkBehaviour
        {
            [ClientRpc]
            private void Move(int step, int Step)
            {
            }
        }

        private sealed partial class FieldLikeModel : NetworkBehaviour
        {
            [ClientRpc]
            private void Score(int fieldLikeModelScore)
            {
            }
        }

        private sealed partial class EmptyWireType : NetworkBehaviour
        {
            [ClientRpc]
            private void Score([NetworkType("")] int points)
            {
            }
        }

        private sealed partial class ShadowPlayer : NetworkBehaviour
        {
            [ClientRpc("PlayerJump")]
            private void Leap()
            {
            }
        }

        [Test]
        public void DefaultModelIsTypeAndMethodNameAndDefaultChannelIsReliable()
        {
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(Methods(typeof(Player)), out string error);

            Assert.IsNull(error);
            Assert.AreEqual(2, rpcs.Count);
            Assert.AreEqual(typeof(Player).FullName, rpcs[0].Type);
            Assert.AreEqual("Greet", rpcs[0].Method);
            Assert.AreEqual("PlayerWave", rpcs[0].Model);
            Assert.AreEqual(Channel.Unreliable, rpcs[0].Channel);
            Assert.AreEqual("Jump", rpcs[1].Method);
            Assert.AreEqual("PlayerJump", rpcs[1].Model);
            Assert.AreEqual(Channel.ReliableOrdered, rpcs[1].Channel);
        }

        [Test]
        public void SameMethodNameInTwoTypesGivesTwoModels()
        {
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(Methods(typeof(Vehicle), typeof(Player)), out string error);

            Assert.IsNull(error);
            CollectionAssert.AreEquivalent(new[] { "PlayerJump", "PlayerWave", "VehicleJump" }, rpcs.Select(rpc => rpc.Model));
        }

        [Test]
        public void EveryServerRpcAndClientRpcGetsAModelIncludingOnesWithAModelParameter()
        {
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(Methods(typeof(Attributed)), out string error);

            Assert.IsNull(error);
            Assert.AreEqual(new[] { "Announce", "Fire", "Hop", "Jump", "Ping" }, rpcs.Select(rpc => rpc.Method));
            Assert.AreEqual(new[] { "AttributedAnnounce", "AttributedFire", "AttributedLeap", "AttributedJump", "AttributedPing" }, rpcs.Select(rpc => rpc.Model));
            Assert.AreEqual(new[] { Channel.ReliableOrdered, Channel.ReliableOrdered, Channel.Unreliable, Channel.ReliableOrdered, Channel.ReliableOrdered }, rpcs.Select(rpc => rpc.Channel));
        }

        [Test]
        public void ValueParametersBecomeFieldsInDeclarationOrderWithTheirInferredWireTypes()
        {
            RpcDeclaration fire = Single(typeof(Gun), "Fire");

            Assert.AreEqual("GunFire", fire.Model);
            Assert.AreEqual(Channel.ReliableOrdered, fire.Channel);
            Assert.AreEqual(new[] { "At", "Count", "Label", "Notice" }, fire.Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "Vector3", "i32", "string", "GeneratedNotice" }, fire.Fields.Select(field => field.WireType));
            Assert.AreEqual(
                new[] { "global::UnityEngine.Vector3", "int", "string", "global::Fomoxa.Unity.Tests.Support.GeneratedNotice" },
                fire.Fields.Select(field => field.TypeName));
            Assert.AreEqual(
                new[] { null, null, "string.Empty", "new global::Fomoxa.Unity.Tests.Support.GeneratedNotice()" },
                fire.Fields.Select(field => field.Initializer));
        }

        private enum Grip : byte
        {
            Loose = 0,
        }

        private sealed partial class Hand : NetworkBehaviour
        {
            [ServerRpc]
            private void Hold(ulong peerId, Grip grip, DayOfWeek day)
            {
            }
        }

        [Test]
        public void AnEnumParameterIsANumberInTheModel()
        {
            RpcDeclaration hold = Single(typeof(Hand), "Hold");

            Assert.AreEqual(new[] { "u8", "i32" }, hold.Fields.Select(field => field.WireType));
            Assert.AreEqual(new[] { "byte", "int" }, hold.Fields.Select(field => field.TypeName));
            StringAssert.DoesNotContain("DayOfWeek", FomoxaGenerator.RpcModel(hold));
        }

        [Test]
        public void NetworkTypeOverridesTheWireTypeAndChannelAndModelComeFromTheAttribute()
        {
            RpcDeclaration aim = Single(typeof(Gun), "Aim");
            RpcDeclaration announce = Single(typeof(Gun), "Announce");

            Assert.AreEqual(Channel.Unreliable, aim.Channel);
            Assert.AreEqual("Targets", aim.Fields[1].Name);
            Assert.AreEqual("Array<u32>", aim.Fields[1].WireType);
            Assert.AreEqual("global::System.Collections.Generic.List<global::System.UInt32>", aim.Fields[1].TypeName);
            Assert.AreEqual("new global::System.Collections.Generic.List<global::System.UInt32>()", aim.Fields[1].Initializer);
            Assert.AreEqual("GunAnnounced", announce.Model);
        }

        [Test]
        public void FirstUlongOfAServerRpcIsThePeerIdAndAClientRpcHasNone()
        {
            Assert.IsEmpty(Single(typeof(Gun), "Select").Fields);
            RpcDeclaration announce = Single(typeof(Gun), "Announce");
            Assert.AreEqual(new[] { "Value", "Notice" }, announce.Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "u64", "GeneratedNotice" }, announce.Fields.Select(field => field.WireType));
        }

        [Test]
        public void ASingleModelParameterIsAValueOfTheGeneratedModel()
        {
            RpcDeclaration reload = Single(typeof(Gun), "Reload");

            Assert.AreEqual("GunReload", reload.Model);
            Assert.AreEqual(new[] { "Notice" }, reload.Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "GeneratedNotice" }, reload.Fields.Select(field => field.WireType));
        }

        [Test]
        public void ParameterlessRpcsHaveNoFields()
        {
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(Methods(typeof(Player), typeof(Vehicle)), out string error);

            Assert.IsNull(error);
            Assert.IsTrue(rpcs.All(rpc => rpc.Fields.Count == 0));
        }

        [Test]
        public void ParameterWhoseWireTypeCannotBeInferredIsAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(Uninferable)), out string error));
            StringAssert.Contains(".Drop: the parameter amount has the type System.Decimal, whose wire type com.fomoxa.networking cannot infer; give the parameter [NetworkType(\"...\")]", error);
        }

        [Test]
        public void UninferableGenericTypeIsNamedAsCSharpWritesIt()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(UninferableList)), out string error));
            StringAssert.Contains("the parameter targets has the type System.Collections.Generic.List<System.UInt32>, whose wire type", error);
        }

        [Test]
        public void TwoParametersGivingOneFieldAreAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(SameField)), out string error));
            StringAssert.Contains("the parameters step and Step both give the field Step", error);
        }

        [Test]
        public void ParameterGivingTheModelNameIsAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(FieldLikeModel)), out string error));
            StringAssert.Contains("gives the field FieldLikeModelScore, the name of its model", error);
        }

        [Test]
        public void EmptyNetworkTypeIsAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(EmptyWireType)), out string error));
            StringAssert.Contains("the parameter points has [NetworkType(\"\")], which is not a wire type", error);
        }

        [Test]
        public void ClientRpcClashingWithAServerRpcModelIsAnErrorNamingItsAttribute()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(Player), typeof(ShadowPlayer)), out string error));
            StringAssert.Contains("both name their model \"PlayerJump\"; give one of them another name with [ClientRpc(\"...\")]", error);
        }

        [Test]
        public void TwoRpcsWithOneModelNameAreAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(Player), typeof(Clash)), out string error));
            StringAssert.Contains("both name their model \"PlayerJump\"", error);
            StringAssert.Contains(typeof(Clash).FullName + ".Leap", error);
        }

        [Test]
        public void ModelNameThatIsNotAnIdentifierIsAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(BadName)), out string error));
            StringAssert.Contains("\"Not-A-Name\", which is not a C# identifier", error);
        }

        [Test]
        public void MethodOfAGenericTypeIsAnError()
        {
            Assert.IsNull(FomoxaRpcScanner.Scan(Methods(typeof(Generic<>)), out string error));
            StringAssert.Contains("is generic", error);
        }

        [Test]
        public void TheEditorDoesNotScanThePackageOrEditorAssemblies()
        {
            IReadOnlyList<MethodInfo> methods = FomoxaRpcScanner.MethodsForThisEditor();

            CollectionAssert.DoesNotContain(methods.Select(method => method.DeclaringType), typeof(Player));
            CollectionAssert.DoesNotContain(methods.Select(method => method.DeclaringType), typeof(EmptyRpcBehaviour));
            Assert.IsFalse(methods.Any(method => method.DeclaringType.Assembly.GetName().Name.StartsWith("Fomoxa.Unity", StringComparison.Ordinal)));
        }

        private static RpcDeclaration Single(Type type, string method)
        {
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(Methods(type), out string error);
            Assert.IsNull(error);
            return rpcs.Single(rpc => rpc.Method == method);
        }

        private static IEnumerable<MethodInfo> Methods(params Type[] types) =>
            types.SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
    }
}
