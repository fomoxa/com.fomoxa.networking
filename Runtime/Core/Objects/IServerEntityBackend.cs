using System.Collections.Generic;

namespace Fomoxa.Networking.Objects
{
    public interface IServerEntityBackend
    {
        string NameOf(INetworkEntity entity);

        void ValidateSpawn(INetworkEntity entity);

        uint FingerprintOf(INetworkEntity entity, bool isSceneObject);

        NetworkScene SceneOf(INetworkEntity entity);

        void MoveToScene(INetworkEntity entity, NetworkScene scene);

        bool HasDynamicBody(INetworkEntity entity);

        void SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays);

        void PrepareSpawn(INetworkEntity entity);

        void Activate(INetworkEntity entity);

        void End(INetworkEntity entity, bool isSceneObject);

        INetworkEntity NestedParentOf(INetworkEntity entity, out ushort index);

        void CollectNestedToSpawn(INetworkEntity entity, List<INetworkEntity> nested);

        void EndNested(INetworkEntity entity, bool alone);
    }
}
