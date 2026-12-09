using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Fomoxa.Console.Rewrite
{
    public static class Program
    {
        public const string UnityNamespace = "UnityEngine";
        public const string ConsoleNamespace = "Fomoxa.Engine";
        public const string ConsoleDefine = "FOMOXA_CONSOLE";

        public static int Main(string[] arguments)
        {
            if (arguments.Length != 1)
            {
                System.Console.Error.WriteLine("usage: Fomoxa.Console.Rewrite <input file>");
                return 2;
            }

            RewriteInput input = RewriteInput.Read(File.ReadAllLines(arguments[0]));
            var outputs = new List<string>();
            int changed = 0;
            int names = 0;
            foreach (RewriteFile file in input.Files)
            {
                RewriteAssembly assembly = input.Assemblies[file.Assembly];
                string text = File.ReadAllText(file.Path);
                string rewritten = RewriteSource(text, file.Path, assembly, input.ProjectDefines, out int count);
                names += count;
                string destination = Destination(input, file);
                outputs.Add(destination);
                if (WriteIfChanged(destination, rewritten))
                {
                    changed++;
                }
            }

            WriteIfChanged(Path.Combine(input.Output, "..", "files.txt"), string.Join("\n", outputs) + "\n");
            System.Console.WriteLine("fomoxa rewrite: " + input.Files.Count + " files, " + names + " UnityEngine names, " + changed + " written");
            return 0;
        }

        public static string RewriteSource(string text, string path, RewriteAssembly assembly, IReadOnlyCollection<string> projectDefines, out int count)
        {
            var defines = new HashSet<string>(assembly.Defines, StringComparer.Ordinal) { ConsoleDefine };
            var options = new CSharpParseOptions(assembly.LanguageVersion, preprocessorSymbols: defines);
            SyntaxTree tree = CSharpSyntaxTree.ParseText(text, options, path);
            var changes = new List<TextChange>();
            foreach (IdentifierNameSyntax name in tree.GetRoot().DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (name.Identifier.ValueText != UnityNamespace || !IsNamespaceUse(name, out bool aliasQualified))
                {
                    continue;
                }

                changes.Add(new TextChange(name.Identifier.Span, aliasQualified ? ConsoleNamespace : "global::" + ConsoleNamespace));
            }

            count = changes.Count;
            var header = new StringBuilder();
            foreach (string symbol in projectDefines.Where(symbol => !defines.Contains(symbol)).OrderBy(symbol => symbol, StringComparer.Ordinal))
            {
                header.Append("#undef ").Append(symbol).Append('\n');
            }

            foreach (string symbol in defines.Where(symbol => !projectDefines.Contains(symbol)).OrderBy(symbol => symbol, StringComparer.Ordinal))
            {
                header.Append("#define ").Append(symbol).Append('\n');
            }

            header.Append("#line 1 \"").Append(path.Replace('\\', '/')).Append("\"\n");
            return header + tree.GetText().WithChanges(changes).ToString();
        }

        public static bool IsNamespaceUse(IdentifierNameSyntax name, out bool aliasQualified)
        {
            SyntaxNode node = name;
            aliasQualified = name.Parent is AliasQualifiedNameSyntax alias && alias.Name == name && alias.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword);
            if (aliasQualified)
            {
                node = name.Parent;
            }

            while (node.Parent is QualifiedNameSyntax qualified && qualified.Left == node)
            {
                node = qualified;
            }

            if (node.Parent is UsingDirectiveSyntax usingDirective && usingDirective.Name == node)
            {
                return true;
            }

            if (aliasQualified)
            {
                return true;
            }

            return (name.Parent is QualifiedNameSyntax leftOfName && leftOfName.Left == name) ||
                   (name.Parent is MemberAccessExpressionSyntax access && access.Expression == name);
        }

        private static string Destination(RewriteInput input, RewriteFile file)
        {
            string relative = Path.GetRelativePath(input.Root, file.Path).Replace('\\', '/');
            if (relative.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            {
                relative = "external/" + Path.GetFileName(file.Path);
            }

            return Path.GetFullPath(Path.Combine(input.Output, file.Assembly, relative));
        }

        private static bool WriteIfChanged(string path, string text)
        {
            if (File.Exists(path) && File.ReadAllText(path) == text)
            {
                return false;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return true;
        }
    }

    public sealed class RewriteAssembly
    {
        public RewriteAssembly(string name, LanguageVersion languageVersion, IReadOnlyCollection<string> defines)
        {
            Name = name;
            LanguageVersion = languageVersion;
            Defines = defines;
        }

        public string Name { get; }

        public LanguageVersion LanguageVersion { get; }

        public IReadOnlyCollection<string> Defines { get; }
    }

    public sealed class RewriteFile
    {
        public RewriteFile(string assembly, string path)
        {
            Assembly = assembly;
            Path = path;
        }

        public string Assembly { get; }

        public string Path { get; }
    }

    public sealed class RewriteInput
    {
        public string Output { get; private set; }

        public string Root { get; private set; }

        public HashSet<string> ProjectDefines { get; } = new HashSet<string>(StringComparer.Ordinal);

        public Dictionary<string, RewriteAssembly> Assemblies { get; } = new Dictionary<string, RewriteAssembly>(StringComparer.Ordinal);

        public List<RewriteFile> Files { get; } = new List<RewriteFile>();

        public static RewriteInput Read(IEnumerable<string> lines)
        {
            var input = new RewriteInput();
            foreach (string line in lines.Where(line => line.Length > 0))
            {
                string[] parts = line.Split('|');
                switch (parts[0])
                {
                    case "out":
                        input.Output = Path.GetFullPath(parts[1]);
                        break;
                    case "root":
                        input.Root = Path.GetFullPath(parts[1]);
                        break;
                    case "project":
                        input.ProjectDefines.UnionWith(Symbols(parts[1]));
                        break;
                    case "assembly":
                        LanguageVersion version = LanguageVersionFacts.TryParse(parts[2], out LanguageVersion parsed) ? parsed : LanguageVersion.CSharp9;
                        input.Assemblies[parts[1]] = new RewriteAssembly(parts[1], version, Symbols(parts[3]).ToArray());
                        break;
                    case "file":
                        input.Files.Add(new RewriteFile(parts[1], parts[2]));
                        break;
                    default:
                        throw new FormatException("unknown line in the rewrite input: " + line);
                }
            }

            return input;
        }

        private static IEnumerable<string> Symbols(string list) => list.Split(',', ';').Select(symbol => symbol.Trim()).Where(symbol => symbol.Length > 0);
    }
}
