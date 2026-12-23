namespace Fomoxa.Networking.Objects
{
    public interface IClientEntityBackend
    {
        SpawnResult CheckPrefab(in SpawnedObject spawned);

        INetworkEntity Create(in SpawnedObject spawned);

        SpawnResult PlaceSceneObject(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity);

        SpawnResult PlaceNested(in SpawnedObject spawned, INetworkEntity parent, out INetworkEntity entity);

        void End(INetworkEntity entity);

        void MoveToScene(INetworkEntity entity, NetworkScene scene);

        void SetParent(INetworkEntity entity, INetworkEntity parent);

        void HideOnHost(INetworkEntity entity);

        void ShowOnHost(INetworkEntity entity);

        void PrepareSceneObjects();

        void PreparePredicted(INetworkEntity entity);
    }
}
