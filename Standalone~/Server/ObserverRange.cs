using System;

namespace Fomoxa.Networking
{
    public sealed class ObserverRange : NetworkBehaviour
    {
        private float radius;

        public ObserverRange(float radius = 50f)
        {
            Radius = radius;
        }

        public float Radius
        {
            get => radius;
            set => radius = Math.Max(0f, value);
        }
    }
}
