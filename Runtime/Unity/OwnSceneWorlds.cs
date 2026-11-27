using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity
{
    internal sealed class OwnSceneWorlds
    {
        private readonly List<Scene> scenes = new List<Scene>();

        public int Count => scenes.Count;

        public void Add(Scene scene)
        {
            if (!scenes.Contains(scene))
            {
                scenes.Add(scene);
            }
        }

        public void Remove(Scene scene) => scenes.Remove(scene);

        public void StepFixed() => Step(SimulationMode.FixedUpdate, SimulationMode2D.FixedUpdate, Time.fixedDeltaTime);

        public void StepFrame() => Step(SimulationMode.Update, SimulationMode2D.Update, Time.deltaTime);

        internal void Step(SimulationMode mode, SimulationMode2D mode2D, float seconds)
        {
            bool steps3D = Physics.simulationMode == mode;
            bool steps2D = Physics2D.simulationMode == mode2D;
            if (!steps3D && !steps2D)
            {
                return;
            }

            for (int index = 0; index < scenes.Count; index++)
            {
                Scene scene = scenes[index];
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    continue;
                }

                if (steps3D)
                {
                    PhysicsScene physicsScene = scene.GetPhysicsScene();
                    if (physicsScene != Physics.defaultPhysicsScene && !PhysicsStepOwners.Worlds.Owns(physicsScene))
                    {
                        physicsScene.Simulate(seconds);
                    }
                }

                if (steps2D)
                {
                    PhysicsScene2D physicsScene2D = scene.GetPhysicsScene2D();
                    if (physicsScene2D != Physics2D.defaultPhysicsScene && !PhysicsStepOwners.Worlds2D.Owns(physicsScene2D))
                    {
                        physicsScene2D.Simulate(seconds);
                    }
                }
            }
        }
    }
}
