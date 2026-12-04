using System;
using System.Reflection;
using Fomoxa.Networking;
using UnityEngine;

namespace Fomoxa.Unity.Editor
{
    public static class FomoxaOwnerAuthorityCheck
    {
        private const BindingFlags DeclaredFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        public static string Check(NetworkObject networkObject)
        {
            NetworkTransform owned = null;
            foreach (NetworkTransform candidate in networkObject.GetComponentsInChildren<NetworkTransform>(true))
            {
                if (candidate.OwnerAuthority && PrefabHash.IsOwnedBy(candidate, networkObject))
                {
                    owned = candidate;
                    break;
                }
            }

            if (owned == null)
            {
                return null;
            }

            foreach (NetworkBehaviour behaviour in networkObject.GetComponentsInChildren<NetworkBehaviour>(true))
            {
                if (behaviour != null && PrefabHash.IsOwnedBy(behaviour, networkObject) && Predicts(behaviour.GetType()))
                {
                    return $"the NetworkTransform on {PathOf(owned.transform, networkObject.transform)} lets the owner decide its transform, but {behaviour.GetType().FullName} predicts with [NetworkInput] or [NetworkReconcile]; turn off Owner Authority or move the prediction to another object";
                }
            }

            return null;
        }

        private static bool Predicts(Type type)
        {
            for (Type current = type; current != null && current != typeof(NetworkBehaviour); current = current.BaseType)
            {
                foreach (FieldInfo field in current.GetFields(DeclaredFields))
                {
                    if (field.IsDefined(typeof(NetworkInputAttribute), false) || field.IsDefined(typeof(NetworkReconcileAttribute), false))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static string PathOf(Transform node, Transform root)
        {
            string path = node.name;
            for (Transform current = node; current != root && current.parent != null; current = current.parent)
            {
                path = current.parent.name + "/" + path;
            }

            return path;
        }
    }
}
