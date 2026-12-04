using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using NUnit.Framework;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaGeneratorTest
    {
        private const string GreetingModel =
            "using Fomoxa;\n"
            + "\n"
            + "namespace Sample.Models\n"
            + "{\n"
            + "    [Network]\n"
            + "    [Codec(\"net\")]\n"
            + "    public class Greeting\n"
            + "    {\n"
            + "        [Network(\"u32\")]\n"
            + "        [Codec(\"net\")]\n"
            + "        public uint Value { get; set; }\n"
            + "    }\n"
            + "}\n";

        private const string TwoCodecModel =
            "using Fomoxa;\n"
            + "\n"
            + "namespace Sample.Models\n"
            + "{\n"
            + "    [Network]\n"
            + "    [Codec(\"net\")]\n"
            + "    [Codec(\"wide\")]\n"
            + "    public class Position\n"
            + "    {\n"
            + "        [Network(\"u32\")]\n"
            + "        [Codec(\"net\")]\n"
            + "        [Codec(\"wide\")]\n"
            + "        public uint X { get; set; }\n"
            + "    }\n"
            + "}\n";

        private string projectRoot;

        private static readonly RpcDeclaration Jump = new RpcDeclaration("Game.Player", "Jump", "PlayerJump", Channel.ReliableOrdered);

        private static readonly RpcDeclaration Wave = new RpcDeclaration("Game.Player+Hand", "Wave", "HandWave", Channel.Unreliable);

        private static readonly RpcDeclaration Fire = new RpcDeclaration("Game.Gun", "Fire", "GunFire", Channel.ReliableOrdered, new[]
        {
            new RpcField("At", "Vector3", "global::UnityEngine.Vector3", null),
            new RpcField("Count", "i32", "int", null),
            new RpcField("Label", "string", "string", "string.Empty"),
            new RpcField("Greeting", "Greeting", "global::Sample.Models.Greeting", "new global::Sample.Models.Greeting()"),
            new RpcField("Targets", "Array<u32>", "global::System.Collections.Generic.List<global::System.UInt32>", "new global::System.Collections.Generic.List<global::System.UInt32>()"),
        });

        private FomoxaGenerateResult Generate(params ChannelDeclaration[] channels) =>
            FomoxaGenerator.Run(
                projectRoot,
                "Models",
                "Generated",
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                channels,
                new RpcDeclaration[0]);

        private FomoxaGenerateResult GenerateRpcs(params RpcDeclaration[] rpcs) =>
            FomoxaGenerator.Run(
                projectRoot,
                "Models",
                "Generated",
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                new ChannelDeclaration[0],
                rpcs);

        private static readonly StateDeclaration PlayerState = new StateDeclaration("Game.Player", "PlayerState", false, new[]
        {
            new RpcField("Health", "i32", "int", null),
            new RpcField("Title", "string", "string", "string.Empty"),
            new RpcField("Greeting", "Greeting", "global::Sample.Models.Greeting", "new global::Sample.Models.Greeting()"),
        });

        private FomoxaGenerateResult GenerateStates(params StateDeclaration[] states) =>
            FomoxaGenerator.Run(
                projectRoot,
                "Models",
                "Generated",
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                new ChannelDeclaration[0],
                new RpcDeclaration[0],
                states,
                new string[0]);

        private static readonly MessageDeclaration Post = new MessageDeclaration("Game.Chat", "Post", "ChatPost", Channel.ReliableOrdered, new[]
        {
            new RpcField("Text", "string", "string", "string.Empty"),
        });

        private static readonly MessageDeclaration Ping = new MessageDeclaration("Game.Chat", "Ping", "ChatPing", Channel.Unreliable, new RpcField[0]);

        private FomoxaGenerateResult GenerateMessages(params MessageDeclaration[] messages) =>
            FomoxaGenerator.Run(
                projectRoot,
                "Models",
                "Generated",
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                new ChannelDeclaration[0],
                new RpcDeclaration[0],
                new StateDeclaration[0],
                messages,
                new string[0]);

        private string Read(params string[] parts) => File.ReadAllText(Path.Combine(projectRoot, Path.Combine(parts)));

        [SetUp]
        public void CreateProject()
        {
            projectRoot = Path.GetFullPath(Path.Combine("Temp", "FomoxaGeneratorTest", Guid.NewGuid().ToString("N")));
            Directory.CreateDirectory(Path.Combine(projectRoot, "Models"));
            File.WriteAllText(Path.Combine(projectRoot, "Models", "Greeting.cs"), GreetingModel);
        }

        [TearDown]
        public void DeleteProject()
        {
            Directory.Delete(projectRoot, true);
        }

        [Test]
        public void TheBinaryForThisEditorIsInThePackage()
        {
            Assert.IsTrue(File.Exists(FomoxacBinary.PathForThisEditor()), FomoxacBinary.PathForThisEditor());
        }

        [Test]
        public void TheSystemModelsForThisEditorAreInThePackage()
        {
            Assert.IsTrue(File.Exists(Path.Combine(FomoxaSystemModels.SourcePathForThisEditor(), "MessageBundle.cs")));
        }

        [Test]
        public void ExtraSourceFoldersJoinTheSingleRun()
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Extra"));
            File.WriteAllText(Path.Combine(projectRoot, "Extra", "Position.cs"), TwoCodecModel);

            FomoxaGenerateResult result = FomoxaGenerator.Run(
                projectRoot,
                "Models",
                "Generated",
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                new ChannelDeclaration[0],
                new RpcDeclaration[0],
                new[] { "Extra" });

            Assert.IsTrue(result.Succeeded, result.Error);
            StringAssert.Contains("src = [\"Models\", \"FomoxaSystemModels\", \"Generated/RpcModels\", \"Generated/StateModels\", \"Generated/MessageModels\", \"Extra\"]", Read("fomoxa.toml"));
            StringAssert.Contains("public const uint MessageId", Read("Generated", "PositionWideCodec.cs"));
            StringAssert.Contains("public const uint MessageId", Read("Generated", "GreetingNetCodec.cs"));
        }

        [Test]
        public void FirstRunWritesTheTomlTheCodecsAndTheRegistration()
        {
            FomoxaGenerateResult result = Generate();

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.IsTrue(result.Changed);
            StringAssert.StartsWith(FomoxaGenerator.TomlMarker, Read("fomoxa.toml"));
            StringAssert.Contains("net_schema = true", Read("fomoxa.toml"));
            StringAssert.Contains("src = [\"Models\", \"FomoxaSystemModels\", \"Generated/RpcModels\", \"Generated/StateModels\", \"Generated/MessageModels\"]", Read("fomoxa.toml"));
            Assert.AreEqual("", Read("Generated", FomoxaGenerator.RpcModelsFolder, FomoxaGenerator.KeepFileName));
            Assert.IsEmpty(Directory.GetFiles(Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder), "*.cs"));
            StringAssert.DoesNotContain("registry.Rpcs.Set", Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.StartsWith(FomoxaGenerator.SystemModelMarker, Read(FomoxaGenerator.SystemModelsFolder, "MessageBundle.cs"));
            StringAssert.Contains("public const uint MessageId", Read("Generated", "MessageBundleNetCodec.cs"));
            StringAssert.Contains("IMessageCodec<global::Fomoxa.Networking.Messaging.MessageBundle>", Read("Generated", "MessageBundleNetAdapter.cs"));
            StringAssert.Contains("IMessageCodec<global::Fomoxa.Networking.Messaging.ReliableAck>", Read("Generated", "ReliableAckNetAdapter.cs"));
            StringAssert.Contains("registry.SetCodec(MessageBundleNetAdapter.Instance);", Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.Contains("registry.SetCodec(ReliableAckNetAdapter.Instance);", Read("Generated", FomoxaGenerator.AdaptersFileName));
            foreach (string model in new[] { "LocalPeer", "ObjectSpawn", "ObjectSceneSpawn", "ObjectDespawn", "ObjectOwnerChange", "ObjectSceneMove", "ObjectParentChange", "ObjectNestedSpawn", "StateDelta", "StateResync", "TransformFrame", "ObjectFrame", "ReliableObjectFrame", "TransformSettle", "TransformAuthority", "AnimatorState", "AnimatorAuthority", "SceneLoad", "SceneUnload", "SceneLoaded", "TickPing", "TickPong", "InputFrames", "ReconcileState", "PeerLeave", "SceneFile" })
            {
                StringAssert.Contains($"IMessageCodec<global::Fomoxa.Networking.Messaging.{model}>", Read("Generated", model + "NetAdapter.cs"));
                StringAssert.Contains($"registry.SetCodec({model}NetAdapter.Instance);", Read("Generated", FomoxaGenerator.AdaptersFileName));
            }

            StringAssert.DoesNotContain("registry.Channels.Set", Read("Generated", FomoxaGenerator.AdaptersFileName));
            Assert.IsTrue(File.Exists(Path.Combine(projectRoot, ".fomoxa", "schema.json")));
            StringAssert.Contains("public static global::Fomoxa.Net.Schema Build()", Read("Generated", "NetSchema.cs"));
            StringAssert.Contains("namespace Generated", Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.Contains("registry.SetSchema(NetSchema.Build());", Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.Contains(
                "            foreach (FomoxaMessage message in Handshake.FomoxaMessages)\n"
                + "            {\n"
                + "                registry.SetName(message.Id, message.Name);\n"
                + "            }\n",
                Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.StartsWith("#if UNITY_5_3_OR_NEWER", Read("Generated", FomoxaGenerator.RegistrationFileName));
        }

        [Test]
        public void SecondRunChangesNothingAndFomoxacCheckAgreesOutsideUnity()
        {
            Generate();

            FomoxaGenerateResult second = Generate();

            Assert.IsTrue(second.Succeeded, second.Error);
            Assert.IsFalse(second.Changed);
            var check = new ProcessStartInfo(FomoxacBinary.PathForThisEditor(), "generate --check")
            {
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (Process process = Process.Start(check))
            {
                process.WaitForExit();
                Assert.AreEqual(0, process.ExitCode);
            }
        }

        [Test]
        public void EveryUserCodecGetsAnAdapterThatIsNotRegistered()
        {
            File.WriteAllText(Path.Combine(projectRoot, "Models", "Position.cs"), TwoCodecModel);

            FomoxaGenerateResult result = Generate();

            Assert.IsTrue(result.Succeeded, result.Error);
            string greeting = Read("Generated", "GreetingNetAdapter.cs");
            StringAssert.StartsWith(FomoxaGenerator.AdapterMarker + "\n", greeting);
            StringAssert.Contains("public sealed class GreetingNetAdapter : global::Fomoxa.Networking.Messaging.IMessageCodec<global::Sample.Models.Greeting>", greeting);
            StringAssert.Contains("public uint MessageId => GreetingNetCodec.MessageId;", greeting);
            StringAssert.Contains("IMessageCodec<global::Sample.Models.Position>", Read("Generated", "PositionNetAdapter.cs"));
            StringAssert.Contains("PositionWideCodec.Decode(ref reader, ref value);", Read("Generated", "PositionWideAdapter.cs"));
            StringAssert.Contains("namespace Generated\n{\n    [global::Fomoxa.Networking.MessageAdapter(\"net\")]\n    public sealed class GreetingNetAdapter", greeting);
            StringAssert.Contains("    [global::Fomoxa.Networking.MessageAdapter(\"net\")]\n    public sealed class PositionNetAdapter", Read("Generated", "PositionNetAdapter.cs"));
            StringAssert.Contains("    [global::Fomoxa.Networking.MessageAdapter(\"wide\")]\n    public sealed class PositionWideAdapter", Read("Generated", "PositionWideAdapter.cs"));
            string registration = Read("Generated", FomoxaGenerator.AdaptersFileName);
            StringAssert.DoesNotContain("GreetingNetAdapter", registration);
            StringAssert.DoesNotContain("PositionNetAdapter", registration);
            StringAssert.StartsWith(FomoxaGenerator.AdapterMarker + "\n", Read("Generated", "MessageBundleNetAdapter.cs"));
        }

        [Test]
        public void AdapterOfARemovedCodecIsRemoved()
        {
            File.WriteAllText(Path.Combine(projectRoot, "Models", "Position.cs"), TwoCodecModel);
            Generate();
            File.WriteAllText(Path.Combine(projectRoot, "Models", "Position.cs"), TwoCodecModel.Replace("        [Codec(\"wide\")]\n", "").Replace("    [Codec(\"wide\")]\n", ""));
            string handWritten = Path.Combine(projectRoot, "Generated", "NotesAdapter.cs");
            File.WriteAllText(handWritten, "// mine\n");

            FomoxaGenerateResult result = Generate();

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.IsTrue(result.Changed);
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", "PositionWideAdapter.cs")));
            Assert.IsTrue(File.Exists(Path.Combine(projectRoot, "Generated", "PositionNetAdapter.cs")));
            Assert.IsTrue(File.Exists(handWritten));
        }

        [Test]
        public void AdapterNameReplacesTheCodecSuffix()
        {
            Assert.AreEqual("GreetingNetAdapter", FomoxaGenerator.AdapterName("GreetingNetCodec"));
        }

        [Test]
        public void HandWrittenTomlIsNotOverwritten()
        {
            File.WriteAllText(Path.Combine(projectRoot, "fomoxa.toml"), "src = \"Models\"\n");

            FomoxaGenerateResult result = Generate();

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("was not written by com.fomoxa.networking", result.Error);
            Assert.AreEqual("src = \"Models\"\n", Read("fomoxa.toml"));
        }

        [Test]
        public void ReliableChannelDeclarationReferencesTheMessageIdFomoxacGenerated()
        {
            FomoxaGenerateResult result = Generate(new ChannelDeclaration("Greeting", "net", Channel.ReliableOrdered));

            Assert.IsTrue(result.Succeeded, result.Error);
            StringAssert.Contains(
                "registry.Channels.Set(GreetingNetCodec.MessageId, global::Fomoxa.Networking.Channel.ReliableOrdered);",
                Read("Generated", FomoxaGenerator.AdaptersFileName));
        }

        [Test]
        public void ChannelDeclarationForAMessageFomoxacDidNotGenerateIsAnError()
        {
            FomoxaGenerateResult result = Generate(new ChannelDeclaration("Missing", "net", Channel.ReliableOrdered));

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("did not generate a codec for Missing.net", result.Error);
        }

        [Test]
        public void HandWrittenFileInTheSystemModelsFolderIsNotOverwritten()
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, FomoxaGenerator.SystemModelsFolder));
            File.WriteAllText(Path.Combine(projectRoot, FomoxaGenerator.SystemModelsFolder, "MessageBundle.cs"), "// mine\n");

            FomoxaGenerateResult result = Generate();

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("was not written by com.fomoxa.networking", result.Error);
            Assert.AreEqual("// mine\n", Read(FomoxaGenerator.SystemModelsFolder, "MessageBundle.cs"));
        }

        [Test]
        public void CopiedSystemModelNoLongerInThePackageIsRemoved()
        {
            Generate();
            string stale = Path.Combine(projectRoot, FomoxaGenerator.SystemModelsFolder, "Removed.cs");
            File.WriteAllText(stale, FomoxaGenerator.SystemModelMarker + "\n");

            FomoxaGenerateResult result = Generate();

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.IsTrue(result.Changed);
            Assert.IsFalse(File.Exists(stale));
        }

        [Test]
        public void RpcModelIsWrittenAndRegisteredWithTheMessageIdFomoxacGenerated()
        {
            FomoxaGenerateResult result = GenerateRpcs(Jump, Wave);

            Assert.IsTrue(result.Succeeded, result.Error);
            string model = Read("Generated", FomoxaGenerator.RpcModelsFolder, "PlayerJump.cs");
            Assert.AreEqual(FomoxaGenerator.RpcModel(Jump), model);
            StringAssert.StartsWith(FomoxaGenerator.RpcModelMarker + "Game.Player.Jump. Edit the method, not this file.\n", model);
            StringAssert.Contains("namespace FomoxaRpcModels", model);
            StringAssert.Contains("    [Network]\n    [Codec(\"net\")]\n    [NetworkChannel(\"net\", Channel.ReliableOrdered)]\n    public sealed class PlayerJump\n", model);
            StringAssert.Contains("[NetworkChannel(\"net\", Channel.Unreliable)]", Read("Generated", FomoxaGenerator.RpcModelsFolder, "HandWave.cs"));
            StringAssert.Contains("public const string MessageName = \"PlayerJump.net\";", Read("Generated", "PlayerJumpNetCodec.cs"));
            StringAssert.Contains("IMessageCodec<global::FomoxaRpcModels.PlayerJump>", Read("Generated", "PlayerJumpNetAdapter.cs"));
            string registration = Read("Generated", FomoxaGenerator.AdaptersFileName);
            StringAssert.Contains("registry.Channels.Set(PlayerJumpNetCodec.MessageId, global::Fomoxa.Networking.Channel.ReliableOrdered);", registration);
            StringAssert.Contains("registry.Rpcs.Set(\"Game.Player\", \"Jump\", PlayerJumpNetCodec.MessageId);", registration);
            StringAssert.DoesNotContain("registry.Channels.Set(HandWaveNetCodec.MessageId", registration);
            StringAssert.Contains("registry.Rpcs.Set(\"Game.Player+Hand\", \"Wave\", HandWaveNetCodec.MessageId);", registration);
            CollectionAssert.IsEmpty(FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { Jump, Wave }));
        }

        [Test]
        public void RpcModelWithValueParametersHasOneFieldPerParameterAndACodecFromFomoxac()
        {
            FomoxaGenerateResult result = GenerateRpcs(Fire);

            Assert.IsTrue(result.Succeeded, result.Error);
            string model = Read("Generated", FomoxaGenerator.RpcModelsFolder, "GunFire.cs");
            Assert.AreEqual(FomoxaGenerator.RpcModel(Fire), model);
            StringAssert.Contains(
                "    public sealed class GunFire\n"
                + "    {\n"
                + "        [Network(\"Vector3\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public global::UnityEngine.Vector3 At { get; set; }\n"
                + "\n"
                + "        [Network(\"i32\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public int Count { get; set; }\n"
                + "\n"
                + "        [Network(\"string\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public string Label { get; set; } = string.Empty;\n"
                + "\n"
                + "        [Network(\"Greeting\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public global::Sample.Models.Greeting Greeting { get; set; } = new global::Sample.Models.Greeting();\n"
                + "\n"
                + "        [Network(\"Array<u32>\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public global::System.Collections.Generic.List<global::System.UInt32> Targets { get; set; } = new global::System.Collections.Generic.List<global::System.UInt32>();\n"
                + "    }\n",
                model);
            string codec = Read("Generated", "GunFireNetCodec.cs");
            StringAssert.Contains("Vector3NetCodec.Encode(writer, value.At);", codec);
            StringAssert.Contains("writer.WriteI32(value.Count);", codec);
            StringAssert.Contains("writer.WriteString(value.Label);", codec);
            StringAssert.Contains("GreetingNetCodec.Encode(writer, value.Greeting);", codec);
            StringAssert.Contains("writer.WriteArrayCount(value.Targets.Count);", codec);
            Assert.IsTrue(File.Exists(Path.Combine(projectRoot, "Generated", "UnityCodecs", "Vector3NetCodec.cs")));
            StringAssert.Contains("registry.Rpcs.Set(\"Game.Gun\", \"Fire\", GunFireNetCodec.MessageId);", Read("Generated", FomoxaGenerator.AdaptersFileName));
            CollectionAssert.IsEmpty(FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { Fire }));
        }

        [Test]
        public void ChangedParametersMakeTheRpcModelOutOfDate()
        {
            GenerateRpcs(Fire);
            var fewer = new RpcDeclaration("Game.Gun", "Fire", "GunFire", Channel.ReliableOrdered, new[] { new RpcField("Count", "i32", "int", null) });

            IReadOnlyList<string> errors = FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { fewer });

            StringAssert.Contains("RPC Game.Gun.Fire: its model GunFire", errors[0]);
        }

        [Test]
        public void SecondRunWithRpcsChangesNothingAndFomoxacCheckAgreesOutsideUnity()
        {
            GenerateRpcs(Jump, Fire);

            FomoxaGenerateResult second = GenerateRpcs(Jump, Fire);

            Assert.IsTrue(second.Succeeded, second.Error);
            Assert.IsFalse(second.Changed);
            var check = new ProcessStartInfo(FomoxacBinary.PathForThisEditor(), "generate --check")
            {
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (Process process = Process.Start(check))
            {
                process.WaitForExit();
                Assert.AreEqual(0, process.ExitCode);
            }
        }

        [Test]
        public void ModelOfARemovedRpcIsRemoved()
        {
            GenerateRpcs(Jump, Wave);
            string handWritten = Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder, "Notes.cs");
            File.WriteAllText(handWritten, "// mine\n");

            FomoxaGenerateResult result = GenerateRpcs(Wave);

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.IsTrue(result.Changed);
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder, "PlayerJump.cs")));
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", "PlayerJumpNetCodec.cs")));
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", "PlayerJumpNetAdapter.cs")));
            Assert.IsTrue(File.Exists(Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder, "HandWave.cs")));
            StringAssert.DoesNotContain("PlayerJump", Read("Generated", FomoxaGenerator.AdaptersFileName));
            Assert.IsTrue(File.Exists(handWritten));
        }

        [Test]
        public void HandWrittenFileWithTheModelNameIsNotOverwritten()
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder));
            File.WriteAllText(Path.Combine(projectRoot, "Generated", FomoxaGenerator.RpcModelsFolder, "PlayerJump.cs"), "// mine\n");

            FomoxaGenerateResult result = GenerateRpcs(Jump);

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("was not written by com.fomoxa.networking", result.Error);
            Assert.AreEqual("// mine\n", Read("Generated", FomoxaGenerator.RpcModelsFolder, "PlayerJump.cs"));
        }

        [Test]
        public void RpcModelNamedLikeAUserModelIsAFomoxacError()
        {
            FomoxaGenerateResult result = GenerateRpcs(new RpcDeclaration("Game.Player", "Greet", "Greeting", Channel.ReliableOrdered));

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("fomoxac generate exited with", result.Error);
            StringAssert.Contains("Greeting", result.Error);
        }

        [Test]
        public void CheckReportsMissingStaleAndUnregisteredRpcs()
        {
            IReadOnlyList<string> beforeGeneration = FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { Jump });
            GenerateRpcs(Jump);
            IReadOnlyList<string> channelChanged = FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { new RpcDeclaration("Game.Player", "Jump", "PlayerJump", Channel.Unreliable) });
            string adaptersPath = Path.Combine(projectRoot, "Generated", FomoxaGenerator.AdaptersFileName);
            File.WriteAllText(adaptersPath, File.ReadAllText(adaptersPath).Replace("registry.Rpcs.Set", "// registry.Rpcs.Set"));
            IReadOnlyList<string> unregistered = FomoxaGenerator.CheckRpcs(projectRoot, "Generated", new[] { Jump });

            StringAssert.Contains("RPC Game.Player.Jump: its model PlayerJump", beforeGeneration[0]);
            StringAssert.Contains("is missing or out of date", channelChanged[0]);
            StringAssert.Contains("does not register it", unregistered[0]);
            StringAssert.Contains("Tools > Fomoxa > Generate", unregistered[1]);
        }

        [Test]
        public void StateModelIsWrittenOnTheReliableOrderedChannelWithACodecFromFomoxac()
        {
            FomoxaGenerateResult result = GenerateStates(PlayerState);

            Assert.IsTrue(result.Succeeded, result.Error);
            string model = Read("Generated", FomoxaGenerator.StateModelsFolder, "PlayerState.cs");
            Assert.AreEqual(FomoxaGenerator.StateModel(PlayerState), model);
            StringAssert.StartsWith(FomoxaGenerator.StateModelMarker + "Game.Player. Edit the fields, not this file.\n", model);
            StringAssert.Contains("namespace FomoxaStateModels", model);
            StringAssert.Contains(
                "    [Network]\n"
                + "    [Codec(\"net\")]\n"
                + "    [NetworkChannel(\"net\", Channel.ReliableOrdered)]\n"
                + "    public sealed class PlayerState\n"
                + "    {\n"
                + "        [Network(\"i32\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public int Health { get; set; }\n"
                + "\n"
                + "        [Network(\"string\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public string Title { get; set; } = string.Empty;\n"
                + "\n"
                + "        [Network(\"Greeting\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public global::Sample.Models.Greeting Greeting { get; set; } = new global::Sample.Models.Greeting();\n"
                + "    }\n",
                model);
            StringAssert.Contains("IMessageCodec<global::FomoxaStateModels.PlayerState>", Read("Generated", "PlayerStateNetAdapter.cs"));
            StringAssert.Contains("registry.Channels.Set(PlayerStateNetCodec.MessageId, global::Fomoxa.Networking.Channel.ReliableOrdered);", Read("Generated", FomoxaGenerator.AdaptersFileName));
            StringAssert.Contains("\"Generated/StateModels\"", Read("fomoxa.toml"));
            CollectionAssert.IsEmpty(FomoxaGenerator.CheckStates(projectRoot, "Generated", new[] { PlayerState }));
        }

        [Test]
        public void MessageModelIsWrittenWithItsChannelAndACodecFromFomoxac()
        {
            FomoxaGenerateResult result = GenerateMessages(Post, Ping);

            Assert.IsTrue(result.Succeeded, result.Error);
            string model = Read("Generated", FomoxaGenerator.MessageModelsFolder, "ChatPost.cs");
            Assert.AreEqual(FomoxaGenerator.MessageModel(Post), model);
            StringAssert.StartsWith(FomoxaGenerator.MessageModelMarker + "Game.Chat.Post. Edit the method, not this file.\n", model);
            StringAssert.Contains(
                "namespace FomoxaMessageModels\n"
                + "{\n"
                + "    [Network]\n"
                + "    [Codec(\"net\")]\n"
                + "    [NetworkChannel(\"net\", Channel.ReliableOrdered)]\n"
                + "    public sealed class ChatPost\n"
                + "    {\n"
                + "        [Network(\"string\")]\n"
                + "        [Codec(\"net\")]\n"
                + "        public string Text { get; set; } = string.Empty;\n"
                + "    }\n",
                model);
            StringAssert.Contains("[NetworkChannel(\"net\", Channel.Unreliable)]", Read("Generated", FomoxaGenerator.MessageModelsFolder, "ChatPing.cs"));
            StringAssert.Contains("IMessageCodec<global::FomoxaMessageModels.ChatPost>", Read("Generated", "ChatPostNetAdapter.cs"));
            string adapters = Read("Generated", FomoxaGenerator.AdaptersFileName);
            StringAssert.Contains("registry.Channels.Set(ChatPostNetCodec.MessageId, global::Fomoxa.Networking.Channel.ReliableOrdered);", adapters);
            StringAssert.DoesNotContain("ChatPingNetCodec.MessageId", adapters);
            CollectionAssert.IsEmpty(FomoxaGenerator.CheckMessages(projectRoot, "Generated", new[] { Post, Ping }));
        }

        [Test]
        public void CheckReportsMissingAndStaleMessagesAndARemovedMessageLosesItsModel()
        {
            IReadOnlyList<string> beforeGeneration = FomoxaGenerator.CheckMessages(projectRoot, "Generated", new[] { Post });
            GenerateMessages(Post, Ping);
            IReadOnlyList<string> channelChanged = FomoxaGenerator.CheckMessages(projectRoot, "Generated", new[] { new MessageDeclaration("Game.Chat", "Post", "ChatPost", Channel.Unreliable, Post.Fields) });
            string handWritten = Path.Combine(projectRoot, "Generated", FomoxaGenerator.MessageModelsFolder, "Notes.cs");
            File.WriteAllText(handWritten, "// mine\n");

            FomoxaGenerateResult second = GenerateMessages(Post);

            StringAssert.Contains("message Game.Chat.Post: its model ChatPost", beforeGeneration[0]);
            StringAssert.Contains("Tools > Fomoxa > Generate", beforeGeneration[1]);
            StringAssert.Contains("is missing or out of date", channelChanged[0]);
            Assert.IsTrue(second.Succeeded, second.Error);
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", FomoxaGenerator.MessageModelsFolder, "ChatPing.cs")));
            Assert.IsTrue(File.Exists(handWritten));
        }

        [Test]
        public void AHandWrittenFileInTheWayOfAMessageModelIsAnError()
        {
            string folder = Path.Combine(projectRoot, "Generated", FomoxaGenerator.MessageModelsFolder);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "ChatPost.cs"), "// mine\n");

            FomoxaGenerateResult result = GenerateMessages(Post);

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("was not written by com.fomoxa.networking; remove it or give the message Game.Chat.Post another model name with the attribute's argument, as in [ServerMessage(\"...\")]", result.Error);
        }

        [Test]
        public void InputAndReconcileModelsHaveNoChannel()
        {
            var input = new StateDeclaration("Game.Mover", "MoverInput", StateKind.Input, false, new[] { new RpcField("Step", "u32", "uint", null) });
            var reconcile = new StateDeclaration("Game.Mover", "MoverReconcile", StateKind.Reconcile, false, new[] { new RpcField("Position", "i32", "int", null) });

            FomoxaGenerateResult result = GenerateStates(PlayerState, input, reconcile);

            Assert.IsTrue(result.Succeeded, result.Error);
            string inputModel = Read("Generated", FomoxaGenerator.StateModelsFolder, "MoverInput.cs");
            StringAssert.StartsWith(FomoxaGenerator.InputModelMarker + "Game.Mover. Edit the fields, not this file.\n", inputModel);
            StringAssert.DoesNotContain("NetworkChannel", inputModel);
            StringAssert.StartsWith(FomoxaGenerator.ReconcileModelMarker + "Game.Mover.", Read("Generated", FomoxaGenerator.StateModelsFolder, "MoverReconcile.cs"));
            string registration = Read("Generated", FomoxaGenerator.AdaptersFileName);
            StringAssert.Contains("registry.Channels.Set(PlayerStateNetCodec.MessageId", registration);
            StringAssert.DoesNotContain("registry.Channels.Set(MoverInputNetCodec.MessageId", registration);
            StringAssert.DoesNotContain("registry.Channels.Set(MoverReconcileNetCodec.MessageId", registration);
            CollectionAssert.IsEmpty(FomoxaGenerator.CheckStates(projectRoot, "Generated", new[] { PlayerState, input, reconcile }));

            FomoxaGenerateResult second = GenerateStates(PlayerState);

            Assert.IsTrue(second.Succeeded, second.Error);
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", FomoxaGenerator.StateModelsFolder, "MoverInput.cs")));
        }

        [Test]
        public void SecondRunWithStatesChangesNothingAndFomoxacCheckAgreesOutsideUnity()
        {
            GenerateStates(PlayerState);

            FomoxaGenerateResult second = GenerateStates(PlayerState);

            Assert.IsTrue(second.Succeeded, second.Error);
            Assert.IsFalse(second.Changed);
            var check = new ProcessStartInfo(FomoxacBinary.PathForThisEditor(), "generate --check")
            {
                WorkingDirectory = projectRoot,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (Process process = Process.Start(check))
            {
                process.WaitForExit();
                Assert.AreEqual(0, process.ExitCode);
            }
        }

        [Test]
        public void ModelOfARemovedStateIsRemovedAndHandWrittenFilesStay()
        {
            GenerateStates(PlayerState);
            string handWritten = Path.Combine(projectRoot, "Generated", FomoxaGenerator.StateModelsFolder, "Notes.cs");
            File.WriteAllText(handWritten, "// mine\n");

            FomoxaGenerateResult result = GenerateStates();

            Assert.IsTrue(result.Succeeded, result.Error);
            Assert.IsTrue(result.Changed);
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", FomoxaGenerator.StateModelsFolder, "PlayerState.cs")));
            Assert.IsFalse(File.Exists(Path.Combine(projectRoot, "Generated", "PlayerStateNetAdapter.cs")));
            StringAssert.DoesNotContain("PlayerState", Read("Generated", FomoxaGenerator.AdaptersFileName));
            Assert.IsTrue(File.Exists(handWritten));
        }

        [Test]
        public void HandWrittenFileWithTheStateModelNameIsNotOverwritten()
        {
            Directory.CreateDirectory(Path.Combine(projectRoot, "Generated", FomoxaGenerator.StateModelsFolder));
            File.WriteAllText(Path.Combine(projectRoot, "Generated", FomoxaGenerator.StateModelsFolder, "PlayerState.cs"), "// mine\n");

            FomoxaGenerateResult result = GenerateStates(PlayerState);

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("was not written by com.fomoxa.networking", result.Error);
            StringAssert.Contains("[NetworkStateModel(\"...\")]", result.Error);
            Assert.AreEqual("// mine\n", Read("Generated", FomoxaGenerator.StateModelsFolder, "PlayerState.cs"));
        }

        [Test]
        public void CheckReportsMissingStaleAndOffChannelStates()
        {
            IReadOnlyList<string> beforeGeneration = FomoxaGenerator.CheckStates(projectRoot, "Generated", new[] { PlayerState });
            GenerateStates(PlayerState);
            var fewer = new StateDeclaration("Game.Player", "PlayerState", false, new[] { new RpcField("Health", "i32", "int", null) });
            IReadOnlyList<string> fieldsChanged = FomoxaGenerator.CheckStates(projectRoot, "Generated", new[] { fewer });
            string adaptersPath = Path.Combine(projectRoot, "Generated", FomoxaGenerator.AdaptersFileName);
            File.WriteAllText(adaptersPath, File.ReadAllText(adaptersPath).Replace("registry.Channels.Set(PlayerState", "// registry.Channels.Set(PlayerState"));
            IReadOnlyList<string> offChannel = FomoxaGenerator.CheckStates(projectRoot, "Generated", new[] { PlayerState });

            StringAssert.Contains("[NetworkState] fields of Game.Player: their model PlayerState", beforeGeneration[0]);
            StringAssert.Contains("is missing or out of date", fieldsChanged[0]);
            StringAssert.Contains("does not put PlayerState on the reliable-ordered channel", offChannel[0]);
            StringAssert.Contains("Tools > Fomoxa > Generate", offChannel[1]);
        }

        [Test]
        public void FomoxacErrorIsReported()
        {
            File.WriteAllText(Path.Combine(projectRoot, "Models", "GreetingAgain.cs"), GreetingModel.Replace("Sample.Models", "Sample.Other"));

            FomoxaGenerateResult result = Generate();

            Assert.IsFalse(result.Succeeded);
            StringAssert.Contains("fomoxac generate exited with", result.Error);
        }
    }
}
