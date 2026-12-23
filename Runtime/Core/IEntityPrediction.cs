namespace Fomoxa.Networking
{
    internal interface IEntityPrediction
    {
        bool AllowPredictedSpawn { get; }

        bool AllowTakeOwnership { get; }
    }
}
