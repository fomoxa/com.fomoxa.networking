using System.Numerics;

namespace Fomoxa.Networking
{
    public interface IRewindTarget
    {
        void ReadPose(out Vector3 position, out Quaternion rotation);

        void SetQueryPose(Vector3 position, Quaternion rotation);

        void ClearQueryPose();
    }
}
