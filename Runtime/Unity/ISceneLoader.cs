using System;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    public interface ISceneLoader
    {
        void Load(SceneLoadRequest request, Action<float> progress, Action<Scene> loaded, Action<Exception> failed);

        void Unload(Scene scene, Action unloaded);
    }
}
