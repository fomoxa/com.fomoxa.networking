using Fomoxa.Networking.Transports;
using UnityEngine;

namespace Fomoxa.Unity
{
    [Icon(FomoxaIcon.Path)]
    public sealed class UdpNetworkTransport : NetworkTransport
    {
        public override ITransportFactory CreateFactory() =>
            RunsInBrowser ? throw NotInBrowser(nameof(UdpNetworkTransport)) : new UdpTransportFactory();
    }
}
