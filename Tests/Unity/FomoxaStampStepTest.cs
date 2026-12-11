using System;
using System.IO;
using System.Linq;
using Fomoxa.Networking;
using Fomoxa.Unity.Editor;
using NUnit.Framework;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class FomoxaStampStepTest
    {
        [Test]
        public void TheStampIsOneAssemblyAttributeWithTheThreeValues()
        {
            Assert.AreEqual(
                FomoxaStampStep.Marker + "\n[assembly: global::Fomoxa.Networking.FomoxaStamp(\"0.8.0\", 0xB81959F8BF211323UL, 0x478549562C43F198UL)]\n",
                FomoxaStampStep.Render("0.8.0", 0xB81959F8BF211323, 0x478549562C43F198));
        }

        [Test]
        public void TheStampOfTheApplicationRegistryCarriesTheConstantsTheGeneratorComparesWith()
        {
            FomoxaRegistry registry = FomoxaSceneFileStep.ApplicationRegistry(out string error);
            Assert.IsNotNull(registry, error);
            FomoxaSettings settings = FomoxaSettings.Find(out string _);
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string namespaceName = FomoxaGenerator.NamespaceOf(Path.Combine(projectRoot, settings.GeneratedFolder.Trim().TrimEnd('/')));
            Type handshake = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType(namespaceName + ".Handshake", false))
                .Single(type => type != null);

            Assert.AreEqual(
                FomoxaStampStep.Render(
                    NetworkRuntime.Version,
                    (ulong)handshake.GetField("SceneFileNetFingerprint").GetRawConstantValue(),
                    (ulong)handshake.GetField("FomoxaSchemaFingerprint").GetRawConstantValue()),
                FomoxaStampStep.Render(registry));
        }
    }
}
