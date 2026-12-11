using System;

namespace Fomoxa.Networking
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false, Inherited = false)]
    public sealed class FomoxaStampAttribute : Attribute
    {
        public FomoxaStampAttribute(string coreVersion, ulong sceneFileFingerprint, ulong schemaFingerprint)
        {
            CoreVersion = coreVersion;
            SceneFileFingerprint = sceneFileFingerprint;
            SchemaFingerprint = schemaFingerprint;
        }

        public string CoreVersion { get; }

        public ulong SceneFileFingerprint { get; }

        public ulong SchemaFingerprint { get; }
    }
}
