using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    public readonly struct NetworkRayHit
    {
        public NetworkRayHit(BodyHandle body, int colliderIndex, Vector3 point, Vector3 normal, float distance)
        {
            Body = body;
            ColliderIndex = colliderIndex;
            Point = point;
            Normal = normal;
            Distance = distance;
        }

        public BodyHandle Body { get; }

        public int ColliderIndex { get; }

        public Vector3 Point { get; }

        public Vector3 Normal { get; }

        public float Distance { get; }

        internal static NetworkRayHit From(in RayHit hit) => new NetworkRayHit(hit.Body, hit.ColliderIndex, hit.Point.ToUnity(), hit.Normal.ToUnity(), hit.Distance);
    }

    public readonly struct NetworkRayHit2D
    {
        public NetworkRayHit2D(BodyHandle body, int colliderIndex, Vector2 point, Vector2 normal, float distance)
        {
            Body = body;
            ColliderIndex = colliderIndex;
            Point = point;
            Normal = normal;
            Distance = distance;
        }

        public BodyHandle Body { get; }

        public int ColliderIndex { get; }

        public Vector2 Point { get; }

        public Vector2 Normal { get; }

        public float Distance { get; }

        internal static NetworkRayHit2D From(in RayHit2D hit) => new NetworkRayHit2D(hit.Body, hit.ColliderIndex, hit.Point.ToUnity(), hit.Normal.ToUnity(), hit.Distance);
    }
}
