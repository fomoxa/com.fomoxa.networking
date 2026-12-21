using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using BundleFixture;
using Fomoxa.Net.Transports;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class IpListenersTest
    {
        private static readonly byte[] Key = new byte[ConnectTokens.KeyLength];
        private static readonly byte[] Hello = { 1, 2, 3, 4, 5, 6, 7, 8 };

        private readonly List<FakeListener> opened = new List<FakeListener>();
        private readonly List<string> log = new List<string>();
        private Func<IPEndPoint, int, SocketError> fail;

        [SetUp]
        public void SetUp()
        {
            opened.Clear();
            log.Clear();
            fail = (local, attempt) => SocketError.Success;
        }

        [Test]
        public void EveryTransportAcceptsIPv4AndIPv6OnOnePort([Values("udp", "encrypted udp", "tcp", "websocket")] string transport, [Values("127.0.0.1", "::1")] string address)
        {
            if (address == "::1" && !HasIPv6Loopback())
            {
                Assert.Ignore("this computer has no IPv6 loopback");
            }

            var tokens = new ConnectTokens(TestObjects.Registry(), Key);
            ITransportFactory factory = Factory(transport, tokens);
            using IListenerTransport listener = factory.CreateListener(0, out ushort port);
            using ITransportConnector connector = factory is IConnectionTransportFactory encrypted
                ? encrypted.CreateConnector(address, port, tokens.Issue("pod-a", 77, new byte[] { 5 }))
                : factory.CreateConnector(address, port);

            ITransport client = null;
            ITransport peer = null;
            ConnectStatus status = ConnectStatus.Pending;
            bool sent = false;
            var clock = Stopwatch.StartNew();
            while ((peer == null || !sent) && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                if (status == ConnectStatus.Pending)
                {
                    status = connector.Poll(out client);
                }

                if (status == ConnectStatus.Connected && !sent)
                {
                    sent = client.Send(Hello).Signal == TransportSignal.Ok;
                }

                AcceptOutcome outcome = listener.Accept();
                peer = outcome.Status == AcceptStatus.Accepted ? outcome.Transport : peer;
                Thread.Sleep(1);
            }

            Assert.AreEqual(ConnectStatus.Connected, status);
            Assert.IsNotNull(peer, "the server accepted the client");
            CollectionAssert.AreEqual(Hello, Receive(listener, peer, Hello.Length));
            peer.Send(new byte[] { 9 });
            CollectionAssert.AreEqual(new byte[] { 9 }, Receive(listener, client, 1));
            client.Dispose();
            peer.Dispose();
        }

        [Test]
        public void ASecondServerOnThePortFails([Values("udp", "encrypted udp", "tcp", "websocket")] string transport)
        {
            ITransportFactory factory = Factory(transport, new ConnectTokens(TestObjects.Registry(), Key));
            using var holder = new Socket(AddressFamily.InterNetwork, transport.EndsWith("udp") ? SocketType.Dgram : SocketType.Stream, transport.EndsWith("udp") ? ProtocolType.Udp : ProtocolType.Tcp);
            holder.ExclusiveAddressUse = true;
            holder.Bind(new IPEndPoint(IPAddress.Any, 0));
            if (!transport.EndsWith("udp"))
            {
                holder.Listen(1);
            }

            Assert.Throws<SocketException>(() => factory.CreateListener((ushort)((IPEndPoint)holder.LocalEndPoint).Port, out _));
        }

        [Test]
        public void ThePairSharesThePortOfTheIPv4Listener()
        {
            using IListenerTransport listener = OpenPair(0, false, out ushort port);

            CollectionAssert.AreEqual(new[] { "0.0.0.0:0", "[::]:" + port }, opened.Select(one => one.Requested.ToString()));
            Assert.IsEmpty(LogOf(listener));
        }

        [Test]
        public void WithoutIPv6TheServerTakesIPv4AndLogsIt()
        {
            fail = (local, attempt) => IsIPv6(local) ? SocketError.AddressFamilyNotSupported : SocketError.Success;

            using IListenerTransport pair = OpenPair(7000, false, out ushort port);
            Assert.AreEqual(7000, port);
            CollectionAssert.AreEqual(new[] { "0.0.0.0:7000" }, OpenNow());
            StringAssert.Contains("IPv4 only", LogOf(pair).Single());
            StringAssert.Contains("AddressFamilyNotSupported", log.Single());

            opened.Clear();
            using IListenerTransport dual = IpListeners.OpenDual(7000, Open, listener => listener.Local, out _);
            CollectionAssert.AreEqual(new[] { "0.0.0.0:7000" }, OpenNow());
            Assert.AreEqual(1, LogOf(dual).Count);
        }

        [Test]
        public void AFailedIPv4PortStillThrows()
        {
            fail = (local, attempt) => IsIPv6(local) ? SocketError.Success : SocketError.AddressAlreadyInUse;

            Assert.Throws<SocketException>(() => OpenPair(7000, false, out _));
            Assert.Throws<SocketException>(() => IpListeners.OpenDual(7000, Open, listener => listener.Local, out _));
            Assert.IsEmpty(OpenNow());
        }

        [Test]
        public void AnAssignedPortThatIPv6AlreadyUsesIsReplaced()
        {
            fail = (local, attempt) => IsIPv6(local) && attempt == 2 ? SocketError.AddressAlreadyInUse : SocketError.Success;

            using IListenerTransport pair = OpenPair(0, false, out ushort port);
            CollectionAssert.AreEqual(new[] { "0.0.0.0:" + port, "[::]:" + port }, OpenNow());

            opened.Clear();
            using IListenerTransport dual = IpListeners.OpenDual(0, Open, listener => listener.Local, out port);
            CollectionAssert.AreEqual(new[] { "[::]:" + port }, OpenNow());
        }

        [Test]
        public void AFixedPortThatIPv6AlreadyUsesLeavesThePairOnIPv4AndStopsTheDualListener()
        {
            fail = (local, attempt) => IsIPv6(local) ? SocketError.AddressAlreadyInUse : SocketError.Success;

            using IListenerTransport pair = OpenPair(7000, false, out _);
            CollectionAssert.AreEqual(new[] { "0.0.0.0:7000" }, OpenNow());
            Assert.AreEqual(1, LogOf(pair).Count);

            opened.Clear();
            Assert.Throws<SocketException>(() => IpListeners.OpenDual(7000, Open, listener => listener.Local, out _));
            Assert.IsEmpty(OpenNow());
        }

        [Test]
        public void ARuntimeWhoseIPv6SocketsTakeIPv4UsesOneListener()
        {
            fail = (local, attempt) => IsIPv6(local) && attempt == 2 ? SocketError.AddressAlreadyInUse : SocketError.Success;

            using IListenerTransport listener = OpenPair(7000, true, out ushort port);

            Assert.AreEqual(7000, port);
            CollectionAssert.AreEqual(new[] { "[::]:7000" }, OpenNow());
            Assert.IsEmpty(LogOf(listener));
        }

        [Test]
        public void ARuntimeWhoseIPv6SocketsTakeIPv4FallsBackToIPv4()
        {
            fail = (local, attempt) => IsIPv6(local) ? SocketError.AddressAlreadyInUse : SocketError.Success;

            using IListenerTransport listener = OpenPair(7000, true, out _);

            CollectionAssert.AreEqual(new[] { "0.0.0.0:7000" }, OpenNow());
            Assert.AreEqual(1, LogOf(listener).Count);
        }

        [Test]
        public void TheLogReachesListenersInsideOtherListeners()
        {
            fail = (local, attempt) => IsIPv6(local) ? SocketError.AddressFamilyNotSupported : SocketError.Success;
            IListenerTransport pair = OpenPair(7000, false, out _);
            var simulation = new SimulatedTransportFactory(new UdpTransportFactory(), new NetworkConditions(), () => TimeSpan.Zero);

            using var outer = new CompositeListener(new CompositeListener(new SimulatedListener(pair, simulation)), new LoopbackListener(8));

            Assert.AreEqual(1, LogOf(outer).Count);
        }

        private static ITransportFactory Factory(string transport, ConnectTokens tokens)
        {
            switch (transport)
            {
                case "udp":
                    return new UdpTransportFactory();
                case "tcp":
                    return new TcpTransportFactory();
                case "websocket":
                    return new WebSocketTransportFactory();
                default:
                    return new EncryptedUdpTransportFactory(TestObjects.Registry(), tokens, "pod-a");
            }
        }

        private static bool HasIPv6Loopback()
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Dgram, ProtocolType.Udp);
                socket.Bind(new IPEndPoint(IPAddress.IPv6Loopback, 0));
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        private static byte[] Receive(IListenerTransport listener, ITransport transport, int length)
        {
            var received = new List<byte>();
            var buffer = new byte[65536];
            var clock = Stopwatch.StartNew();
            while (received.Count < length && clock.Elapsed < TimeSpan.FromSeconds(10))
            {
                listener.Accept();
                ReceiveOutcome outcome = transport.Receive(buffer);
                if (outcome.Signal == TransportSignal.Ok)
                {
                    received.AddRange(buffer.Take(outcome.Count));
                }

                Thread.Sleep(1);
            }

            return received.ToArray();
        }

        private static bool IsIPv6(IPEndPoint local) => local.AddressFamily == AddressFamily.InterNetworkV6;

        private IListenerTransport OpenPair(ushort port, bool ipv6TakesIPv4, out ushort boundPort) =>
            IpListeners.OpenPair(port, Open, listener => listener.Local, () => ipv6TakesIPv4, out boundPort);

        private FakeListener Open(IPEndPoint local)
        {
            var listener = new FakeListener(local, local.Port == 0 ? 40000 + opened.Count : local.Port);
            opened.Add(listener);
            SocketError error = fail(local, opened.Count);
            if (error != SocketError.Success)
            {
                listener.Dispose();
                throw new SocketException((int)error);
            }

            return listener;
        }

        private IEnumerable<string> OpenNow() => opened.Where(one => !one.Disposed).Select(one => one.Local.ToString());

        private List<string> LogOf(IListenerTransport listener)
        {
            log.Clear();
            (listener as CompositeListener)?.LogIPv4Only(new NetworkLog(error => { }, message => { }, message => { }, log.Add));
            return log;
        }

        private sealed class FakeListener : IListenerTransport
        {
            public FakeListener(IPEndPoint requested, int port)
            {
                Requested = requested;
                Local = new IPEndPoint(requested.Address, port);
            }

            public IPEndPoint Requested { get; }

            public IPEndPoint Local { get; }

            public bool Disposed { get; private set; }

            public AcceptOutcome Accept() => AcceptOutcome.Pending;

            public void Dispose() => Disposed = true;
        }
    }
}
