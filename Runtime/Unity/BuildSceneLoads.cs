using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.PlayerLoop;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    internal static class BuildSceneLoads
    {
        private static readonly List<PendingLoad> pending = new List<PendingLoad>();
        private static PlayerLoopSystem.UpdateFunction poll;

        internal static int Pending => pending.Count;

        public static void Start(string path, LocalPhysicsMode physics, Action<float> progress, Action<Scene> loaded, Action<Exception> failed)
        {
            AsyncOperation operation;
            try
            {
                operation = SceneManager.LoadSceneAsync(path, new LoadSceneParameters(LoadSceneMode.Additive, physics));
            }
            catch (Exception exception)
            {
                failed(exception);
                return;
            }

            if (operation == null)
            {
                failed(new InvalidOperationException($"scene {path} could not be loaded; it is not in the build"));
                return;
            }

            var load = new PendingLoad(path, operation, progress);
            if (pending.Count == 0)
            {
                SceneManager.sceneLoaded += Claim;
                poll = Poll;
                NetworkPlayerLoop.InsertLast(typeof(Update), poll);
            }

            pending.Add(load);
            operation.completed += _ => Finish(load, loaded, failed);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset()
        {
            if (pending.Count > 0)
            {
                Stop();
            }

            pending.Clear();
        }

        private static void Claim(Scene scene, LoadSceneMode mode)
        {
            foreach (PendingLoad load in pending)
            {
                if (!load.Claimed && string.Equals(load.Path, scene.path, StringComparison.Ordinal))
                {
                    load.Claim(scene);
                    return;
                }
            }
        }

        private static void Poll()
        {
            for (int index = 0; index < pending.Count; index++)
            {
                pending[index].Report();
            }
        }

        private static void Finish(PendingLoad load, Action<Scene> loaded, Action<Exception> failed)
        {
            if (!pending.Remove(load))
            {
                return;
            }

            if (pending.Count == 0)
            {
                Stop();
            }

            if (load.Claimed && load.Scene.IsValid() && load.Scene.isLoaded)
            {
                load.Progress(1f);
                loaded(load.Scene);
            }
            else
            {
                failed(new InvalidOperationException($"scene {load.Path} was not found after loading"));
            }
        }

        private static void Stop()
        {
            SceneManager.sceneLoaded -= Claim;
            if (poll != null)
            {
                NetworkPlayerLoop.Remove(poll);
                poll = null;
            }
        }

        private sealed class PendingLoad
        {
            private readonly AsyncOperation operation;
            private float reported = -1f;

            public PendingLoad(string path, AsyncOperation operation, Action<float> progress)
            {
                Path = path;
                this.operation = operation;
                Progress = progress;
            }

            public string Path { get; }

            public Action<float> Progress { get; }

            public bool Claimed { get; private set; }

            public Scene Scene { get; private set; }

            public void Claim(Scene scene)
            {
                Scene = scene;
                Claimed = true;
            }

            public void Report()
            {
                float progress = operation.progress;
                if (progress != reported)
                {
                    reported = progress;
                    Progress(progress);
                }
            }
        }
    }
}
