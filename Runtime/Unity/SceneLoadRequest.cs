using Fomoxa.Networking;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    public readonly struct SceneLoadRequest
    {
        public SceneLoadRequest(NetworkScene scene, uint sceneId, LocalPhysicsMode physics)
        {
            Scene = scene;
            SceneId = sceneId;
            Physics = physics;
        }

        public NetworkScene Scene { get; }

        public uint SceneId { get; }

        public LocalPhysicsMode Physics { get; }

        internal static SceneLoadRequest Of(NetworkScene scene, uint sceneId, ScenePhysics physics) =>
            new SceneLoadRequest(scene, sceneId, physics == ScenePhysics.Own ? LocalPhysicsMode.Physics3D | LocalPhysicsMode.Physics2D : LocalPhysicsMode.None);
    }
}
