using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;

namespace Fomoxa.Unity.Editor
{
    internal sealed class ConsoleProjectInput
    {
        public string ProjectName;
        public string FolderToProjectRoot;
        public IReadOnlyList<ConsoleAssembly> ServerAssemblies;
        public IReadOnlyDictionary<string, string[]> ActiveSources;
        public IReadOnlyList<string> MarkedAssemblies;
        public IReadOnlyList<string> Excludes;
        public IReadOnlyList<ConsolePackage> Packages;
    }

    internal static class ConsoleProjectWriter
    {
        private static readonly string[] EngineAssemblyPrefixes = { "Unity.", "UnityEngine.", "UnityEditor.", "Fomoxa." };
        private static readonly string[] EnginePackageFolders = { "Library/PackageCache/com.unity.", "Packages/com.unity." };

        public static List<ConsoleAssembly> Closure(IReadOnlyList<ConsoleAssembly> serverAssemblies, IReadOnlyList<string> marked, List<string> errors)
        {
            Dictionary<string, ConsoleAssembly> byName = serverAssemblies.ToDictionary(assembly => assembly.name, StringComparer.Ordinal);
            var result = new List<ConsoleAssembly>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var pending = new Queue<string>();
            foreach (string name in marked.Where(name => !string.IsNullOrWhiteSpace(name)).Select(name => name.Trim()))
            {
                if (!byName.ContainsKey(name))
                {
                    errors.Add("the console assembly '" + name + "' is not compiled for Linux Dedicated Server");
                    continue;
                }

                pending.Enqueue(name);
            }

            while (pending.Count > 0)
            {
                string name = pending.Dequeue();
                if (!seen.Add(name) || !byName.TryGetValue(name, out ConsoleAssembly assembly) || IsEngineAssembly(assembly))
                {
                    continue;
                }

                result.Add(assembly);
                foreach (string reference in assembly.references ?? new string[0])
                {
                    pending.Enqueue(reference);
                }
            }

            return result.OrderBy(assembly => assembly.name, StringComparer.Ordinal).ToList();
        }

        public static bool IsEngineAssembly(ConsoleAssembly assembly) =>
            EngineAssemblyPrefixes.Any(prefix => assembly.name.StartsWith(prefix, StringComparison.Ordinal)) ||
            (assembly.sources != null && assembly.sources.Length > 0 && assembly.sources.All(source => EnginePackageFolders.Any(folder => source.StartsWith(folder, StringComparison.Ordinal))));

        public static string Write(ConsoleProjectInput input, List<string> errors)
        {
            List<ConsoleAssembly> closure = Closure(input.ServerAssemblies, input.MarkedAssemblies, errors);
            if (errors.Count > 0)
            {
                return null;
            }

            var excludes = new ConsoleGlob(input.Excludes);
            string root = "$(FomoxaUnityProject)";
            var text = new StringBuilder();
            text.Append("<Project Sdk=\"Microsoft.NET.Sdk\">\n\n");
            text.Append("  <PropertyGroup>\n");
            Property(text, "TargetFramework", "net8.0");
            Property(text, "LangVersion", LanguageVersion(closure));
            Property(text, "Nullable", "disable");
            Property(text, "AllowUnsafeBlocks", closure.Any(assembly => assembly.allowUnsafe) ? "true" : "false");
            Property(text, "EnableDefaultCompileItems", "false");
            Property(text, "AssemblyName", input.ProjectName);
            Property(text, "RootNamespace", input.ProjectName);
            Property(text, "FomoxaUnityProject", "$(MSBuildThisFileDirectory)" + input.FolderToProjectRoot);
            text.Append("  </PropertyGroup>\n\n");

            text.Append("  <PropertyGroup>\n");
            foreach (ConsolePackage package in input.Packages)
            {
                string property = package.FolderProperty;
                text.Append("    <").Append(property).Append(" Condition=\"'$(").Append(property).Append(")' == '' and '$(").Append(package.CommandLineProperty).Append(")' != ''\">$(").Append(package.CommandLineProperty).Append(")</").Append(property).Append(">\n");
                Candidate(text, property, root + "Packages/" + package.Name);
                if (!string.IsNullOrEmpty(package.ResolvedPath) && !package.ResolvedPath.StartsWith("Packages/", StringComparison.Ordinal))
                {
                    Candidate(text, property, root + package.ResolvedPath);
                }
            }

            text.Append("  </PropertyGroup>\n\n");

            text.Append("  <ItemGroup>\n");
            foreach (ConsoleAssembly assembly in closure)
            {
                text.Append("    <FomoxaAssembly Include=\"").Append(Escape(assembly.name)).Append("\" LanguageVersion=\"").Append(Escape(assembly.languageVersion ?? ""))
                    .Append("\" Defines=\"").Append(Escape(string.Join(",", assembly.defines ?? new string[0]))).Append("\" />\n");
            }

            foreach (ConsoleAssembly assembly in closure)
            {
                string[] sources = input.ActiveSources != null && input.ActiveSources.TryGetValue(assembly.name, out string[] active) ? active : assembly.sources ?? new string[0];
                foreach (string source in sources.Where(source => !excludes.Matches(source)).OrderBy(source => source, StringComparer.Ordinal))
                {
                    text.Append("    <FomoxaUnitySource Include=\"").Append(Escape(root + source)).Append("\" Assembly=\"").Append(Escape(assembly.name)).Append("\" />\n");
                }
            }

            text.Append("  </ItemGroup>\n\n");

            string[] precompiled = closure.SelectMany(assembly => assembly.precompiled ?? new string[0]).Where(path => !excludes.Matches(path)).Distinct().OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (precompiled.Length > 0)
            {
                text.Append("  <ItemGroup>\n");
                foreach (string path in precompiled)
                {
                    string file = path.Substring(path.LastIndexOf('/') + 1);
                    text.Append("    <Reference Include=\"").Append(Escape(file.Substring(0, file.Length - ".dll".Length))).Append("\">\n");
                    text.Append("      <HintPath>").Append(Escape(root + path)).Append("</HintPath>\n");
                    text.Append("    </Reference>\n");
                }

                text.Append("  </ItemGroup>\n\n");
            }

            text.Append("  <Import Project=\"$(FomoxaNetworking)/Tools~/console/Fomoxa.Console.targets\" Condition=\"'$(FomoxaNetworking)' != '' and Exists('$(FomoxaNetworking)/Tools~/console/Fomoxa.Console.targets')\" />\n\n");
            text.Append("  <Target Name=\"FomoxaPackageMissing\" BeforeTargets=\"_CheckForInvalidConfigurationAndPlatform;Restore\" Condition=\"'$(FomoxaConsoleTargetsImported)' != 'true'\">\n");
            text.Append("    <Error Text=\"The source of com.fomoxa.networking was not found. Open the Unity project once so that the Package Manager fills Library/PackageCache, or copy the package sources with 'dotnet msbuild -t:FomoxaCopyPackages' on a machine that has them and build with -p:Core=&lt;folder&gt;/com.fomoxa.networking -p:Rapier=&lt;folder&gt;/com.fomoxa.networking.rapier.\" />\n");
            text.Append("  </Target>\n\n");
            text.Append("</Project>\n");
            return text.ToString();
        }

        private static void Candidate(StringBuilder text, string property, string folder)
        {
            text.Append("    <").Append(property).Append(" Condition=\"'$(").Append(property).Append(")' == '' and Exists('").Append(Escape(folder)).Append("/package.json')\">")
                .Append(Escape(folder)).Append("</").Append(property).Append(">\n");
        }

        private static string LanguageVersion(IEnumerable<ConsoleAssembly> closure)
        {
            double highest = 9.0;
            foreach (ConsoleAssembly assembly in closure)
            {
                if (double.TryParse(assembly.languageVersion, NumberStyles.Float, CultureInfo.InvariantCulture, out double version) && version > highest)
                {
                    highest = version;
                }
            }

            return highest.ToString("0.0", CultureInfo.InvariantCulture);
        }

        private static void Property(StringBuilder text, string name, string value) =>
            text.Append("    <").Append(name).Append('>').Append(Escape(value)).Append("</").Append(name).Append(">\n");

        private static string Escape(string value) => SecurityElement.Escape(value);
    }
}
