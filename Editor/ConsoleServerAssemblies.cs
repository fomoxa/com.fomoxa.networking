using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Player;
using UnityEditor.Compilation;

namespace Fomoxa.Unity.Editor
{
    internal static class ConsoleServerAssemblies
    {
        private const string BeeArtifacts = "Library/Bee/artifacts";
        private const string CompileOutput = "Temp/FomoxaConsoleCompile";

        public static bool ServerTargetActive =>
            EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneLinux64 &&
            EditorUserBuildSettings.standaloneBuildSubtarget == StandaloneBuildSubtarget.Server;

        public static ConsoleAssembly[] Read(string projectRoot, List<string> errors) =>
            ServerTargetActive ? FromPipeline(projectRoot) : FromPlayerCompilation(projectRoot, errors);

        public static Dictionary<string, string[]> ActiveSources(string projectRoot) =>
            CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)
                .ToDictionary(assembly => assembly.name, assembly => assembly.sourceFiles.Select(file => Physical(projectRoot, file)).ToArray());

        public static ConsoleAssembly[] FromPipeline(string projectRoot) =>
            CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(assembly => FromPipelineAssembly(projectRoot, assembly)).ToArray();

        private static ConsoleAssembly FromPipelineAssembly(string projectRoot, UnityEditor.Compilation.Assembly assembly)
        {
            var references = assembly.assemblyReferences.Select(reference => reference.name).ToList();
            var precompiled = new List<string>();
            foreach (string path in assembly.compiledAssemblyReferences)
            {
                ConsoleResponseFile.AddReference(Physical(projectRoot, path), new List<string>(), precompiled);
            }

            return new ConsoleAssembly
            {
                name = assembly.name,
                languageVersion = assembly.compilerOptions.LanguageVersion ?? "",
                allowUnsafe = assembly.compilerOptions.AllowUnsafeCode,
                defines = assembly.defines,
                sources = assembly.sourceFiles.Select(file => Physical(projectRoot, file)).ToArray(),
                references = references.ToArray(),
                precompiled = precompiled.ToArray(),
            };
        }

        private static ConsoleAssembly[] FromPlayerCompilation(string projectRoot, List<string> errors)
        {
            var settings = new ScriptCompilationSettings
            {
                target = BuildTarget.StandaloneLinux64,
                group = BuildTargetGroup.Standalone,
                subtarget = (int)StandaloneBuildSubtarget.Server,
                options = ScriptCompilationOptions.None,
            };
            string output = Path.Combine(projectRoot, CompileOutput);
            Directory.CreateDirectory(output);
            ScriptCompilationResult result = PlayerBuildInterface.CompilePlayerScripts(settings, output);
            string[] expected = ConsoleResponseFile.AssemblyNames(result.assemblies).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            if (expected.Length == 0)
            {
                errors.Add("compiling the player scripts for Linux Dedicated Server failed; check the Console for compiler errors, and install the Linux Dedicated Server Build Support module, or switch the active build target to Linux Dedicated Server");
                return null;
            }

            string dag = FindResponseFiles(Path.Combine(projectRoot, BeeArtifacts), expected);
            if (dag == null)
            {
                errors.Add("the compiler response files of the Linux Dedicated Server compilation were not found under " + BeeArtifacts + " for the assemblies " + string.Join(", ", expected) + "; switch the active build target to Linux Dedicated Server and generate again");
                return null;
            }

            return expected.Select(name => WithProjectPaths(projectRoot, ConsoleResponseFile.Parse(name, File.ReadAllText(Path.Combine(dag, name + ".rsp"))))).ToArray();
        }

        private static ConsoleAssembly WithProjectPaths(string projectRoot, ConsoleAssembly assembly)
        {
            assembly.sources = assembly.sources.Select(file => Relative(projectRoot, file)).ToArray();
            return assembly;
        }

        internal static string FindResponseFiles(string artifacts, IReadOnlyCollection<string> expected)
        {
            if (!Directory.Exists(artifacts))
            {
                return null;
            }

            string best = null;
            DateTime newest = DateTime.MinValue;
            foreach (string dag in Directory.GetDirectories(artifacts, "*P.dag"))
            {
                string[] names = Directory.GetFiles(dag, "*.rsp")
                    .Select(Path.GetFileName)
                    .Where(file => !file.EndsWith(".dll.mvfrm.rsp", StringComparison.Ordinal))
                    .Select(file => file.Substring(0, file.Length - ".rsp".Length))
                    .OrderBy(name => name, StringComparer.Ordinal)
                    .ToArray();
                if (!names.SequenceEqual(expected))
                {
                    continue;
                }

                string sample = File.ReadAllText(Path.Combine(dag, expected.First() + ".rsp"));
                if (!sample.Contains("-define:UNITY_SERVER") || sample.Contains("-define:UNITY_EDITOR"))
                {
                    continue;
                }

                DateTime written = names.Max(name => File.GetLastWriteTimeUtc(Path.Combine(dag, name + ".rsp")));
                if (written > newest)
                {
                    newest = written;
                    best = dag;
                }
            }

            return best;
        }

        internal static string Physical(string projectRoot, string path) => Relative(projectRoot, FileUtil.GetPhysicalPath(ConsoleResponseFile.Normalize(path)));

        internal static string Relative(string projectRoot, string path)
        {
            string normalized = ConsoleResponseFile.Normalize(path);
            if (!Path.IsPathRooted(normalized))
            {
                return normalized;
            }

            return ConsoleResponseFile.Normalize(Path.GetRelativePath(projectRoot, normalized));
        }
    }
}
