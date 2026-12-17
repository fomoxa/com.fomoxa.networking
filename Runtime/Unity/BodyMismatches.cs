using System;
using System.Collections.Generic;
using System.Globalization;
using Fomoxa.Networking;
using Fomoxa.Networking.Simulation;
using UnityEngine;

namespace Fomoxa.Unity
{
    internal sealed class BodyMismatches
    {
        private const float RelativeTolerance = 1e-5f;
        private const string Present = "body";
        private const string Absent = "none";

        private readonly List<string> lines = new List<string>();

        public IReadOnlyList<string> Lines => lines;

        public void Compare2D(GameObject prefab, BodyDesc2D? expected) => Body2D("Body2D", prefab, expected);

        public void Compare(GameObject prefab, BodyDesc? expected) => Body("Body", prefab, expected);

        public void CompareChildren2D(GameObject prefab, IReadOnlyList<BodyDesc2D> expected)
        {
            var found = new List<Rigidbody2D>();
            NetworkObject owner = prefab.GetComponentInParent<NetworkObject>(true);
            foreach (Rigidbody2D rigidbody in prefab.GetComponentsInChildren<Rigidbody2D>(true))
            {
                if (rigidbody.gameObject != prefab && rigidbody.simulated && ActiveInTree(rigidbody.transform, prefab.transform) && rigidbody.GetComponentInParent<NetworkObject>(true) == owner)
                {
                    found.Add(rigidbody);
                }
            }

            Value("ChildBodies2D.Count", found.Count, expected.Count);
            Transform space = prefab.transform;
            for (int index = 0; index < Math.Min(found.Count, expected.Count); index++)
            {
                Transform child = found[index].transform;
                string path = $"ChildBodies2D[{index}] ({child.name})";
                Vector3 local = UnityEngine.Quaternion.Inverse(space.rotation) * (child.position - space.position);
                Vector2(path + ".Position", new System.Numerics.Vector2(local.x, local.y), expected[index].Position);
                Number(path + ".Rotation", Mathf.DeltaAngle(space.eulerAngles.z, child.eulerAngles.z) * Mathf.Deg2Rad, expected[index].Rotation);
                Body2D(path, child.gameObject, expected[index]);
            }
        }

        public void CompareChildren(GameObject prefab, IReadOnlyList<BodyDesc> expected)
        {
            var found = new List<Rigidbody>();
            NetworkObject owner = prefab.GetComponentInParent<NetworkObject>(true);
            foreach (Rigidbody rigidbody in prefab.GetComponentsInChildren<Rigidbody>(true))
            {
                if (rigidbody.gameObject != prefab && ActiveInTree(rigidbody.transform, prefab.transform) && rigidbody.GetComponentInParent<NetworkObject>(true) == owner)
                {
                    found.Add(rigidbody);
                }
            }

            Value("ChildBodies.Count", found.Count, expected.Count);
            Transform space = prefab.transform;
            UnityEngine.Quaternion inverse = UnityEngine.Quaternion.Inverse(space.rotation);
            for (int index = 0; index < Math.Min(found.Count, expected.Count); index++)
            {
                Transform child = found[index].transform;
                string path = $"ChildBodies[{index}] ({child.name})";
                Vector3(path + ".Position", (inverse * (child.position - space.position)).ToNumerics(), expected[index].Position);
                Quaternion(path + ".Rotation", (inverse * child.rotation).ToNumerics(), expected[index].Rotation);
                Body(path, child.gameObject, expected[index]);
            }
        }

        private void Body2D(string path, GameObject source, BodyDesc2D? expected)
        {
            bool described;
            BodyDesc2D actual;
            try
            {
                described = BodyDescriptions.TryDescribe2D(source, out actual);
            }
            catch (NotSupportedException exception)
            {
                lines.Add($"{path}: {exception.Message}");
                return;
            }

            if (!Presence(path, described, expected.HasValue))
            {
                return;
            }

            BodyDesc2D description = expected.Value;
            Value(path + ".Kind", actual.Kind, description.Kind);
            Number(path + ".Mass", actual.Mass, description.Mass);
            BodyMotion2D motion = actual.Motion;
            BodyMotion2D expectedMotion = description.Motion;
            Value(path + ".Motion.Locks", motion.Locks, expectedMotion.Locks);
            Number(path + ".Motion.GravityScale", motion.GravityScale, expectedMotion.GravityScale);
            Number(path + ".Motion.LinearDamping", motion.LinearDamping, expectedMotion.LinearDamping);
            Number(path + ".Motion.AngularDamping", motion.AngularDamping, expectedMotion.AngularDamping);
            Value(path + ".Motion.ContinuousCollision", motion.ContinuousCollision, expectedMotion.ContinuousCollision);
            Value(path + ".Colliders.Count", actual.Colliders.Count, description.Colliders.Count);
            int shared = Math.Min(actual.Colliders.Count, description.Colliders.Count);
            for (int index = 0; index < shared; index++)
            {
                Collider2D($"{path}.Colliders[{index}]", actual.Colliders[index], description.Colliders[index]);
            }
        }

        private void Body(string path, GameObject source, BodyDesc? expected)
        {
            bool described;
            BodyDesc actual;
            try
            {
                described = BodyDescriptions.TryDescribe(source, out actual);
            }
            catch (NotSupportedException exception)
            {
                lines.Add($"{path}: {exception.Message}");
                return;
            }

            if (!Presence(path, described, expected.HasValue))
            {
                return;
            }

            BodyDesc description = expected.Value;
            Value(path + ".Kind", actual.Kind, description.Kind);
            Number(path + ".Mass", actual.Mass, description.Mass);
            BodyMotion motion = actual.Motion;
            BodyMotion expectedMotion = description.Motion;
            Value(path + ".Motion.Locks", motion.Locks, expectedMotion.Locks);
            Value(path + ".Motion.UseGravity", motion.UseGravity, expectedMotion.UseGravity);
            Number(path + ".Motion.LinearDamping", motion.LinearDamping, expectedMotion.LinearDamping);
            Number(path + ".Motion.AngularDamping", motion.AngularDamping, expectedMotion.AngularDamping);
            Value(path + ".Motion.ContinuousCollision", motion.ContinuousCollision, expectedMotion.ContinuousCollision);
            Value(path + ".Colliders.Count", actual.Colliders.Count, description.Colliders.Count);
            int shared = Math.Min(actual.Colliders.Count, description.Colliders.Count);
            for (int index = 0; index < shared; index++)
            {
                Collider3D($"{path}.Colliders[{index}]", actual.Colliders[index], description.Colliders[index]);
            }
        }

        private static bool ActiveInTree(Transform node, Transform root)
        {
            for (Transform current = node; current != root; current = current.parent)
            {
                if (!current.gameObject.activeSelf)
                {
                    return false;
                }
            }

            return true;
        }

        private bool Presence(string path, bool described, bool expected)
        {
            if (described != expected)
            {
                lines.Add(Line(path, described ? Present : Absent, expected ? Present : Absent));
            }

            return described && expected;
        }

        private void Collider2D(string path, in ColliderDesc2D actual, in ColliderDesc2D expected)
        {
            Shape2D(path + ".Shape", actual.Shape, expected.Shape);
            Vector2(path + ".Position", actual.Position, expected.Position);
            Number(path + ".Rotation", actual.Rotation, expected.Rotation);
            Material(path + ".Material", actual.Material, expected.Material);
            Value(path + ".Layer", actual.Layer, expected.Layer);
            Value(path + ".IsTrigger", actual.IsTrigger, expected.IsTrigger);
        }

        private void Collider3D(string path, in ColliderDesc actual, in ColliderDesc expected)
        {
            Shape3D(path + ".Shape", actual.Shape, expected.Shape);
            Vector3(path + ".Position", actual.Position, expected.Position);
            Quaternion(path + ".Rotation", actual.Rotation, expected.Rotation);
            Material(path + ".Material", actual.Material, expected.Material);
            Value(path + ".Layer", actual.Layer, expected.Layer);
            Value(path + ".IsTrigger", actual.IsTrigger, expected.IsTrigger);
        }

        private void Shape2D(string path, in BodyShape2D actual, in BodyShape2D expected)
        {
            if (!Value(path + ".Kind", actual.Kind, expected.Kind))
            {
                return;
            }

            Vector2(path + ".HalfExtents", actual.HalfExtents, expected.HalfExtents);
            Number(path + ".Radius", actual.Radius, expected.Radius);
            Number(path + ".HalfHeight", actual.HalfHeight, expected.HalfHeight);
            if (Value(path + ".Points.Count", actual.Points.Count, expected.Points.Count))
            {
                for (int index = 0; index < actual.Points.Count; index++)
                {
                    Vector2($"{path}.Points[{index}]", actual.Points[index], expected.Points[index]);
                }
            }
        }

        private void Shape3D(string path, in BodyShape actual, in BodyShape expected)
        {
            if (!Value(path + ".Kind", actual.Kind, expected.Kind))
            {
                return;
            }

            Vector3(path + ".HalfExtents", actual.HalfExtents, expected.HalfExtents);
            Number(path + ".Radius", actual.Radius, expected.Radius);
            Number(path + ".HalfHeight", actual.HalfHeight, expected.HalfHeight);
            if (Value(path + ".Points.Count", actual.Points.Count, expected.Points.Count))
            {
                for (int index = 0; index < actual.Points.Count; index++)
                {
                    Vector3($"{path}.Points[{index}]", actual.Points[index], expected.Points[index]);
                }
            }

            if (Value(path + ".Triangles.Count", actual.Triangles.Count, expected.Triangles.Count))
            {
                for (int index = 0; index < actual.Triangles.Count; index++)
                {
                    Value($"{path}.Triangles[{index}]", actual.Triangles[index], expected.Triangles[index]);
                }
            }
        }

        private void Material(string path, in ColliderMaterial actual, in ColliderMaterial expected)
        {
            Number(path + ".Friction", actual.Friction, expected.Friction);
            Number(path + ".Restitution", actual.Restitution, expected.Restitution);
            Value(path + ".FrictionCombine", actual.FrictionCombine, expected.FrictionCombine);
            Value(path + ".RestitutionCombine", actual.RestitutionCombine, expected.RestitutionCombine);
        }

        private bool Value<T>(string path, T actual, T expected)
        {
            if (EqualityComparer<T>.Default.Equals(actual, expected))
            {
                return true;
            }

            lines.Add(Line(path, Format(actual), Format(expected)));
            return false;
        }

        private void Number(string path, float actual, float expected)
        {
            if (!Close(actual, expected))
            {
                lines.Add(Line(path, Format(actual), Format(expected)));
            }
        }

        private void Vector2(string path, System.Numerics.Vector2 actual, System.Numerics.Vector2 expected)
        {
            if (!Close(actual.X, expected.X) || !Close(actual.Y, expected.Y))
            {
                lines.Add(Line(path, $"<{Format(actual.X)}, {Format(actual.Y)}>", $"<{Format(expected.X)}, {Format(expected.Y)}>"));
            }
        }

        private void Vector3(string path, System.Numerics.Vector3 actual, System.Numerics.Vector3 expected)
        {
            if (!Close(actual.X, expected.X) || !Close(actual.Y, expected.Y) || !Close(actual.Z, expected.Z))
            {
                lines.Add(Line(path, $"<{Format(actual.X)}, {Format(actual.Y)}, {Format(actual.Z)}>", $"<{Format(expected.X)}, {Format(expected.Y)}, {Format(expected.Z)}>"));
            }
        }

        private void Quaternion(string path, System.Numerics.Quaternion actual, System.Numerics.Quaternion expected)
        {
            if (!Close(actual.X, expected.X) || !Close(actual.Y, expected.Y) || !Close(actual.Z, expected.Z) || !Close(actual.W, expected.W))
            {
                lines.Add(Line(path, $"<{Format(actual.X)}, {Format(actual.Y)}, {Format(actual.Z)}, {Format(actual.W)}>", $"<{Format(expected.X)}, {Format(expected.Y)}, {Format(expected.Z)}, {Format(expected.W)}>"));
            }
        }

        private static bool Close(float actual, float expected) =>
            Math.Abs(actual - expected) <= RelativeTolerance * Math.Max(1f, Math.Max(Math.Abs(actual), Math.Abs(expected)));

        private static string Line(string path, string prefab, string description) => $"{path}: prefab {prefab}, description {description}";

        private static string Format(float value) => value.ToString("R", CultureInfo.InvariantCulture);

        private static string Format<T>(T value) => Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
