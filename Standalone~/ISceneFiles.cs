namespace Fomoxa.Networking.Standalone
{
    internal interface ISceneFiles
    {
        bool Knows(uint sceneId);

        byte[] Read(uint sceneId);
    }
}
