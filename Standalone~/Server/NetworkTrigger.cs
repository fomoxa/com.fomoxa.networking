using System;

namespace Fomoxa.Networking
{
    public sealed class NetworkTrigger : NetworkBehaviour
    {
        private readonly ContactWatch watch;

        public NetworkTrigger()
        {
            watch = new ContactWatch(this, false, true, contact => OnContactEnter?.Invoke(contact), contact => OnContactExit?.Invoke(contact));
        }

        public event Action<NetworkContact> OnContactEnter;

        public event Action<NetworkContact> OnContactExit;


        public override void OnStartServer() => watch.Join();

        public override void OnStopServer() => watch.Leave();
    }
}
