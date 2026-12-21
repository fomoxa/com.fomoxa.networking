using System;
using System.Net;
using System.Net.Sockets;
using Fomoxa.Net.Transports;

namespace Fomoxa.Networking.Transports
{
    internal static class IpListeners
    {
        internal const int PortAttempts = 8;

        public static IListenerTransport OpenPair<T>(ushort port, Func<IPEndPoint, T> open, Func<T, IPEndPoint> localEndPoint, out ushort boundPort)
            where T : IListenerTransport =>
            OpenPair(port, open, localEndPoint, UdpSockets.NewIPv6SocketsTakeIPv4, out boundPort);

        internal static IListenerTransport OpenPair<T>(ushort port, Func<IPEndPoint, T> open, Func<T, IPEndPoint> localEndPoint, Func<bool> ipv6TakesIPv4, out ushort boundPort)
            where T : IListenerTransport
        {
            for (int attempt = 1; ; attempt++)
            {
                T ipv4 = open(new IPEndPoint(IPAddress.Any, port));
                boundPort = (ushort)localEndPoint(ipv4).Port;
                var ipv6 = new IPEndPoint(IPAddress.IPv6Any, boundPort);
                try
                {
                    return new CompositeListener(ipv4, open(ipv6));
                }
                catch (SocketException error)
                {
                    bool portInUse = error.SocketErrorCode == SocketError.AddressAlreadyInUse;
                    if (portInUse && ipv6TakesIPv4())
                    {
                        ipv4.Dispose();
                        if (TryOpen(open, ipv6, out T both))
                        {
                            return both;
                        }

                        if (port != 0 || attempt == PortAttempts)
                        {
                            return IPv4Only(open(new IPEndPoint(IPAddress.Any, boundPort)), error);
                        }

                        continue;
                    }

                    if (!portInUse || port != 0 || attempt == PortAttempts)
                    {
                        return IPv4Only(ipv4, error);
                    }

                    ipv4.Dispose();
                }
            }
        }

        public static IListenerTransport OpenDual<T>(ushort port, Func<IPEndPoint, T> open, Func<T, IPEndPoint> localEndPoint, out ushort boundPort)
            where T : IListenerTransport
        {
            for (int attempt = 1; ; attempt++)
            {
                T ipv4 = open(new IPEndPoint(IPAddress.Any, port));
                boundPort = (ushort)localEndPoint(ipv4).Port;
                ipv4.Dispose();
                try
                {
                    return open(new IPEndPoint(IPAddress.IPv6Any, boundPort));
                }
                catch (SocketException error) when (error.SocketErrorCode != SocketError.AddressAlreadyInUse)
                {
                    return IPv4Only(open(new IPEndPoint(IPAddress.Any, boundPort)), error);
                }
                catch (SocketException) when (port == 0 && attempt < PortAttempts)
                {
                }
            }
        }

        private static IListenerTransport IPv4Only(IListenerTransport ipv4, SocketException error) =>
            new CompositeListener(ipv4) { IPv6Error = error.SocketErrorCode };

        private static bool TryOpen<T>(Func<IPEndPoint, T> open, IPEndPoint local, out T listener)
        {
            try
            {
                listener = open(local);
                return true;
            }
            catch (SocketException)
            {
                listener = default;
                return false;
            }
        }
    }
}
