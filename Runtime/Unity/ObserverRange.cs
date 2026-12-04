using UnityEngine;

namespace Fomoxa.Unity
{
    [DisallowMultipleComponent]
    [Icon(FomoxaIcon.Path)]
    public sealed class ObserverRange : MonoBehaviour
    {
        [SerializeField] private float radius = 50f;

        public float Radius
        {
            get => radius;
            set => radius = Mathf.Max(0f, value);
        }
    }
}
