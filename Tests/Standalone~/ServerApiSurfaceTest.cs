using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Fomoxa.Networking.Tests.Surface;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class ServerApiSurfaceTest
    {
        private static readonly Regex NamespaceDeclaration = new Regex(@"^namespace\s+([\w.]+)", RegexOptions.Multiline);
        private static readonly Regex PublicTypeDeclaration = new Regex(@"^    public\s+(?:(?:sealed|abstract|static|readonly|partial)\s+)*(?:class|struct|interface|enum)\s+(\w+)", RegexOptions.Multiline);

        [Test]
        public void TheSurfaceFileListsExactlyTheSurfaceOfTheConsoleVersion()
        {
            string[] file = File.ReadAllLines(SurfaceFilePath()).Where(line => line.Length > 0).ToArray();
            List<Type> types = ConsoleTypes();
            var sharedTypes = new HashSet<string>(types.Select(type => type.FullName), StringComparer.Ordinal);

            string[] expected = types.SelectMany(type => ApiSurface.LinesOf(type, sharedTypes, false)).ToArray();
            string[] listed = file.Select(ApiSurface.Unmarked).ToArray();

            Assert.IsEmpty(expected.Except(listed), "lines missing from the surface file");
            Assert.IsEmpty(listed.Except(expected), "lines in the surface file that the console version does not have");
            Assert.AreEqual(listed.Length, listed.Distinct().Count(), "the surface file lists a line twice");
        }

        [Test]
        public void EveryLineOfAConsoleOnlyTypeIsConsoleOnly()
        {
            string[] file = File.ReadAllLines(SurfaceFilePath()).Where(line => line.Length > 0).ToArray();
            var consoleOnlyTypes = new HashSet<string>(
                file.Where(line => ApiSurface.IsConsoleOnly(line) && ApiSurface.Unmarked(line).StartsWith("type ", StringComparison.Ordinal)).Select(ApiSurface.TypeNameOf),
                StringComparer.Ordinal);

            Assert.IsEmpty(file.Where(line => !ApiSurface.IsConsoleOnly(line) && consoleOnlyTypes.Contains(ApiSurface.TypeNameOf(line))));
        }

        private static List<Type> ConsoleTypes()
        {
            var types = new List<Type>();
            foreach (string source in Directory.GetFiles(StandaloneFolderPath(), "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(source);
                Match namespaceMatch = NamespaceDeclaration.Match(text);
                foreach (Match declaration in PublicTypeDeclaration.Matches(text))
                {
                    string name = namespaceMatch.Groups[1].Value + "." + declaration.Groups[1].Value;
                    Type type = typeof(NetworkObject).Assembly.GetType(name);
                    Assert.IsNotNull(type, name);
                    types.Add(type);
                }
            }

            return types.OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();
        }

        private static string StandaloneFolderPath([CallerFilePath] string testFile = "") =>
            Path.Combine(Path.GetDirectoryName(testFile), "..", "..", "Standalone~");

        private static string SurfaceFilePath([CallerFilePath] string testFile = "") =>
            Path.Combine(Path.GetDirectoryName(testFile), "ServerApiSurface.txt");
    }
}
