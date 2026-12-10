using Fomoxa.Networking;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Fomoxa.Unity
{
    internal static class PrefabHash
    {
        public const int MaxBehaviours = 256;

        private const uint OffsetBasis = 2166136261;
        private const uint Prime = 16777619;

        public static uint Fnv1a(string text)
        {
            uint hash = OffsetBasis;
            foreach (byte value in Encoding.UTF8.GetBytes(text))
            {
                hash = unchecked((hash ^ value) * Prime);
            }

            return hash;
        }

        public static bool TryDescribe(NetworkObject prefab, out uint fingerprint, out string error)
        {
            fingerprint = 0;
            if (prefab.transform.parent != null)
            {
                error = "the NetworkObject is not on the root of the prefab";
                return false;
            }

            var lines = new List<string>();
            foreach (NetworkObject networkObject in prefab.GetComponentsInChildren<NetworkObject>(true))
            {
                int depth = DepthBelow(networkObject, prefab);
                if (depth > 0)
                {
                    lines.Add("#" + depth);
                }

                if (!TryAddOwnTypes(networkObject, lines, out error))
                {
                    return false;
                }
            }

            fingerprint = Fnv1a(string.Join("\n", lines));
            error = null;
            return true;
        }

        public static bool TryDescribeSceneObject(NetworkObject sceneObject, out uint fingerprint, out string error)
        {
            fingerprint = 0;
            var lines = new List<string>();
            if (!TryAddOwnTypes(sceneObject, lines, out error))
            {
                return false;
            }

            fingerprint = Fnv1a(string.Join("\n", lines));
            return true;
        }

        internal static bool IsOwnedBy(Component component, NetworkObject networkObject) =>
            component.GetComponentInParent<NetworkObject>(true) == networkObject;

        private static bool TryAddOwnTypes(NetworkObject networkObject, List<string> lines, out string error)
        {
            int count = 0;
            foreach (NetworkBehaviour behaviour in networkObject.GetComponentsInChildren<NetworkBehaviour>(true))
            {
                if (!IsOwnedBy(behaviour, networkObject))
                {
                    continue;
                }

                lines.Add(behaviour.GetType().FullName);
                count++;
            }

            if (count > MaxBehaviours)
            {
                error = $"{count} NetworkBehaviours on {networkObject.name} exceed the limit of {MaxBehaviours}";
                return false;
            }

            error = null;
            return true;
        }

        private static int DepthBelow(NetworkObject networkObject, NetworkObject root)
        {
            int depth = 0;
            for (Transform current = networkObject.transform; current != root.transform; current = current.parent)
            {
                if (current.parent != null && current.parent.GetComponent<NetworkObject>() != null)
                {
                    depth++;
                }
            }

            return depth;
        }
    }
}
