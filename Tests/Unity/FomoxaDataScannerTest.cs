using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using NUnit.Framework;
using UnityEngine;
using Whole = System.UInt32;

namespace Fomoxa.Unity.Tests.DataTypes
{
    public enum Kind : byte
    {
        Seed = 0,
        Tool = 1,
    }

    public enum Facing
    {
        None = -1,
        North = 0,
    }

    [NetworkData]
    public class EveryType
    {
        public bool A;
        public sbyte B;
        public byte C;
        public short D;
        public ushort E;
        public int F;
        public Whole G;
        public long H;
        public ulong I;
        public float J;
        public double K { get; set; }
        public string L = "";
        public ReadOnlyMemory<byte> M { get; set; }
        public Vector3 N;
        public Color32 O;
        public Kind P;
        public Facing Q { get; set; }
        public List<uint> R = new List<uint>();
        public List<Kind> S { get; set; } = new List<Kind>();
        public Leaf T = new Leaf();
        public List<Leaf> U = new List<Leaf>();
        public Coins V = new Coins();
        public List<Coins> W = new List<Coins>();
    }

    [NetworkData]
    public class Leaf : IComparable<Leaf>
    {
        public uint Id;

        public int CompareTo(Leaf other) => Id.CompareTo(other.Id);
    }

    [Network]
    [Codec("net")]
    public class Coins
    {
        [Network("u32")]
        [Codec("net")]
        public uint Count { get; set; }
    }

    [NetworkData]
    public class OnlySome
    {
        public const int Max = 4;
        public static uint Shared;
        public readonly uint Fixed;

        public uint Id { get; set; }

        [NetworkIgnore]
        public Dictionary<int, string> Cache = new Dictionary<int, string>();

        [NetworkIgnore]
        public object Tag { get; set; }

        public ushort Count = 3;
        public int Left, Right;

        public int Total => Left + Right;

        public int Half
        {
            get => Total / 2;
            set => Left = value;
        }

        public int Seen { get; private set; }

        public int Written { get; }

        protected internal uint Hidden;

        public bool Last;
    }

    [NetworkData]
    public class Declared
    {
        [NetworkType("u16")]
        public ushort Bits;

        [NetworkType("half")]
        public float Yaw { get; set; }
    }

    [NetworkData]
    public class Generic<T>
    {
        public int Value;
    }

    [NetworkData]
    public class Derived : Leaf
    {
    }

    [NetworkData]
    public abstract class Abstract
    {
    }

    [NetworkData]
    public static class Static
    {
    }

    [NetworkData]
    internal class Internal
    {
    }

    [Network]
    [NetworkData]
    public class Both
    {
    }

    [NetworkData]
    public class NoConstructor
    {
        public NoConstructor(int value)
        {
        }
    }

    public static class Outer
    {
        [NetworkData]
        public class Inner
        {
        }
    }

    [NetworkData]
    public class HasNullable
    {
        public int? A;
    }

    [NetworkData]
    public class HasBytes
    {
        public byte[] A;
    }

    [NetworkData]
    public class HasArray
    {
        public int[] A;
    }

    [NetworkData]
    public class HasDictionary
    {
        public Dictionary<int, int> A = new Dictionary<int, int>();
    }

    [NetworkData]
    public class HasPair
    {
        public (int, int) A;
    }

    [NetworkData]
    public class HasObject
    {
        public object A;
    }

    [NetworkData]
    public class HasVectors
    {
        public List<Vector3> A = new List<Vector3>();
    }

    [NetworkData]
    public class HasLists
    {
        public List<List<int>> A = new List<List<int>>();
    }

    [NetworkData]
    public class HasEmptyWireType
    {
        [NetworkType("")]
        public int A;
    }

    [NetworkData]
    public class Loop
    {
        public Turn Next;
    }

    [NetworkData]
    public class Turn
    {
        public Loop Back;
    }

    [NetworkData]
    public class Tree
    {
        public uint Id;
        public List<Tree> Children = new List<Tree>();
    }
}

namespace Fomoxa.Unity.Tests.OtherDataTypes
{
    [NetworkData]
    public class Leaf
    {
    }

    [Network]
    [Codec("net")]
    public class Tree
    {
    }
}

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaDataScannerTest
    {
        private static IReadOnlyList<DataDeclaration> Scan(params Type[] types)
        {
            IReadOnlyList<DataDeclaration> data = FomoxaDataScanner.Scan(types, new Type[0], out string error);
            Assert.IsNull(error);
            return data;
        }

        private static string Fields(DataDeclaration declaration) => string.Join(", ", declaration.Fields.Select(field => field.Name + ":" + field.WireType));

        private static string ErrorOf(IEnumerable<Type> models, params Type[] types)
        {
            Assert.IsNull(FomoxaDataScanner.Scan(types, models, out string error));
            return error;
        }

        [Test]
        public void EveryTypeIsInferredInDeclarationOrderAcrossFieldsAndProperties()
        {
            Assert.AreEqual(
                "A:bool, B:i8, C:u8, D:i16, E:u16, F:i32, G:u32, H:i64, I:u64, J:f32, K:f64, L:string, M:bytes, N:Vector3, O:Color32, P:u8, Q:i32, R:Array<u32>, S:Array<u8>, T:Leaf, U:Array<Leaf>, V:Coins, W:Array<Coins>",
                Fields(Scan(typeof(DataTypes.EveryType)).Single()));
        }

        [Test]
        public void TheModelNamesNoDataClassAndNoEnumOfTheUser()
        {
            string model = FomoxaDataModels.Model(Scan(typeof(DataTypes.EveryType)).Single());
            string code = model.Substring(model.IndexOf('\n'));
            StringAssert.Contains("public byte P { get; set; }\n", code);
            StringAssert.Contains("public int Q { get; set; }\n", code);
            StringAssert.Contains("public global::System.Collections.Generic.List<byte> S { get; set; } = new global::System.Collections.Generic.List<byte>();", code);
            StringAssert.Contains("public global::FomoxaDataModels.Leaf T { get; set; } = new global::FomoxaDataModels.Leaf();", code);
            StringAssert.Contains("public global::System.Collections.Generic.List<global::FomoxaDataModels.Leaf> U { get; set; }", code);
            StringAssert.Contains("public global::Fomoxa.Unity.Tests.DataTypes.Coins V { get; set; }", code);
            foreach (string name in new[] { "Kind", "Facing", "DataTypes.Leaf", "DataTypes.EveryType" })
            {
                StringAssert.DoesNotContain(name, code);
            }
        }

        [Test]
        public void OnlyPublicWritableFieldsAndAutomaticPropertiesAreSent() =>
            Assert.AreEqual("Id:u32, Count:u16, Left:i32, Right:i32, Last:bool", Fields(Scan(typeof(DataTypes.OnlySome)).Single()));

        [Test]
        public void ADeclaredWireTypeReplacesTheInferredOne() =>
            Assert.AreEqual("Bits:u16, Yaw:half", Fields(Scan(typeof(DataTypes.Declared)).Single()));

        [Test]
        public void AListOfItsOwnClassIsAllowed() =>
            Assert.AreEqual("Id:u32, Children:Array<Tree>", Fields(Scan(typeof(DataTypes.Tree)).Single()));

        [Test]
        public void ClassesAreSortedByName() =>
            Assert.AreEqual("Declared, Leaf, OnlySome", string.Join(", ", Scan(typeof(DataTypes.OnlySome), typeof(DataTypes.Leaf), typeof(DataTypes.Declared)).Select(declaration => declaration.Model)));

        [TestCase(typeof(DataTypes.Generic<>), "the class is generic; declare it as a [Network] model instead")]
        [TestCase(typeof(DataTypes.Derived), "the class has a base class; declare it as a [Network] model instead")]
        [TestCase(typeof(DataTypes.Abstract), "the class is abstract; declare it as a [Network] model instead")]
        [TestCase(typeof(DataTypes.Static), "the class is static; declare it as a [Network] model instead")]
        [TestCase(typeof(DataTypes.Internal), "the class must be public")]
        [TestCase(typeof(DataTypes.Outer.Inner), "the class is inside another type; move it out")]
        [TestCase(typeof(DataTypes.Both), "the class carries [Network] too; keep one of them")]
        [TestCase(typeof(DataTypes.NoConstructor), "the class needs a public constructor without parameters")]
        [TestCase(typeof(DataTypes.HasNullable), "HasNullable.A has the type System.Nullable<System.Int32>: a nullable field cannot travel")]
        [TestCase(typeof(DataTypes.HasBytes), "use ReadOnlyMemory<byte>")]
        [TestCase(typeof(DataTypes.HasArray), "use List<T>")]
        [TestCase(typeof(DataTypes.HasDictionary), "the only generic types that travel are List<T> and ReadOnlyMemory<byte>")]
        [TestCase(typeof(DataTypes.HasPair), "the only generic types that travel are List<T> and ReadOnlyMemory<byte>")]
        [TestCase(typeof(DataTypes.HasObject), "it is not a primitive, an enum, a Unity type, a [NetworkData] class or a [Network] model")]
        [TestCase(typeof(DataTypes.HasVectors), "a list of Unity types cannot travel")]
        [TestCase(typeof(DataTypes.HasLists), "a list of lists cannot travel")]
        [TestCase(typeof(DataTypes.HasEmptyWireType), "[NetworkType(\"\")] is not a wire type")]
        public void WhatCannotTravelIsAnError(Type type, string expected) => StringAssert.Contains(expected, ErrorOf(new Type[0], type));

        [Test]
        public void ClassesThatContainEachOtherAreAnError()
        {
            string error = ErrorOf(new Type[0], typeof(DataTypes.Loop), typeof(DataTypes.Turn));
            StringAssert.Contains("[NetworkData] Fomoxa.Unity.Tests.DataTypes.Loop contains itself through Next", error);
            StringAssert.Contains("send a List<Turn> instead", error);
        }

        [Test]
        public void TwoClassesWithOneNameAreAnError()
        {
            StringAssert.Contains(
                "two network classes are named Leaf: Fomoxa.Unity.Tests.DataTypes.Leaf and Fomoxa.Unity.Tests.OtherDataTypes.Leaf",
                ErrorOf(new Type[0], typeof(DataTypes.Leaf), typeof(OtherDataTypes.Leaf)));
            StringAssert.Contains(
                "two network classes are named Tree: Fomoxa.Unity.Tests.DataTypes.Tree and Fomoxa.Unity.Tests.OtherDataTypes.Tree",
                ErrorOf(new[] { typeof(OtherDataTypes.Tree) }, typeof(DataTypes.Tree)));
        }

        [Test]
        public void ATypeInAnAssemblyTheGeneratedCodeCannotSeeIsReported()
        {
            string own = typeof(DataTypes.Leaf).Assembly.GetName().Name;
            Type[] types = { typeof(DataTypes.Leaf) };
            Assert.IsNull(FomoxaDataScanner.FindUnreachable(types, own, new string[0], new[] { own }));
            Assert.IsNull(FomoxaDataScanner.FindUnreachable(types, "Game.Network", new[] { own }, new[] { own, "Game.Network" }));
            StringAssert.Contains(
                $"[NetworkData] Fomoxa.Unity.Tests.DataTypes.Leaf uses Fomoxa.Unity.Tests.DataTypes.Leaf of the assembly {own}, which the assembly Game.Network of the Generated Folder does not reference",
                FomoxaDataScanner.FindUnreachable(types, "Game.Network", new string[0], new[] { own, "Game.Network" }));
        }

        [Test]
        public void OnlyModelsThatTheCompilerMissesAndTheTextLacksCountAsRemoved()
        {
            string projectRoot = Path.GetFullPath(Path.Combine("Temp", "FomoxaDataScannerTest", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Models"));
            File.WriteAllText(Path.Combine(projectRoot, "Models", "Kept.cs"), "namespace Fomoxa.Unity.Tests { [Network, Codec(\"net\")]\n[NetworkChannel(\"net\", Channel.Unreliable)]\npublic class FomoxaDataModelsTest { } [Network] public class FomoxaDataScannerTests { } [NetworkData] public class FomoxaGeneratorTest { } }");
            Type[] models = { typeof(FomoxaDataModelsTest), typeof(FomoxaDataScannerTest), typeof(FomoxaGeneratorTest) };
            string[] errors = { "x.cs(1,2): error CS0234: The type or namespace name 'FomoxaDataScannerTest' does not exist", "'FomoxaDataModelsTest'", "The name 'FomoxaGeneratorTestNetCodec' does not exist" };
            try
            {
                CollectionAssert.AreEqual(new[] { typeof(FomoxaDataScannerTest).FullName, typeof(FomoxaGeneratorTest).FullName }, FomoxaDataScanner.RemovedModels(projectRoot, "Models", models, errors));
                CollectionAssert.IsEmpty(FomoxaDataScanner.RemovedModels(projectRoot, "Models", models, new string[0]));
            }
            finally
            {
                Directory.Delete(projectRoot, true);
            }
        }

        [TestCase("global::Game.Item", true)]
        [TestCase("global::System.Collections.Generic.List<global::Game.Item>", true)]
        [TestCase("global::System.Collections.Generic.Dictionary<int, global::Game.Item>", true)]
        [TestCase("global::Game.ItemKind", false)]
        [TestCase("int", false)]
        public void ADeclarationOfARemovedClassIsRecognised(string typeName, bool expected)
        {
            Assert.AreEqual(expected, FomoxaDataScanner.UsesAny(new[] { new RpcField("Value", "Item", typeName, null) }, new[] { "Game.Item" }));
        }
    }
}
