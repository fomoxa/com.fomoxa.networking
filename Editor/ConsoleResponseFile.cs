using System;
using System.Collections.Generic;
using System.Linq;

namespace Fomoxa.Unity.Editor
{
    internal static class ConsoleResponseFile
    {
        private const string BeeArtifacts = "Library/Bee/artifacts/";
        private const string ReferenceSuffix = ".ref.dll";

        public static ConsoleAssembly Parse(string assemblyName, string text)
        {
            var defines = new List<string>();
            var sources = new List<string>();
            var references = new List<string>();
            var precompiled = new List<string>();
            string languageVersion = "";
            bool allowUnsafe = false;
            foreach (string rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.StartsWith("-define:", StringComparison.Ordinal))
                {
                    defines.Add(line.Substring("-define:".Length));
                }
                else if (line.StartsWith("-langversion:", StringComparison.Ordinal))
                {
                    languageVersion = line.Substring("-langversion:".Length);
                }
                else if (line == "-unsafe" || line == "/unsafe" || line == "-unsafe+" || line == "/unsafe+")
                {
                    allowUnsafe = true;
                }
                else if (line.StartsWith("-r:", StringComparison.Ordinal))
                {
                    AddReference(Unquote(line.Substring("-r:".Length)), references, precompiled);
                }
                else if (line.StartsWith("\"", StringComparison.Ordinal) && line.EndsWith(".cs\"", StringComparison.Ordinal))
                {
                    sources.Add(Normalize(Unquote(line)));
                }
            }

            return new ConsoleAssembly
            {
                name = assemblyName,
                languageVersion = languageVersion,
                allowUnsafe = allowUnsafe,
                defines = defines.ToArray(),
                sources = sources.ToArray(),
                references = references.ToArray(),
                precompiled = precompiled.ToArray(),
            };
        }

        public static void AddReference(string path, List<string> references, List<string> precompiled)
        {
            string normalized = Normalize(path);
            if (normalized.StartsWith(BeeArtifacts, StringComparison.Ordinal) && normalized.EndsWith(ReferenceSuffix, StringComparison.Ordinal))
            {
                string file = normalized.Substring(normalized.LastIndexOf('/') + 1);
                references.Add(file.Substring(0, file.Length - ReferenceSuffix.Length));
            }
            else if (normalized.StartsWith("Library/ScriptAssemblies/", StringComparison.Ordinal) && normalized.EndsWith(".dll", StringComparison.Ordinal))
            {
                string file = normalized.Substring(normalized.LastIndexOf('/') + 1);
                references.Add(file.Substring(0, file.Length - ".dll".Length));
            }
            else if (normalized.StartsWith("Assets/", StringComparison.Ordinal) || normalized.StartsWith("Packages/", StringComparison.Ordinal))
            {
                precompiled.Add(normalized);
            }
        }

        public static string Normalize(string path) => path.Replace('\\', '/');

        public static IEnumerable<string> AssemblyNames(IEnumerable<string> outputFiles) =>
            outputFiles.Select(Normalize).Select(file => file.Substring(file.LastIndexOf('/') + 1)).Select(file => file.EndsWith(".dll", StringComparison.Ordinal) ? file.Substring(0, file.Length - 4) : file);

        private static string Unquote(string value) => value.Length >= 2 && value[0] == '"' && value[value.Length - 1] == '"' ? value.Substring(1, value.Length - 2) : value;
    }
}
