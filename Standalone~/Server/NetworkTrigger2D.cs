using System;

namespace Fomoxa.Networking
{
    public sealed class NetworkTrigger2D : NetworkBehaviour
    {
        private readonly ContactWatch watch;

        public NetworkTrigger2D()
        {
            watch = new ContactWatch(this, true, true, contact => OnContactEnter?.Invoke(contact), contact => OnContactExit?.Invoke(contact));
        }

        public event Action<NetworkContact> OnContactEnter;

        public event Action<NetworkContact> OnContactExit;


        public override void OnStartServer() => watch.Join();

        public override void OnStopServer() => watch.Leave();
    }
}
