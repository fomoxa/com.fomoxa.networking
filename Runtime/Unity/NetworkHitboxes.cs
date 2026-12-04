using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using UnityEngine;

namespace Fomoxa.Unity
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NetworkObject))]
    [Icon(FomoxaIcon.Path)]
    public sealed class NetworkHitboxes : MonoBehaviour
    {
        [SerializeField] private Transform[] hitboxes = Array.Empty<Transform>();

        private readonly List<TransformRewindTarget> targets = new List<TransformRewindTarget>();

        public IReadOnlyList<Transform> Hitboxes
        {
            get => hitboxes;
            set
            {
                hitboxes = value == null ? Array.Empty<Transform>() : new List<Transform>(value).ToArray();
                targets.Clear();
            }
        }

        internal void CollectTargets(List<IRewindTarget> into)
        {
            if (targets.Count != hitboxes.Length)
            {
                targets.Clear();
                foreach (Transform hitbox in hitboxes)
                {
                    targets.Add(new TransformRewindTarget(hitbox));
                }
            }

            foreach (TransformRewindTarget target in targets)
            {
                if (target.Transform != null)
                {
                    into.Add(target);
                }
            }
        }
    }
}
