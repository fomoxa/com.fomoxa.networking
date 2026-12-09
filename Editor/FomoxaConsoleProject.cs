using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    [InitializeOnLoad]
    public static class FomoxaConsoleProject
    {
        public const string SnapshotFile = "fomoxa-console.json";
        public const string NetworkingPackage = "com.fomoxa.networking";
        public const string RapierPackage = "com.fomoxa.networking.rapier";

        private static bool updateScheduled;

        static FomoxaConsoleProject()
        {
            if (!Application.isBatchMode)
            {
                ScheduleUpdate();
            }
        }

        [MenuItem("Tools/Fomoxa/Generate Console Project")]
        public static void GenerateFromMenu() => Report(Generate(refreshDefines: true));

        public static void GenerateFromCommandLine()
        {
            IReadOnlyList<string> errors = Generate(refreshDefines: true);
            Report(errors);
            EditorApplication.Exit(errors.Count == 0 ? 0 : 1);
        }

        public static void ScheduleUpdate()
        {
            if (updateScheduled || Application.isBatchMode)
            {
                return;
            }

            updateScheduled = true;
            EditorApplication.delayCall += () =>
            {
                updateScheduled = false;
                Report(UpdateIfGenerated());
            };
        }

        public static IReadOnlyList<string> UpdateIfGenerated()
        {
            FomoxaSettings settings = FomoxaSettings.Find(out _);
            if (settings == null || settings.ConsoleAssemblies.Count == 0 || string.IsNullOrWhiteSpace(settings.ConsoleProjectFolder))
            {
                return new string[0];
            }

            string folder = Path.Combine(ProjectRoot, settings.ConsoleProjectFolder);
            return File.Exists(Path.Combine(folder, SnapshotFile)) ? Generate(settings, refreshDefines: false) : new string[0];
        }

        public static IReadOnlyList<string> Generate(bool refreshDefines)
        {
            FomoxaSettings settings = FomoxaSettings.Find(out string error);
            if (settings == null)
            {
                return new[] { error ?? "no FomoxaSettings asset; create one with Assets > Create > Fomoxa > Settings" };
            }

            return Generate(settings, refreshDefines);
        }

        public static IReadOnlyList<string> Generate(FomoxaSettings settings, bool refreshDefines)
        {
            var errors = new List<string>();
            string folderSetting = (settings.ConsoleProjectFolder ?? "").Trim().Replace('\\', '/').TrimEnd('/');
            if (!ValidFolder(folderSetting))
            {
                errors.Add("the console project folder '" + folderSetting + "' must be a relative path outside Assets and Packages, without '..'");
                return errors;
            }

            if (settings.ConsoleAssemblies.Count == 0)
            {
                errors.Add("FomoxaSettings lists no console assemblies");
                return errors;
            }

            string projectRoot = ProjectRoot;
            string folder = Path.Combine(projectRoot, folderSetting);
            string snapshotPath = Path.Combine(folder, SnapshotFile);
            ConsoleSnapshot snapshot = File.Exists(snapshotPath) ? JsonUtility.FromJson<ConsoleSnapshot>(File.ReadAllText(snapshotPath)) : null;
            ConsoleDefineInputs inputs = CurrentInputs(projectRoot);
            if (refreshDefines || snapshot == null || !inputs.SameAs(snapshot.inputs))
            {
                Debug.Log("[Fomoxa] reading the Linux Dedicated Server assemblies for the console project");
                ConsoleAssembly[] assemblies = ConsoleServerAssemblies.Read(projectRoot, errors);
                if (assemblies == null)
                {
                    return errors;
                }

                snapshot = new ConsoleSnapshot { inputs = inputs, assemblies = assemblies };
            }

            List<ConsolePackage> packages = Packages(projectRoot, errors);
            if (errors.Count > 0)
            {
                return errors;
            }

            var input = new ConsoleProjectInput
            {
                ProjectName = ProjectName(),
                FolderToProjectRoot = string.Concat(Enumerable.Repeat("../", folderSetting.Split('/').Length)),
                ServerAssemblies = snapshot.assemblies,
                ActiveSources = ConsoleServerAssemblies.ActiveSources(projectRoot),
                MarkedAssemblies = settings.ConsoleAssemblies,
                Excludes = settings.ConsoleExcludes,
                Packages = packages,
            };
            string project = ConsoleProjectWriter.Write(input, errors);
            if (project == null)
            {
                return errors;
            }

            bool projectChanged = FomoxaSceneFileStep.WriteIfChanged(Path.Combine(folder, input.ProjectName + ".csproj"), Encoding.UTF8.GetBytes(project));
            bool snapshotChanged = FomoxaSceneFileStep.WriteIfChanged(snapshotPath, Encoding.UTF8.GetBytes(JsonUtility.ToJson(snapshot, true) + "\n"));
            if (projectChanged || snapshotChanged)
            {
                Debug.Log("[Fomoxa] console project updated: " + folderSetting + "/" + input.ProjectName + ".csproj");
            }

            return errors;
        }

        internal static ConsoleDefineInputs CurrentInputs(string projectRoot)
        {
            string lockPath = Path.Combine(projectRoot, "Packages", "packages-lock.json");
            return new ConsoleDefineInputs
            {
                unityVersion = Application.unityVersion,
                serverDefines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Server),
                packagesLock = File.Exists(lockPath) ? Hash(File.ReadAllBytes(lockPath)) : "",
            };
        }

        internal static bool ValidFolder(string folder) =>
            folder.Length > 0 &&
            !Path.IsPathRooted(folder) &&
            !folder.Split('/').Any(part => part == ".." || part == "." || part.Length == 0) &&
            !folder.Equals("Assets", StringComparison.OrdinalIgnoreCase) && !folder.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase) &&
            !folder.Equals("Packages", StringComparison.OrdinalIgnoreCase) && !folder.StartsWith("Packages/", StringComparison.OrdinalIgnoreCase);

        private static List<ConsolePackage> Packages(string projectRoot, List<string> errors)
        {
            var packages = new List<ConsolePackage>();
            foreach ((string name, string commandLineProperty, string folderProperty) in new[] { (NetworkingPackage, "Core", "FomoxaNetworking"), (RapierPackage, "Rapier", "FomoxaRapier") })
            {
                var package = UnityEditor.PackageManager.PackageInfo.FindForPackageName(name);
                if (package == null)
                {
                    errors.Add("the console server needs the package " + name + "; add it to the project");
                    continue;
                }

                packages.Add(new ConsolePackage(name, commandLineProperty, folderProperty, ConsoleServerAssemblies.Relative(projectRoot, package.resolvedPath)));
            }

            return packages;
        }

        private static string ProjectName()
        {
            var name = new StringBuilder();
            foreach (char character in PlayerSettings.productName)
            {
                if (char.IsLetterOrDigit(character) || character == '.' || character == '_')
                {
                    name.Append(character);
                }
            }

            return (name.Length == 0 ? "Game" : name.ToString()) + ".Server";
        }

        private static string Hash(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return string.Concat(sha.ComputeHash(bytes).Select(value => value.ToString("x2")));
            }
        }

        private static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        private static void Report(IReadOnlyList<string> errors)
        {
            foreach (string error in errors)
            {
                Debug.LogError("[Fomoxa] " + error);
            }
        }
    }
}
