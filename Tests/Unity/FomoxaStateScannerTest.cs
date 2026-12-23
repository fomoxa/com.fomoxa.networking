using System.Collections.Generic;
using System.Linq;
using System;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed partial class FomoxaStateScannerTest
    {
        private sealed partial class Player : NetworkBehaviour
        {
            [NetworkState]
            private int health;

            [NetworkState]
            public Vector3 Position;

            [NetworkState("f16")]
            public float Speed;

            [NetworkState]
            public string Title = string.Empty;

            [NetworkState]
            public GeneratedNotice Notice = new GeneratedNotice();

            public int NotState;
        }

        [NetworkStateModel("Hero", OnlyWhenDirty = true)]
        private sealed partial class Named : NetworkBehaviour
        {
            [NetworkState]
            public int Level;
        }

        [NetworkStateModel("Hero")]
        private sealed partial class OtherHero : NetworkBehaviour
        {
            [NetworkState]
            public int Level;
        }

        [NetworkStateModel(SendInterval = 0)]
        private sealed partial class Stalled : NetworkBehaviour
        {
            [NetworkState]
            public int Level;
        }

        private abstract partial class Unit : NetworkBehaviour
        {
            [NetworkState]
            private int health;
        }

        private sealed partial class Knight : Unit
        {
            [NetworkState]
            public float Armor;
        }

        private sealed partial class Generic<T> : NetworkBehaviour
        {
            [NetworkState]
            public int Points;
        }

        private sealed partial class Uninferable : NetworkBehaviour
        {
            [NetworkState]
            public decimal Amount;
        }

        private sealed partial class SameField : NetworkBehaviour
        {
            [NetworkState]
            public int step;

            [NetworkState]
            public int Step;
        }

        private sealed partial class FieldLikeModel : NetworkBehaviour
        {
            [NetworkState]
            public int fieldLikeModelState;
        }

        private sealed partial class EmptyWireType : NetworkBehaviour
        {
            [NetworkState("")]
            public int Points;
        }

        [NetworkStateModel("Not-A-Name")]
        private sealed partial class BadName : NetworkBehaviour
        {
            [NetworkState]
            public int Points;
        }

        private sealed class NotABehaviour
        {
            [NetworkState]
            public int Points;
        }

        private sealed partial class Bag : NetworkBehaviour
        {
            [NetworkState(Index = 0)]
            public readonly NetworkList<int> Items = new NetworkList<int>();
        }

        private sealed partial class Satchel : NetworkBehaviour
        {
            [NetworkState]
            public int Gold;

            [NetworkState(Index = 0)]
            public readonly NetworkDictionary<string, GeneratedNotice> Badges = new NetworkDictionary<string, GeneratedNotice>();
        }

        [NetworkInputModel("Steer")]
        private sealed partial class Pilot : NetworkBehaviour
        {
            [NetworkInput]
            public float Wheel;

            [NetworkReconcile("f16")]
            public float Heading;

            [NetworkState]
            public int Score;

            protected override void OnGatherInput()
            {
            }

            protected override void OnApplyInput(InputContext context)
            {
            }
        }

        private sealed partial class ListInput : NetworkBehaviour
        {
            [NetworkInput]
            public NetworkList<int> Keys = new NetworkList<int>();

            protected override void OnGatherInput()
            {
            }

            protected override void OnApplyInput(InputContext context)
            {
            }
        }

        private sealed partial class Stateless : NetworkBehaviour
        {
            public int Points;
        }

        [Test]
        public void FieldsBecomeTheModelOfTheTypeInDeclarationOrderWithTheirInferredWireTypes()
        {
            StateDeclaration player = Single(typeof(Player));

            Assert.AreEqual(typeof(Player).FullName, player.Type);
            Assert.AreEqual("PlayerState", player.Model);
            Assert.IsFalse(player.OnlyWhenDirty);
            Assert.AreEqual(new[] { "Health", "Position", "Speed", "Title", "Notice" }, player.Fields.Select(field => field.Name));
            Assert.AreEqual(new[] { "i32", "Vector3", "f16", "string", "GeneratedNotice" }, player.Fields.Select(field => field.WireType));
            Assert.AreEqual(
                new[] { "int", "global::UnityEngine.Vector3", "float", "string", "global::Fomoxa.Unity.Tests.Support.GeneratedNotice" },
                player.Fields.Select(field => field.TypeName));
            Assert.AreEqual(
                new[] { null, null, null, "string.Empty", "new global::Fomoxa.Unity.Tests.Support.GeneratedNotice()" },
                player.Fields.Select(field => field.Initializer));
        }

        [Test]
        public void StateModelAttributeNamesTheModelAndTurnsOnMarking()
        {
            StateDeclaration named = Single(typeof(Named));

            Assert.AreEqual("Hero", named.Model);
            Assert.IsTrue(named.OnlyWhenDirty);
        }

        [Test]
        public void ConcreteTypeGetsTheFieldsOfItsWholeChainAndAbstractAndGenericTypesGetNoModel()
        {
            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(new[] { typeof(Unit), typeof(Knight), typeof(Generic<>), typeof(Stateless) }, out string error);

            Assert.IsNull(error);
            Assert.AreEqual(1, states.Count);
            Assert.AreEqual("KnightState", states[0].Model);
            Assert.AreEqual(new[] { "Health", "Armor" }, states[0].Fields.Select(field => field.Name));
        }

        [Test]
        public void CollectionFieldsAreNotPartOfTheStateModel()
        {
            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(new[] { typeof(Bag), typeof(Satchel) }, out string error);

            Assert.IsNull(error);
            Assert.AreEqual(1, states.Count);
            Assert.AreEqual("SatchelState", states[0].Model);
            Assert.AreEqual(new[] { "Gold" }, states[0].Fields.Select(field => field.Name));
        }

        [Test]
        public void InputAndReconcileFieldsBecomeTheirOwnModels()
        {
            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(new[] { typeof(Pilot) }, out string error);

            Assert.IsNull(error);
            Assert.AreEqual(new[] { StateKind.State, StateKind.Input, StateKind.Reconcile }, states.Select(state => state.Kind));
            Assert.AreEqual(new[] { "PilotState", "Steer", "PilotReconcile" }, states.Select(state => state.Model));
            Assert.AreEqual(new[] { "Score", "Wheel", "Heading" }, states.Select(state => state.Fields.Single().Name));
            Assert.AreEqual("f16", states[2].Fields[0].WireType);
        }

        [Test]
        public void CollectionInputFieldIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(ListInput) }, out string error));
            StringAssert.Contains("[NetworkInput] " + typeof(ListInput).FullName + ".Keys has the type", error);
        }

        [Test]
        public void InputFieldsTheGeneratorHasNotRegisteredAreReported()
        {
            IReadOnlyList<string> errors = FomoxaStateScanner.CheckRegistered(new[] { typeof(Pilot), typeof(FieldMoverBehaviour) });

            Assert.AreEqual(2, errors.Count);
            StringAssert.Contains($"[NetworkState] fields of {typeof(Pilot).FullName}", errors[0]);
            StringAssert.Contains($"[NetworkInput] fields of {typeof(Pilot).FullName}: the source generator of com.fomoxa.networking has not registered them", errors[1]);
        }

        [Test]
        public void FieldWhoseWireTypeCannotBeInferredIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(Uninferable) }, out string error));
            StringAssert.Contains(".Amount has the type System.Decimal, whose wire type com.fomoxa.networking cannot infer; give it [NetworkState(\"...\")]", error);
        }

        [Test]
        public void TwoFieldsGivingOneModelFieldAreAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(SameField) }, out string error));
            StringAssert.Contains("both give the field Step of the state model SameFieldState", error);
        }

        [Test]
        public void FieldGivingTheModelNameIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(FieldLikeModel) }, out string error));
            StringAssert.Contains("gives the field FieldLikeModelState, the name of its model", error);
        }

        [Test]
        public void EmptyWireTypeIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(EmptyWireType) }, out string error));
            StringAssert.Contains(".Points has [NetworkState(\"\")], which is not a wire type", error);
        }

        [Test]
        public void ModelNameThatIsNotAnIdentifierIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(BadName) }, out string error));
            StringAssert.Contains("names its model \"Not-A-Name\", which is not a C# identifier", error);
        }

        [Test]
        public void TwoTypesWithOneModelNameAreAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(Named), typeof(OtherHero) }, out string error));
            StringAssert.Contains("both name their state model \"Hero\"", error);
        }

        [Test]
        public void FieldOutsideANetworkBehaviourIsAnError()
        {
            Assert.IsNull(FomoxaStateScanner.Scan(new[] { typeof(NotABehaviour) }, out string error));
            StringAssert.Contains(".Points is not a field of a NetworkBehaviour", error);
        }

        [Test]
        public void TypeWhoseFieldsTheGeneratorHasNotRegisteredIsReported()
        {
            IReadOnlyList<string> errors = FomoxaStateScanner.CheckRegistered(new[] { typeof(Player), typeof(Unit), typeof(Stateless), typeof(Bag), typeof(FieldStateBehaviour), typeof(FieldKnightBehaviour), typeof(FieldInventoryBehaviour), typeof(FieldBagBehaviour) });

            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains($"[NetworkState] fields of {typeof(Player).FullName}: the source generator of com.fomoxa.networking has not registered them", errors[0]);
        }

        [Test]
        public void SendIntervalBelowOneTickIsAnError()
        {
            IReadOnlyList<string> errors = FomoxaStateScanner.CheckRegistered(new[] { typeof(Stalled) });

            Assert.That(errors, Has.Some.Contains($"[NetworkStateModel] {typeof(Stalled).FullName}: SendInterval is 0; it is at least 1 tick"));
        }

        [Test]
        public void TheEditorDoesNotScanThePackageOrTestAssemblies()
        {
            IReadOnlyList<Type> types = FomoxaStateScanner.TypesForThisEditor();

            CollectionAssert.DoesNotContain(types, typeof(Player));
            CollectionAssert.DoesNotContain(types, typeof(FieldStateBehaviour));
            Assert.IsFalse(types.Any(type => type.Assembly.GetName().Name.StartsWith("Fomoxa.Unity", StringComparison.Ordinal)));
        }

        private static StateDeclaration Single(Type type)
        {
            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(new[] { type }, out string error);
            Assert.IsNull(error);
            return states.Single();
        }
    }
}
