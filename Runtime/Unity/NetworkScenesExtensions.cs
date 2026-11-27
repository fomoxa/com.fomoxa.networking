using System;
using Fomoxa.Networking;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    public static class NetworkScenesExtensions
    {
        public static bool TryGetScene(this NetworkScenes scenes, NetworkScene networkScene, out Scene scene)
        {
            if (scenes == null)
            {
                throw new ArgumentNullException(nameof(scenes));
            }

            if (scenes.Server.SceneHost is UnityServerSceneHost host)
            {
                return host.TryGetScene(networkScene, out scene);
            }

            scene = default;
            return false;
        }

        public static bool TryGetScene(this ClientScenes scenes, NetworkScene networkScene, out Scene scene)
        {
            if (scenes == null)
            {
                throw new ArgumentNullException(nameof(scenes));
            }

            if (scenes.Client.ConnectedLocally)
            {
                return scenes.Client.Server.Scenes.TryGetScene(networkScene, out scene);
            }

            if (scenes.Client.EntityBackend is UnityClientEntityBackend backend)
            {
                return backend.TryGetScene(networkScene, out scene);
            }

            scene = default;
            return false;
        }
    }
}
