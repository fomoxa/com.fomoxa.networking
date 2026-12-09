using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fomoxa.Unity.Editor;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class ConsoleProjectTest
    {
        private const string ResponseFile =
            "-target:library\n" +
            "-out:\"Library/Bee/artifacts/24c0000P.dag/Assembly-CSharp.dll\"\n" +
            "-define:UNITY_SERVER\n" +
            "-define:UNITY_STANDALONE_LINUX\n" +
            "-r:\"C:/Program Files/Unity/Hub/Editor/6000.5.7f1/Editor/Data/Managed/UnityEngine/UnityEngine.CoreModule.dll\"\n" +
            "-r:\"Assets/SaveGameFree/Plugins/FullSerializer.dll\"\n" +
            "-r:\"Library/PackageCache/com.fomoxa.networking@7e6ac794c0ac/Runtime/Plugins/Fomoxa.Net.dll\"\n" +
            "-r:\"Library/Bee/artifacts/24c0000P.dag/RedRunner.Simulation.ref.dll\"\n" +
            "-r:\"Library/Bee/artifacts/24c0000P.dag/Fomoxa.Unity.ref.dll\"\n" +
            "-langversion:9.0\n" +
            "-unsafe\n" +
            "/deterministic\n" +
            "\"Assets/Scripts/RedRunner/Networking/NetworkGame.cs\"\n" +
            "\"Assets/Scripts/RedRunner/UI/UIManager.cs\"\n";

        [Test]
        public void TheResponseFileGivesDefinesSourcesAndReferences()
        {
            ConsoleAssembly assembly = ConsoleResponseFile.Parse("Assembly-CSharp", ResponseFile.Replace("\n", "\r\n"));

            Assert.That(assembly.name, Is.EqualTo("Assembly-CSharp"));
            Assert.That(assembly.defines, Is.EqualTo(new[] { "UNITY_SERVER", "UNITY_STANDALONE_LINUX" }));
            Assert.That(assembly.sources, Is.EqualTo(new[] { "Assets/Scripts/RedRunner/Networking/NetworkGame.cs", "Assets/Scripts/RedRunner/UI/UIManager.cs" }));
            Assert.That(assembly.references, Is.EqualTo(new[] { "RedRunner.Simulation", "Fomoxa.Unity" }));
            Assert.That(assembly.precompiled, Is.EqualTo(new[] { "Assets/SaveGameFree/Plugins/FullSerializer.dll" }));
            Assert.That(assembly.languageVersion, Is.EqualTo("9.0"));
            Assert.That(assembly.allowUnsafe, Is.True);
        }

        [TestCase("Assets/Scripts/RedRunner/UI", "Assets/Scripts/RedRunner/UI/UIManager.cs", true)]
        [TestCase("Assets/Scripts/RedRunner/UI/", "Assets/Scripts/RedRunner/UI/Menu/Button.cs", true)]
        [TestCase("Assets/Scripts/RedRunner/UI", "Assets/Scripts/RedRunner/UIManager.cs", false)]
        [TestCase("**/UIManager.cs", "Assets/Scripts/RedRunner/UIManager.cs", true)]
        [TestCase("**/UIManager.cs", "UIManager.cs", true)]
        [TestCase("Assets/*/AudioManager.cs", "Assets/Scripts/AudioManager.cs", true)]
        [TestCase("Assets/*/AudioManager.cs", "Assets/Scripts/Audio/AudioManager.cs", false)]
        [TestCase("Assets/Standard Assets/CrossPlatformInput/**", "Assets/Standard Assets/CrossPlatformInput/Scripts/Joystick.cs", true)]
        [TestCase("Assets/Scripts/Player?.cs", "Assets/Scripts/Player1.cs", true)]
        [TestCase("Assets/Scripts/Player?.cs", "Assets/Scripts/Player.cs", false)]
        public void AnExclusionMatchesFoldersAndPatterns(string pattern, string path, bool matches)
        {
            Assert.That(new ConsoleGlob(new[] { pattern }).Matches(path), Is.EqualTo(matches));
        }

        [TestCase("ConsoleServer~", true)]
        [TestCase("Build/Console", true)]
        [TestCase("Assets/Console", false)]
        [TestCase("Packages/Console", false)]
        [TestCase("../Console", false)]
        [TestCase("", false)]
        public void TheProjectFolderStaysInsideTheProjectAndOutsideAssets(string folder, bool valid)
        {
            Assert.That(FomoxaConsoleProject.ValidFolder(folder), Is.EqualTo(valid));
        }

        [Test]
        public void TheClosureFollowsReferencesAndSkipsUnityAndFomoxaAssemblies()
        {
            var errors = new List<string>();
            List<ConsoleAssembly> closure = ConsoleProjectWriter.Closure(ServerAssemblies(), new[] { "Assembly-CSharp" }, errors);

            Assert.That(errors, Is.Empty);
            Assert.That(closure.Select(assembly => assembly.name), Is.EqualTo(new[] { "Assembly-CSharp", "Assembly-CSharp-firstpass", "RedRunner.Simulation" }));
        }

        [Test]
        public void AMarkedAssemblyThatIsNotCompiledForTheServerIsAnError()
        {
            var errors = new List<string>();
            ConsoleProjectWriter.Closure(ServerAssemblies(), new[] { "Missing.Game" }, errors);

            Assert.That(errors, Has.Count.EqualTo(1));
            StringAssert.Contains("'Missing.Game'", errors[0]);
        }

        [Test]
        public void TheProjectListsSourcesWithoutExclusionsAndPrefersTheActiveFileList()
        {
            var errors = new List<string>();
            string project = ConsoleProjectWriter.Write(Input(), errors);

            Assert.That(errors, Is.Empty);
            StringAssert.Contains("<FomoxaUnitySource Include=\"$(FomoxaUnityProject)Assets/Scripts/Networking/NetworkGame.cs\" Assembly=\"Assembly-CSharp\" />", project);
            StringAssert.Contains("<FomoxaUnitySource Include=\"$(FomoxaUnityProject)Assets/Scripts/Networking/Added.cs\" Assembly=\"Assembly-CSharp\" />", project);
            StringAssert.DoesNotContain("UIManager.cs", project);
            StringAssert.DoesNotContain("Removed.cs", project);
            StringAssert.Contains("<FomoxaUnitySource Include=\"$(FomoxaUnityProject)Assets/Simulation/Rules.cs\" Assembly=\"RedRunner.Simulation\" />", project);
            StringAssert.Contains("<FomoxaAssembly Include=\"Assembly-CSharp\" LanguageVersion=\"9.0\" Defines=\"UNITY_SERVER,UNITY_STANDALONE_LINUX\" />", project);
            StringAssert.Contains("<HintPath>$(FomoxaUnityProject)Assets/Plugins/Json.dll</HintPath>", project);
            StringAssert.DoesNotContain("SaveGameFree", project);
            StringAssert.Contains("<FomoxaUnityProject>$(MSBuildThisFileDirectory)../</FomoxaUnityProject>", project);
            StringAssert.Contains("<AssemblyName>RedRunner.Server</AssemblyName>", project);
        }

        [Test]
        public void ThePackageSourceIsTheCommandLineThenPackagesThenTheResolvedFolder()
        {
            string project = ConsoleProjectWriter.Write(Input(), new List<string>());

            string core = "<FomoxaNetworking Condition=\"'$(FomoxaNetworking)' == '' and '$(Core)' != ''\">$(Core)</FomoxaNetworking>";
            string embedded = "<FomoxaNetworking Condition=\"'$(FomoxaNetworking)' == '' and Exists('$(FomoxaUnityProject)Packages/com.fomoxa.networking/package.json')\">$(FomoxaUnityProject)Packages/com.fomoxa.networking</FomoxaNetworking>";
            string cache = "<FomoxaNetworking Condition=\"'$(FomoxaNetworking)' == '' and Exists('$(FomoxaUnityProject)Library/PackageCache/com.fomoxa.networking@7e6ac794c0ac/package.json')\">$(FomoxaUnityProject)Library/PackageCache/com.fomoxa.networking@7e6ac794c0ac</FomoxaNetworking>";
            Assert.That(project.IndexOf(core), Is.GreaterThan(0));
            Assert.That(project.IndexOf(embedded), Is.GreaterThan(project.IndexOf(core)));
            Assert.That(project.IndexOf(cache), Is.GreaterThan(project.IndexOf(embedded)));
            StringAssert.Contains("<FomoxaRapier Condition=\"'$(FomoxaRapier)' == '' and '$(Rapier)' != ''\">$(Rapier)</FomoxaRapier>", project);
            StringAssert.Contains("$(FomoxaUnityProject)../networking-rapier/com.fomoxa.networking.rapier", project);
        }

        [Test]
        public void TheResponseFilesAreReadFromTheServerPlayerCompilation()
        {
            string artifacts = Path.Combine(Path.GetTempPath(), "fomoxa-console-artifacts-" + System.Guid.NewGuid().ToString("N"));
            try
            {
                WriteResponseFiles(Path.Combine(artifacts, "aaaaP.dag"), "-define:UNITY_SERVER\n");
                WriteResponseFiles(Path.Combine(artifacts, "bbbbE.dag"), "-define:UNITY_SERVER\n-define:UNITY_EDITOR\n");
                WriteResponseFiles(Path.Combine(artifacts, "ccccP.dag"), "-define:UNITY_STANDALONE_WIN\n");
                Directory.CreateDirectory(Path.Combine(artifacts, "ddddP.dag"));
                File.WriteAllText(Path.Combine(artifacts, "ddddP.dag", "A.rsp"), "-define:UNITY_SERVER\n");

                string found = ConsoleServerAssemblies.FindResponseFiles(artifacts, new[] { "A", "B" });

                Assert.That(Path.GetFileName(found), Is.EqualTo("aaaaP.dag"));
            }
            finally
            {
                Directory.Delete(artifacts, true);
            }
        }

        [Test]
        public void TheLinuxDedicatedServerCompilationMatchesTheActiveFileList()
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneLinux64))
            {
                Assert.Ignore("the Linux Build Support module is not installed");
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var errors = new List<string>();
            ConsoleAssembly[] server = ConsoleServerAssemblies.Read(projectRoot, errors);

            Assert.That(errors, Is.Empty);
            Assert.That(server, Is.Not.Empty);
            Dictionary<string, string[]> active = ConsoleServerAssemblies.ActiveSources(projectRoot);
            foreach (ConsoleAssembly assembly in server)
            {
                Assert.That(assembly.defines, Does.Contain("UNITY_SERVER"), assembly.name);
                Assert.That(assembly.defines.Any(define => define.StartsWith("UNITY_EDITOR")), Is.False, assembly.name);
                if (active.TryGetValue(assembly.name, out string[] sources))
                {
                    Assert.That(assembly.sources.OrderBy(source => source), Is.EqualTo(sources.OrderBy(source => source)), assembly.name);
                }
            }

            string[] activeNames = CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(assembly => assembly.name).ToArray();
            Assert.That(server.Select(assembly => assembly.name).Intersect(activeNames), Is.Not.Empty);
        }

        private static void WriteResponseFiles(string dag, string text)
        {
            Directory.CreateDirectory(dag);
            File.WriteAllText(Path.Combine(dag, "A.rsp"), text);
            File.WriteAllText(Path.Combine(dag, "B.rsp"), text);
            File.WriteAllText(Path.Combine(dag, "A.dll.mvfrm.rsp"), "");
        }

        private static ConsoleAssembly[] ServerAssemblies() => new[]
        {
            Assembly("Assembly-CSharp", new[] { "Assets/Scripts/Networking/NetworkGame.cs", "Assets/Scripts/UI/UIManager.cs", "Assets/Scripts/Networking/Removed.cs" }, new[] { "Assembly-CSharp-firstpass", "RedRunner.Simulation", "Fomoxa.Unity", "Unity.TextMeshPro", "Timeline" }, new[] { "Assets/Plugins/Json.dll", "Assets/SaveGameFree/Plugins/FullSerializer.dll" }),
            Assembly("Assembly-CSharp-firstpass", new[] { "Assets/Standard Assets/Utility/Timer.cs" }, new string[0], new string[0]),
            Assembly("RedRunner.Simulation", new[] { "Assets/Simulation/Rules.cs" }, new string[0], new string[0]),
            Assembly("Fomoxa.Unity", new[] { "Library/PackageCache/com.fomoxa.networking@7e6ac794c0ac/Runtime/Unity/NetworkObject.cs" }, new string[0], new string[0]),
            Assembly("Unity.TextMeshPro", new[] { "Library/PackageCache/com.unity.ugui@1/TMP/TMP_Text.cs" }, new string[0], new string[0]),
            Assembly("Timeline", new[] { "Library/PackageCache/com.unity.timeline@1/Runtime/Clip.cs" }, new string[0], new string[0]),
        };

        private static ConsoleAssembly Assembly(string name, string[] sources, string[] references, string[] precompiled) => new ConsoleAssembly
        {
            name = name,
            languageVersion = "9.0",
            defines = new[] { "UNITY_SERVER", "UNITY_STANDALONE_LINUX" },
            sources = sources,
            references = references,
            precompiled = precompiled,
        };

        private static ConsoleProjectInput Input() => new ConsoleProjectInput
        {
            ProjectName = "RedRunner.Server",
            FolderToProjectRoot = "../",
            ServerAssemblies = ServerAssemblies(),
            ActiveSources = new Dictionary<string, string[]>
            {
                ["Assembly-CSharp"] = new[] { "Assets/Scripts/Networking/NetworkGame.cs", "Assets/Scripts/UI/UIManager.cs", "Assets/Scripts/Networking/Added.cs" },
            },
            MarkedAssemblies = new[] { "Assembly-CSharp" },
            Excludes = new[] { "Assets/Scripts/UI", "Assets/SaveGameFree/" },
            Packages = new[]
            {
                new ConsolePackage(FomoxaConsoleProject.NetworkingPackage, "Core", "FomoxaNetworking", "Library/PackageCache/com.fomoxa.networking@7e6ac794c0ac"),
                new ConsolePackage(FomoxaConsoleProject.RapierPackage, "Rapier", "FomoxaRapier", "../networking-rapier/com.fomoxa.networking.rapier"),
            },
        };
    }
}
