using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Fomoxa.Networking;
using Fomoxa.Networking.Tests.Surface;
using NUnit.Framework;

namespace Fomoxa.Unity.Tests
{
    public sealed class ServerApiSurfaceTest
    {
        [Test]
        public void TheUnityVersionHasEveryLineOfTheConsoleSurfaceThatIsNotConsoleOnly()
        {
            string[] shared = File.ReadAllLines(SurfaceFilePath())
                .Where(line => line.Length > 0 && !ApiSurface.IsConsoleOnly(line))
                .ToArray();
            var sharedTypes = new HashSet<string>(
                shared.Where(line => line.StartsWith("type ", StringComparison.Ordinal)).Select(ApiSurface.TypeNameOf),
                StringComparer.Ordinal);
            var unityLines = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var missing = new List<string>();

            foreach (string line in shared)
            {
                string typeName = ApiSurface.TypeNameOf(line);
                if (!unityLines.TryGetValue(typeName, out HashSet<string> lines))
                {
                    Type type = typeof(NetworkObject).Assembly.GetType(typeName);
                    lines = type == null
                        ? new HashSet<string>(StringComparer.Ordinal)
                        : new HashSet<string>(ApiSurface.LinesOf(type, sharedTypes, true), StringComparer.Ordinal);
                    unityLines.Add(typeName, lines);
                }

                if (!lines.Contains(line))
                {
                    missing.Add(line);
                }
            }

            Assert.IsNotEmpty(sharedTypes);
            Assert.IsEmpty(missing, "lines of the console surface that the Unity version does not have:\n" + string.Join("\n", missing));
        }

        private static string SurfaceFilePath() =>
            Path.Combine(UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(NetworkObject).Assembly).resolvedPath, "Tests", "Standalone~", "ServerApiSurface.txt");
    }
}
