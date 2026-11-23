using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    [InitializeOnLoad]
    public sealed class FomoxaStateCheck : IPreprocessBuildWithReport
    {
        static FomoxaStateCheck()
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
            IReadOnlyList<Type> types = FomoxaStateScanner.TypesForThisEditor();
            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(types, out string scanError);
            if (states == null)
            {
                return new[] { scanError };
            }

            if (states.Count == 0)
            {
                return new string[0];
            }

            FomoxaSettings settings = FomoxaSettings.Find(out string settingsError);
            if (settings == null)
            {
                return new[] { settingsError ?? "the project declares [NetworkState], [NetworkInput] or [NetworkReconcile] fields but has no FomoxaSettings asset; create one with Assets > Create > Fomoxa > Settings" };
            }

            IReadOnlyList<string> errors = FomoxaGenerator.CheckStates(Directory.GetParent(Application.dataPath).FullName, settings.GeneratedFolder, states);
            return errors.Count > 0 ? errors : FomoxaStateScanner.CheckRegistered(types);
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
