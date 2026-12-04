using System.Collections.Generic;
using System.Numerics;
using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    internal interface IEntityPoseTarget
    {
        void ReadLocalPose(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale);

        void WriteLocalPose(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale);

        void WriteChildPose(ChildBody body, in Vector3 localPosition, in Quaternion localRotation);

        void CollectRootBodies(List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D);

        void CollectChildBody(ChildBody body, List<PhysicsBody> bodies, List<PhysicsBody2D> bodies2D);
    }
}
