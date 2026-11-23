using System.Collections.Generic;
using Fomoxa.Networking;

namespace Fomoxa.Unity.Tests.Support
{
    public partial class FieldMoverBehaviour : NetworkBehaviour
    {
        public readonly Dictionary<uint, int> PositionAt = new Dictionary<uint, int>();

        public readonly List<string> Restores = new List<string>();

        [NetworkInput]
        public uint Step;

        [NetworkReconcile]
        public int Position;

        public int Bias { get; set; }

        public int Captures { get; private set; }

        public int ReplayedApplies { get; private set; }

        protected override void OnGatherInput()
        {
            Step = 1;
        }

        protected override void OnApplyInput(InputContext context)
        {
            Position += (int)Step + Bias;
            Bias = 0;
            if (context.Replaying)
            {
                ReplayedApplies++;
            }

            PositionAt[context.Tick] = Position;
        }

        protected override void OnCaptureState()
        {
            Captures++;
        }

        protected override void OnRestoreState()
        {
            Restores.Add($"restore {Position}");
        }
    }
}
