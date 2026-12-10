using Fomoxa.Unity;
using UnityEngine;

namespace Fomoxa.Networking
{
    [DisallowMultipleComponent]
    [Icon(FomoxaIcon.Path)]
    public sealed class ObserverRange : NetworkBehaviour
    {
        [SerializeField] private float radius = 50f;

        public float Radius
        {
            get => radius;
            set => radius = Mathf.Max(0f, value);
        }
    }
}
