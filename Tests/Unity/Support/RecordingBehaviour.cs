using System;
using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public sealed class RecordingBehaviour : NetworkBehaviour
    {
        public static readonly new List<string> Log = new List<string>();

        public static readonly List<NetworkManager> Managers = new List<NetworkManager>();

        public static string ThrowOn { get; set; }

        public static void Clear()
        {
            Log.Clear();
            Managers.Clear();
            ThrowOn = null;
        }

        public override void OnStartServer() => Record("StartServer");

        public override void OnStopServer() => Record("StopServer");

        public override void OnStartClient() => Record("StartClient");

        public override void OnStopClient() => Record("StopClient");

        public override void OnOwnerChangedServer(ulong previousOwnerId) => Record("OwnerChangedServer", " " + previousOwnerId);

        public override void OnOwnerChangedClient(ulong previousOwnerId) => Record("OwnerChangedClient", " " + previousOwnerId);

        public override void OnSceneChangedServer(NetworkScene previous, NetworkScene current) => Record("SceneChangedServer", $" {previous.Id} {current.Id}");

        public override void OnSceneChangedClient(NetworkScene previous, NetworkScene current) => Record("SceneChangedClient", $" {previous.Id} {current.Id}");

        protected override void OnHostVisibility(bool visible) => Record("HostVisibility", " " + visible);

        private void Record(string call, string detail = "")
        {
            Log.Add($"{NetworkObject.ObjectId} {call}{detail}");
            Managers.Add(NetworkManager);
            if (call == ThrowOn)
            {
                throw new InvalidOperationException($"{call} failed");
            }
        }
    }
}
