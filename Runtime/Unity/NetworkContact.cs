using Fomoxa.Networking.Simulation;

namespace Fomoxa.Networking
{
    public readonly struct NetworkContact
    {
        internal NetworkContact(BodyHandle body, NetworkObject networkObject)
        {
            Body = body;
            Object = networkObject;
        }

        public BodyHandle Body { get; }

        public NetworkObject Object { get; }
    }
}
