using System;
using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Fomoxa.Networking.Parity
{
    public sealed class ParityPlayModeTest
    {
        public const string UpdateArgument = "-fomoxaParityUpdate";

        public static Type[] Scenarios => ParityScenarios.All;

        [UnityTest]
        public IEnumerator UnityMatchesTheRecording([ValueSource(nameof(Scenarios))] Type scenarioType)
        {
            var host = new GameObject(scenarioType.Name);
            var scenario = (IParityScenario)host.AddComponent(scenarioType);
            var log = new ParityLog();
            for (int tick = 0; tick < scenario.TickCount; tick++)
            {
                yield return new WaitForFixedUpdate();
                log.Tick = tick;
                scenario.RunTick(log);
            }

            Object.Destroy(host);
            string path = RecordingPath(scenarioType);
            if (Environment.GetCommandLineArgs().Contains(UpdateArgument))
            {
                File.WriteAllText(path, log.Text);
                yield break;
            }

            Assert.That(File.Exists(path), Is.True, "no recording at " + path + "; run Tools/unity-windows-check.sh with PARITY_UPDATE=1");
            string difference = ParityText.Difference(File.ReadAllText(path), log.Text);
            Assert.That(difference, Is.Null, difference);
        }

        private static string RecordingPath(Type scenarioType)
        {
#if UNITY_EDITOR
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssembly(typeof(ParityPlayModeTest).Assembly);
            return Path.Combine(package.resolvedPath, "Tests", "Parity", "Expected~", scenarioType.Name + ".txt");
#else
            return Path.Combine(Application.persistentDataPath, scenarioType.Name + ".txt");
#endif
        }
    }
}
