using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    public static class NetworkPhysicsQueries
    {
        public static bool Raycast(this IPhysicsWorld world, Vector3 origin, Vector3 direction, float maxDistance, in QueryFilter filter, out NetworkRayHit hit)
        {
            bool found = world.Raycast(origin.ToNumerics(), direction.ToNumerics(), maxDistance, filter, out RayHit coreHit);
            hit = NetworkRayHit.From(coreHit);
            return found;
        }

        public static bool Raycast(this IPhysicsWorld world, Vector3 origin, Vector3 direction, float maxDistance, out NetworkRayHit hit) =>
            world.Raycast(origin, direction, maxDistance, QueryFilter.All, out hit);

        public static bool ShapeCast(this IPhysicsWorld world, in BodyShape shape, Vector3 position, Quaternion rotation, Vector3 direction, float maxDistance, in QueryFilter filter, out NetworkRayHit hit)
        {
            bool found = world.ShapeCast(shape, position.ToNumerics(), rotation.ToNumerics(), direction.ToNumerics(), maxDistance, filter, out RayHit coreHit);
            hit = NetworkRayHit.From(coreHit);
            return found;
        }

        public static int Overlap(this IPhysicsWorld world, in BodyShape shape, Vector3 position, Quaternion rotation, in QueryFilter filter, BodyHandle[] results) =>
            world.Overlap(shape, position.ToNumerics(), rotation.ToNumerics(), filter, results);

        public static int Overlap(this IPhysicsWorld world, Vector3 center, float radius, BodyHandle[] results) =>
            world.Overlap(BodyShape.Sphere(radius), center.ToNumerics(), System.Numerics.Quaternion.Identity, QueryFilter.All, results);

        public static bool Raycast(this IPhysicsWorld2D world, Vector2 origin, Vector2 direction, float maxDistance, in QueryFilter filter, out NetworkRayHit2D hit)
        {
            bool found = world.Raycast(origin.ToNumerics(), direction.ToNumerics(), maxDistance, filter, out RayHit2D coreHit);
            hit = NetworkRayHit2D.From(coreHit);
            return found;
        }

        public static bool Raycast(this IPhysicsWorld2D world, Vector2 origin, Vector2 direction, float maxDistance, out NetworkRayHit2D hit) =>
            world.Raycast(origin, direction, maxDistance, QueryFilter.All, out hit);

        public static bool ShapeCast(this IPhysicsWorld2D world, in BodyShape2D shape, Vector2 position, float rotation, Vector2 direction, float maxDistance, in QueryFilter filter, out NetworkRayHit2D hit)
        {
            bool found = world.ShapeCast(shape, position.ToNumerics(), rotation, direction.ToNumerics(), maxDistance, filter, out RayHit2D coreHit);
            hit = NetworkRayHit2D.From(coreHit);
            return found;
        }

        public static int Overlap(this IPhysicsWorld2D world, in BodyShape2D shape, Vector2 position, float rotation, in QueryFilter filter, BodyHandle[] results) =>
            world.Overlap(shape, position.ToNumerics(), rotation, filter, results);

        public static int Overlap(this IPhysicsWorld2D world, Vector2 center, float radius, BodyHandle[] results) =>
            world.Overlap(BodyShape2D.Circle(radius), center.ToNumerics(), 0f, QueryFilter.All, results);
    }
}
