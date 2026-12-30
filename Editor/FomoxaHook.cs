using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    [InitializeOnLoad]
    public static class FomoxaHook
    {
        private static readonly List<string> compilerErrors = new List<string>();
        private static bool compilationFailed;

        static FomoxaHook()
        {
            CompilationPipeline.compilationStarted += context =>
            {
                compilationFailed = false;
                compilerErrors.Clear();
            };
            CompilationPipeline.assemblyCompilationFinished += OnAssemblyCompiled;
            CompilationPipeline.compilationFinished += OnCompilationFinished;
            EditorApplication.delayCall += RunAfterCompilation;
        }

        [MenuItem("Tools/Fomoxa/Generate")]
        public static void GenerateFromMenu()
        {
            FomoxaSettings settings = FomoxaSettings.Find(out string error);
            if (settings == null)
            {
                Debug.LogError("[Fomoxa] " + (error ?? "no FomoxaSettings asset; create one with Assets > Create > Fomoxa > Settings"));
                return;
            }

            Generate(settings);
        }

        private static void OnAssemblyCompiled(string assemblyPath, CompilerMessage[] messages)
        {
            foreach (CompilerMessage message in messages)
            {
                if (message.type == CompilerMessageType.Error)
                {
                    compilationFailed = true;
                    compilerErrors.Add(message.message);
                }
            }
        }

        private static void OnCompilationFinished(object context)
        {
            if (compilationFailed)
            {
                EditorApplication.delayCall += RunAfterCompilation;
            }
        }

        private static void RunAfterCompilation()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                return;
            }

            FomoxaSettings settings = FomoxaSettings.Find(out string error);
            if (error != null)
            {
                Debug.LogError("[Fomoxa] " + error);
            }

            if (settings != null)
            {
                Generate(settings);
            }
        }

        private static void Generate(FomoxaSettings settings)
        {
            IReadOnlyList<ChannelDeclaration> channels = FomoxaChannelScanner.Scan(
                FomoxaChannelScanner.TypesForThisEditor(settings.ModelsFolder),
                out string channelError);
            if (channels == null)
            {
                Debug.LogError("[Fomoxa] " + channelError);
                return;
            }

            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(FomoxaRpcScanner.MethodsForThisEditor(), out string rpcError);
            if (rpcs == null)
            {
                Debug.LogError("[Fomoxa] " + rpcError);
                return;
            }

            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(FomoxaStateScanner.TypesForThisEditor(), out string stateError);
            if (states == null)
            {
                Debug.LogError("[Fomoxa] " + stateError);
                return;
            }

            IReadOnlyList<MessageDeclaration> messages = FomoxaMessageScanner.Scan(
                FomoxaMessageScanner.MethodsForThisEditor(),
                rpcs.Select(rpc => rpc.Model).Concat(states.Select(state => state.Model)),
                out string messageError);
            if (messages == null)
            {
                Debug.LogError("[Fomoxa] " + messageError);
                return;
            }

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            DataDeclarations data = FomoxaDataScanner.Scan(projectRoot, settings.ModelsFolder, out string dataError);
            IReadOnlyList<System.Type> dataTypes = FomoxaDataScanner.TypesForThisEditor();
            bool assembliesAreOld = compilationFailed || EditorUtility.scriptCompilationFailed;
            if (data != null && !assembliesAreOld)
            {
                dataError = FomoxaDataScanner.FindOutsideModelsFolder(data, settings.ModelsFolder, dataTypes);
            }

            if (dataError != null)
            {
                Debug.LogError("[Fomoxa] " + dataError);
                return;
            }

            if (assembliesAreOld)
            {
                IReadOnlyList<string> removed = FomoxaDataScanner.Removed(data, dataTypes, TypeCache.GetTypesWithAttribute<NetworkAttribute>(), compilerErrors);
                rpcs = rpcs.Where(rpc => !FomoxaDataScanner.UsesAny(rpc.Fields, removed)).ToList();
                states = states.Where(state => !FomoxaDataScanner.UsesAny(state.Fields, removed)).ToList();
                messages = messages.Where(message => !FomoxaDataScanner.UsesAny(message.Fields, removed)).ToList();
            }

            FomoxaSourceResult sources = FomoxaSourceSteps.Prepare(
                new FomoxaCompilation(projectRoot, settings.GeneratedFolder, compilationFailed, compilerErrors.ToArray()));
            if (!sources.Succeeded)
            {
                Debug.LogError("[Fomoxa] " + sources.Error);
                return;
            }

            if (sources.Warnings != null)
            {
                Debug.LogWarning("[Fomoxa] " + sources.Warnings);
            }

            FomoxaGenerateResult result = FomoxaGenerator.Run(
                projectRoot,
                settings.ModelsFolder,
                settings.GeneratedFolder,
                FomoxacBinary.PathForThisEditor(),
                FomoxaSystemModels.SourcePathForThisEditor(),
                channels,
                rpcs,
                states,
                messages,
                data,
                sources.SourceFolders);

            if (!result.Succeeded)
            {
                Debug.LogError("[Fomoxa] " + result.Error);
                return;
            }

            if (result.Warnings != null)
            {
                Debug.LogWarning("[Fomoxa] " + result.Warnings);
            }

            AssetDatabase.Refresh();
            if (!FomoxaPrefabStep.OutputsExist())
            {
                FomoxaPrefabStep.RunAndLog();
            }

            if (!FomoxaSceneStep.OutputsExist())
            {
                FomoxaSceneStep.RunAndLog();
            }

            if (!result.Changed && !compilationFailed)
            {
                FomoxaStampStep.RefreshAndLog();
            }
        }
    }
}
