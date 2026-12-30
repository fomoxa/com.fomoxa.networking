using System;
using System.IO;
using System.Linq;
using Fomoxa.Unity.Editor;
using NUnit.Framework;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaDataScannerTest
    {
        private string projectRoot;

        [SetUp]
        public void CreateProject()
        {
            projectRoot = Path.GetFullPath(Path.Combine("Temp", "FomoxaDataScannerTest", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Models", "Sub"));
        }

        [TearDown]
        public void DeleteProject()
        {
            Directory.Delete(projectRoot, true);
        }

        private void Write(string name, string text) => File.WriteAllText(Path.Combine(projectRoot, "Models", name), text);

        private DataDeclarations Scan(out string error) => FomoxaDataScanner.Scan(projectRoot, "Models", out error);

        private DataDeclarations ScanSucceeds()
        {
            DataDeclarations data = Scan(out string error);
            Assert.IsNull(error);
            return data;
        }

        private static string Fields(DataDeclaration declaration) => string.Join(", ", declaration.Fields.Select(field => field.Name + ":" + field.WireType));

        private string FieldsOf(string body)
        {
            Write("Item.cs", "using System; using System.Collections.Generic; using UnityEngine; using Fomoxa.Networking;\nnamespace Game.Items\n{\n    [NetworkData]\n    public class Item\n    {\n" + body + "\n    }\n}\n");
            return Fields(ScanSucceeds().Classes.Single(declaration => declaration.Model == "Item"));
        }

        private string ErrorOf(string text)
        {
            Write("Item.cs", text);
            Assert.IsNull(Scan(out string error));
            return error;
        }

        [Test]
        public void EveryPrimitiveAndUnityTypeIsInferredInDeclarationOrder()
        {
            Assert.AreEqual(
                "A:bool, B:i8, C:u8, D:i16, E:u16, F:i32, G:u32, H:i64, I:u64, J:f32, K:f64, L:string, M:bytes, N:Vector3, O:Color32, P:Array<u32>, Q:Array<Array<string>>",
                FieldsOf(
                    "public bool A; public sbyte B; public byte C; public short D; public ushort E; public int F; public uint G; public long H; public ulong I;"
                    + "public float J; public double K; public string L = \"\"; public ReadOnlyMemory<byte> M; public Vector3 N; public UnityEngine.Color32 O;"
                    + "public List<uint> P = new List<uint>(); public System.Collections.Generic.List<List<string>> Q { get; set; } = new List<List<string>>();"));
        }

        [Test]
        public void OnlyPublicWritableFieldsAndAutomaticPropertiesAreSent()
        {
            Assert.AreEqual(
                "Id:u32, Count:u16, Left:i32, Right:i32, Last:bool",
                FieldsOf(@"
        private const string Text = ""} public uint Fake; {"";
        public const int Max = 1 < 2 ? 3 : 4;
        public static uint Shared;
        public readonly uint Fixed;
        public static readonly Dictionary<int, string> Names = new Dictionary<int, string> { [1] = ""a;b"" };
        /* public uint Commented; */
        // public uint AlsoCommented;
        public uint Id { get; set; }
        [NetworkIgnore] public Dictionary<int, string> Cache = new Dictionary<int, string>();
        [Obsolete(""x""), NetworkIgnore] public object Tag { get; set; }
        public ushort Count = (ushort)(1 + 2);
        public int Left, Right;
        public int Total => Left + Right;
        public int Half { get { return Total / 2; } set { Left = value; } }
        public int Seen { get; private set; }
        public int Written { get; }
        public int this[int index] => index;
        public event Action Changed;
        public Item() { }
        public Item(uint id) : this() { Id = id; }
        public static bool operator <(Item a, Item b) => a.Id < b.Id;
        public static bool operator >(Item a, Item b) => a.Id > b.Id;
        public T Cast<T>(Func<Item, T> cast) where T : class { char brace = '}'; string s = $""{brace}{{ {(true ? ""}"" : ""{"")} }}""; return cast(this); }
        public (int, int) Pair() => (Left, Right);
        protected internal uint Hidden;
        public class Nested { public uint Inner; }
        #region last
        public bool Last;
        #endregion"));
        }

        [Test]
        public void ADeclaredWireTypeReplacesTheInferredOne()
        {
            Assert.AreEqual("Bits:u16, Yaw:half", FieldsOf("[NetworkType(\"u16\")] public ushort Bits; [Fomoxa.Networking.NetworkTypeAttribute(@\"half\")] public float Yaw;"));
        }

        [Test]
        public void ModelsAndEnumsAreFoundInEveryFileAndNamespace()
        {
            Write("Sub/Kind.cs", "namespace Game.Kinds;\n\npublic enum Kind : byte { Seed = 0, Tool = 1 }\n\npublic enum Facing { None = -1, North }\n");
            Write("Old.cs", "using Fomoxa;\nnamespace Game.Old { [Network] [Codec(\"net\")] public class Money { [Network(\"u32\")] [Codec(\"net\")] public uint Coins { get; set; } } }\n");
            Write("Bag.cs", "using System.Collections.Generic; using Fomoxa.Networking; namespace Game { namespace Bags { [NetworkData] public sealed class Bag { public enum Size : ushort { Small } public List<Items.Item> Items; public Old.Money Money; public Size Wide; } } }\n");
            Assert.AreEqual("Kind:KindU8, Facing:FacingI32, Bag:Bag", FieldsOf("public Kind Kind; public Game.Kinds.Facing Facing; public global::Game.Bags.Bag Bag;"));

            DataDeclarations data = ScanSucceeds();
            Assert.AreEqual("Bag, Item", string.Join(", ", data.Classes.Select(declaration => declaration.Model)));
            Assert.AreEqual("Game.Bags.Bag", data.Classes[0].Type);
            Assert.AreEqual("Models/Bag.cs", data.Classes[0].Source);
            Assert.AreEqual("Items:Array<Item>, Money:Money, Wide:SizeU16", Fields(data.Classes[0]));
            Assert.AreEqual("Game.Kinds.Facing int i32, Game.Kinds.Kind byte u8, Game.Bags.Bag.Size ushort u16", string.Join(", ", data.Enums.Select(type => $"{type.Type} {type.IntegerType} {type.WireType}")));
        }

        [Test]
        public void AProjectWithoutDataClassesDeclaresNothing()
        {
            Write("Greeting.cs", "class Broken { \"");
            Write("AssemblyInfo.cs", "[assembly: System.CLSCompliant(false)] // NetworkData\n");
            Assert.AreEqual(0, ScanSucceeds().Classes.Count);
            Assert.AreEqual(0, FomoxaDataScanner.Scan(projectRoot, "NoSuchFolder", out string error).Classes.Count);
            Assert.IsNull(error);
        }

        [TestCase("[NetworkData] public struct Item { }", "a struct cannot be network data; use a class")]
        [TestCase("[NetworkData] public record Item { }", "a record cannot be network data; use a class")]
        [TestCase("[NetworkData] public record struct Item(int A);", "a record struct cannot be network data; use a class")]
        [TestCase("[NetworkData] public class Item<T> { }", "the class is generic; declare it as a [Network] model instead")]
        [TestCase("[NetworkData] public class Item : Base { }", "the class has a base class or an interface; declare it as a [Network] model instead")]
        [TestCase("[NetworkData] public partial class Item { }", "the class is partial")]
        [TestCase("[NetworkData] class Item { }", "the class must be public")]
        [TestCase("public class Outer { [NetworkData] public class Item { } }", "the class is inside another type; move it out")]
        [TestCase("[Network, NetworkData] public class Item { }", "the class carries [Network] too; keep one of them")]
        [TestCase("[NetworkData] public class Item { public Item(int a) { } }", "the class needs a constructor without parameters")]
        [TestCase("[NetworkData] public class Item {\n#if UNITY_EDITOR\npublic int A;\n#endif\n}", "the body contains #if UNITY_EDITOR (line 2)")]
        [TestCase("[NetworkData] public class Item { [NetworkIgnore]\n#if X\npublic int A;\n#endif\n}", "the body contains #if X (line 2)")]
        [TestCase("#if X\n[NetworkData] public class Item { }\n#endif", "the class is inside #if")]
        [TestCase("[NetworkData] public class Item { public int? A; }", "Models/Item.cs(1): [NetworkData] Item.A has the type int?: a nullable field cannot travel")]
        [TestCase("[NetworkData] public class Item { public byte[] A; }", "use ReadOnlyMemory<byte>")]
        [TestCase("[NetworkData] public class Item { public int[] A; }", "use List<T>")]
        [TestCase("[NetworkData] public class Item { public Dictionary<int, int> A = new Dictionary<int, int>(); }", "the only generic types that travel are List<T> and ReadOnlyMemory<byte>")]
        [TestCase("[NetworkData] public class Item { public (int, int) A; }", "this form of type cannot travel")]
        [TestCase("[NetworkData] public class Item { public Missing A; }", "it is not a primitive, a Unity type, or a [NetworkData] class")]
        [TestCase("using Id = System.UInt32; [NetworkData] public class Item { public Id A; }", "Id is a using alias in this file; write the type itself")]
        [TestCase("[NetworkData] public class Item { public List<Vector3> A; }", "a list of enums or Unity types cannot travel")]
        [TestCase("public enum Kind { A } [NetworkData] public class Item { public List<Kind> A; }", "a list of enums or Unity types cannot travel")]
        [TestCase("enum Kind { A } [NetworkData] public class Item { public Kind A; }", "the enum must be public")]
        [TestCase("namespace X { public enum Kind { A } } namespace Y { public enum Kind { A } } [NetworkData] public class Item { public Kind A; }", "several enums match Kind: X.Kind in Models/Item.cs(1) and Y.Kind in Models/Item.cs(1); write its full name")]
        [TestCase("namespace X { public enum Kind { A } } namespace Y { public enum Kind { A } } [NetworkData] public class Item { public X.Kind A; public Y.Kind B; }", "the enums X.Kind and Y.Kind have the same name; rename one of them")]
        [TestCase("public enum Kind : byte { A } [NetworkData] public class KindU8 { } [NetworkData] public class Item { public Kind A; }", "the class name KindU8 is the name that com.fomoxa.networking gives an enum on the wire")]
        [TestCase("[NetworkData] public class Item { [NetworkType(Wire)] public int A; }", "[NetworkType] takes one plain string")]
        [TestCase("[NetworkData] public class Item { public int A = 1, B = 2; }", "declare each one on its own")]
        [TestCase("namespace A { [NetworkData] public class Item { } } namespace B { [Network] public class Item { } }", "two network classes are named Item: A.Item in Models/Item.cs(1) and B.Item in Models/Item.cs(1)")]
        [TestCase("[NetworkData] public class Item { public int A;", "cannot read Models/Item.cs: line 1: expected a closing } for Item")]
        [TestCase("[NetworkData] public class Item { public string A = \"x; }\n", "cannot read Models/Item.cs: line 1: the string does not end on its line")]
        public void WhatCannotBeReadWithCertaintyIsAnError(string text, string expected)
        {
            StringAssert.Contains(expected, ErrorOf(text));
        }

        [Test]
        public void AClassOutsideTheModelsFolderIsReported()
        {
            Write("Item.cs", "namespace Fomoxa.Unity.Tests { [NetworkData] public class Item { } }");
            DataDeclarations data = ScanSucceeds();
            Assert.IsNull(FomoxaDataScanner.FindOutsideModelsFolder(data, "Models", new Type[0]));
            StringAssert.Contains(
                "[NetworkData] Fomoxa.Unity.Tests.FomoxaDataScannerTest is not in the Models Folder; move its file into Models",
                FomoxaDataScanner.FindOutsideModelsFolder(data, "Models", new[] { typeof(FomoxaDataScannerTest) }));
        }

        [Test]
        public void OnlyModelsThatTheCompilerMissesAndTheTextLacksCountAsRemoved()
        {
            Write("Kept.cs", "namespace Fomoxa.Unity.Tests { [Network] public class FomoxaDataModelsTest { } }");
            DataDeclarations data = ScanSucceeds();
            Type[] models = { typeof(FomoxaDataModelsTest), typeof(FomoxaDataScannerTest), typeof(FomoxaGeneratorTest) };
            string[] errors = { "x.cs(1,2): error CS0234: The type or namespace name 'FomoxaDataScannerTest' does not exist", "'FomoxaDataModelsTest'" };

            CollectionAssert.AreEqual(new[] { typeof(FomoxaDataScannerTest).FullName }, FomoxaDataScanner.Removed(data, new Type[0], models, errors));
            CollectionAssert.AreEqual(new[] { typeof(FomoxaGeneratorTest).FullName }, FomoxaDataScanner.Removed(data, new[] { typeof(FomoxaGeneratorTest) }, models, new string[0]));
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
