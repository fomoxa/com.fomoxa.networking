#if UNITY_7000_0_OR_NEWER
using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.UnityLinker;

namespace Fomoxa.Unity.Editor
{
    public sealed class FomoxaLinkXmlBuild : IUnityLinkerProcessor
    {
        private const string LinkXml =
            "<linker>\n" +
            "  <assembly fullname=\"System.Security.Cryptography\">\n" +
            "    <type fullname=\"System.Security.Cryptography.ECDsa\">\n" +
            "      <method name=\"Create\" />\n" +
            "    </type>\n" +
            "  </assembly>\n" +
            "</linker>\n";

        public int callbackOrder => 0;

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            string path = Path.GetFullPath("Library/Fomoxa/link.xml");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, LinkXml);
            return path;
        }
    }
}
#endif
