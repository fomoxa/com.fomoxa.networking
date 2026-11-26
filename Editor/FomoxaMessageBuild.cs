using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    public sealed class FomoxaMessageBuild : IPreprocessBuildWithReport
    {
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
            IReadOnlyList<RpcDeclaration> rpcs = FomoxaRpcScanner.Scan(FomoxaRpcScanner.MethodsForThisEditor(), out string rpcError);
            if (rpcs == null)
            {
                return new[] { rpcError };
            }

            IReadOnlyList<StateDeclaration> states = FomoxaStateScanner.Scan(FomoxaStateScanner.TypesForThisEditor(), out string stateError);
            if (states == null)
            {
                return new[] { stateError };
            }

            IReadOnlyList<MessageDeclaration> messages = FomoxaMessageScanner.Scan(
                FomoxaMessageScanner.MethodsForThisEditor(),
                rpcs.Select(rpc => rpc.Model).Concat(states.Select(state => state.Model)),
                out string scanError);
            if (messages == null)
            {
                return new[] { scanError };
            }

            if (messages.Count == 0)
            {
                return new string[0];
            }

            FomoxaSettings settings = FomoxaSettings.Find(out string settingsError);
            if (settings == null)
            {
                return new[] { settingsError ?? "the project declares [ServerMessage], [ClientMessage], [ServerAuthenticationMessage] or [ClientAuthenticationMessage] methods but has no FomoxaSettings asset; create one with Assets > Create > Fomoxa > Settings" };
            }

            return FomoxaGenerator.CheckMessages(Directory.GetParent(Application.dataPath).FullName, settings.GeneratedFolder, messages);
        }
    }
}
