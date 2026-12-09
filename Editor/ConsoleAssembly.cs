using System;

namespace Fomoxa.Unity.Editor
{
    [Serializable]
    internal sealed class ConsoleAssembly
    {
        public string name;
        public string languageVersion;
        public bool allowUnsafe;
        public string[] defines;
        public string[] sources;
        public string[] references;
        public string[] precompiled;
    }

    [Serializable]
    internal sealed class ConsoleDefineInputs
    {
        public string unityVersion;
        public string serverDefines;
        public string packagesLock;

        public bool SameAs(ConsoleDefineInputs other) =>
            other != null && unityVersion == other.unityVersion && serverDefines == other.serverDefines && packagesLock == other.packagesLock;
    }

    [Serializable]
    internal sealed class ConsoleSnapshot
    {
        public ConsoleDefineInputs inputs;
        public ConsoleAssembly[] assemblies;
    }

    internal readonly struct ConsolePackage
    {
        public ConsolePackage(string name, string commandLineProperty, string folderProperty, string resolvedPath)
        {
            Name = name;
            CommandLineProperty = commandLineProperty;
            FolderProperty = folderProperty;
            ResolvedPath = resolvedPath;
        }

        public string Name { get; }

        public string CommandLineProperty { get; }

        public string FolderProperty { get; }

        public string ResolvedPath { get; }
    }
}
