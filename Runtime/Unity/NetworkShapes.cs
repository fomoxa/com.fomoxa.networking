using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    public static class NetworkShapes
    {
        public static BodyShape Box(Vector3 halfExtents) => BodyShape.Box(halfExtents.ToNumerics());

        public static BodyShape2D Box2D(Vector2 halfExtents) => BodyShape2D.Box(halfExtents.ToNumerics());
    }
}
