using Fomoxa.Networking;
using Fomoxa.Unity.Tests.Support;

namespace FomoxaStateModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldMoverBehaviourInput
    {
        public uint Step { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    public sealed class FieldMoverBehaviourReconcile
    {
        public int Position { get; set; }
    }
}

namespace Fomoxa.Unity.Tests.Support
{
    [MessageAdapter("net")]
    public sealed class FieldMoverBehaviourInputNetAdapter : GeneratedAdapter<FomoxaStateModels.FieldMoverBehaviourInput>
    {
        public const uint Id = 0x2000_0055;

        public static readonly FieldMoverBehaviourInputNetAdapter Instance = new FieldMoverBehaviourInputNetAdapter();

        private FieldMoverBehaviourInputNetAdapter()
            : base(Id, input => input.Step, (input, read) => input.Step = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class FieldMoverBehaviourReconcileNetAdapter : GeneratedAdapter<FomoxaStateModels.FieldMoverBehaviourReconcile>
    {
        public const uint Id = 0x2000_0056;

        public static readonly FieldMoverBehaviourReconcileNetAdapter Instance = new FieldMoverBehaviourReconcileNetAdapter();

        private FieldMoverBehaviourReconcileNetAdapter()
            : base(Id, state => unchecked((uint)state.Position), (state, read) => state.Position = unchecked((int)read))
        {
        }
    }
}
