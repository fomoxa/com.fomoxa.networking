using Fomoxa.Networking;
using UnityEngine;

namespace Fomoxa.Unity
{
    internal sealed class TransformRewindTarget : IRewindTarget
    {
        private Vector3 savedPosition;
        private Quaternion savedRotation;
        private bool posed;

        public TransformRewindTarget(Transform transform)
        {
            Transform = transform;
        }

        public Transform Transform { get; }

        public void ReadPose(out System.Numerics.Vector3 position, out System.Numerics.Quaternion rotation)
        {
            Transform.GetPositionAndRotation(out Vector3 worldPosition, out Quaternion worldRotation);
            position = worldPosition.ToNumerics();
            rotation = worldRotation.ToNumerics();
        }

        public void SetQueryPose(System.Numerics.Vector3 position, System.Numerics.Quaternion rotation)
        {
            if (!posed)
            {
                Transform.GetPositionAndRotation(out savedPosition, out savedRotation);
                posed = true;
            }

            Transform.SetPositionAndRotation(position.ToUnity(), rotation.ToUnity());
        }

        public void ClearQueryPose()
        {
            if (!posed)
            {
                return;
            }

            posed = false;
            if (Transform != null)
            {
                Transform.SetPositionAndRotation(savedPosition, savedRotation);
            }
        }
    }
}
