namespace Fomoxa.Networking.Parity
{
    public interface IParityScenario
    {
        int TickCount { get; }

        void RunTick(ParityLog log);
    }
}
