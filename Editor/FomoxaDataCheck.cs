using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    [InitializeOnLoad]
    public sealed class FomoxaDataCheck : IPreprocessBuildWithReport
    {
        static FomoxaDataCheck()
        {
            EditorApplication.playModeStateChanged += BlockPlayWhenOutOfDate;
        }

        public int callbackOrder => 0;

        public void OnPreprocessBuild(BuildReport report)
        {
            IReadOnlyList<string> errors = RunForProject();
            if (errors.Count > 0)
            {
                throw new BuildFailedException("[Fomoxa] " + string.Join("\n", errors));
            }
        }

        public static IReadOnlyList<string> RunForProject()
        {
            FomoxaSettings settings = FomoxaSettings.Find(out string settingsError);
            if (settings == null)
            {
                return FomoxaDataScanner.TypesForThisEditor().Count == 0
                    ? new string[0]
                    : new[] { settingsError ?? "the project declares [NetworkData] classes but has no FomoxaSettings asset; create one with Assets > Create > Fomoxa > Settings" };
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            DataDeclarations data = FomoxaDataScanner.Scan(projectRoot, settings.ModelsFolder, out string scanError);
            if (data == null)
            {
                return new[] { scanError };
            }

            string outside = FomoxaDataScanner.FindOutsideModelsFolder(data, settings.ModelsFolder, FomoxaDataScanner.TypesForThisEditor());
            return outside == null ? FomoxaDataModels.Check(projectRoot, settings.GeneratedFolder, data) : new[] { outside };
        }

        private static void BlockPlayWhenOutOfDate(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.ExitingEditMode)
            {
                return;
            }

            IReadOnlyList<string> errors = RunForProject();
            if (errors.Count > 0)
            {
                Debug.LogError("[Fomoxa] " + string.Join("\n", errors));
                EditorApplication.isPlaying = false;
            }
        }
    }
}
