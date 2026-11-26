using Fomoxa.Networking;
using UnityEngine;

namespace Fomoxa.Unity
{
    public readonly struct NetworkTransformSample
    {
        public NetworkTransformSample(TransformSample core)
        {
            Core = core;
        }

        public TransformSample Core { get; }

        public uint Tick => Core.Tick;

        public byte Mask => Core.Mask;

        public Vector3 LocalPosition => Core.LocalPosition.ToUnity();

        public Quaternion LocalRotation => Core.LocalRotation.ToUnity();

        public Vector3 LocalScale => Core.LocalScale.ToUnity();

        public bool Settle => Core.Settle;

        public byte Generation => Core.Generation;
    }
}
