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

            IReadOnlyList<System.Type> types = FomoxaDataScanner.TypesForThisEditor();
            IReadOnlyList<DataDeclaration> data = FomoxaDataScanner.Scan(types, FomoxaDataScanner.ModelsForThisEditor(), out string error);
            error = error ?? FomoxaDataScanner.FindUnreachable(types, settings.GeneratedFolder);
            return error == null
                ? FomoxaDataModels.Check(Directory.GetParent(Application.dataPath).FullName, settings.GeneratedFolder, data)
                : new[] { error };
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
