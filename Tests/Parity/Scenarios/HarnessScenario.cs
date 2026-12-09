using UnityEngine;

namespace Fomoxa.Networking.Parity
{
    public sealed class HarnessScenario : MonoBehaviour, IParityScenario
    {
        private int sum;

        public int TickCount => 5;

        public void RunTick(ParityLog log)
        {
            sum += log.Tick * 3 + 1;
            log.Write("sum", sum);
            log.Write("half", sum / 2f);
            log.Write("third", sum / 3.0);
            log.Write("even", sum % 2 == 0);
            log.Write("label", "tick " + log.Tick);
        }
    }
}
