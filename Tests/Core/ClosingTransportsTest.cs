using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Net.Transports;
using Fomoxa.Net.WebSockets;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ClosingTransportsTest
    {
        private static readonly TimeSpan Left = TimeSpan.FromSeconds(10);
        private static readonly TimeSpan Frame = TimeSpan.FromMilliseconds(16);

        private sealed class ScriptedTransport : ITransport
        {
            public readonly Queue<int> Messages = new Queue<int>();
            public TransportSignal WhenEmpty = TransportSignal.WouldBlock;

            public int Disposals { get; private set; }

            public TransportKind Kind => TransportKind.Message;

            public SendOutcome Send(ReadOnlySpan<byte> bytes) => SendOutcome.Closed;

            public ReceiveOutcome Receive(Span<byte> buffer)
            {
                if (Messages.Count > 0)
                {
                    return Messages.Peek() > buffer.Length ? ReceiveOutcome.NeedCapacity(Messages.Peek()) : ReceiveOutcome.Ok(Messages.Dequeue());
                }

                switch (WhenEmpty)
                {
                    case TransportSignal.Closed:
                        return ReceiveOutcome.Closed;
                    case TransportSignal.Error:
                        return ReceiveOutcome.Error;
                    default:
                        return ReceiveOutcome.WouldBlock;
                }
            }

            public void CloseGracefully()
            {
            }

            public void Dispose() => Disposals++;
        }

        [TestCase(TransportSignal.Closed)]
        [TestCase(TransportSignal.Error)]
        public void EverythingThatArrivesIsReadUntilTheOtherSideEnds(TransportSignal end)
        {
            var closing = new ClosingTransports();
            var transport = new ScriptedTransport();
            closing.Add(transport, Left);
            transport.Messages.Enqueue(3);
            transport.Messages.Enqueue(5);

            closing.Tick(Left + Frame);

            Assert.AreEqual(0, transport.Messages.Count);
            Assert.AreEqual(0, transport.Disposals);

            transport.Messages.Enqueue(7);
            transport.WhenEmpty = end;
            closing.Tick(Left + Frame + Frame);

            Assert.AreEqual(0, transport.Messages.Count);
            Assert.AreEqual(1, transport.Disposals);
            Assert.AreEqual(0, closing.Count);
        }

        [Test]
        public void AMessageLargerThanTheBufferIsReadToo()
        {
            var closing = new ClosingTransports();
            var transport = new ScriptedTransport();
            closing.Add(transport, Left);
            transport.Messages.Enqueue(1_000_000);

            closing.Tick(Left + Frame);

            Assert.AreEqual(0, transport.Messages.Count);
            Assert.AreEqual(0, transport.Disposals);
        }

        [Test]
        public void ASilentOtherSideIsWaitedForTwoSeconds()
        {
            var closing = new ClosingTransports();
            var transport = new ScriptedTransport();
            closing.Add(transport, Left);

            closing.Tick(Left + TimeSpan.FromSeconds(2) - TimeSpan.FromTicks(1));
            Assert.AreEqual(0, transport.Disposals);

            closing.Tick(Left + TimeSpan.FromSeconds(2));
            Assert.AreEqual(1, transport.Disposals);
        }

        [Test]
        public void EachTransportEndsOnItsOwn()
        {
            var closing = new ClosingTransports();
            var first = new ScriptedTransport();
            var second = new ScriptedTransport();
            var third = new ScriptedTransport();
            closing.Add(first, Left);
            closing.Add(second, Left);
            closing.Add(third, Left);
            first.WhenEmpty = TransportSignal.Closed;
            second.WhenEmpty = TransportSignal.Closed;

            closing.Tick(Left + Frame);

            Assert.AreEqual(new[] { 1, 1, 0 }, new[] { first.Disposals, second.Disposals, third.Disposals });
            Assert.AreEqual(1, closing.Count);
        }

        [Test]
        public void DisposeAllDropsEveryTransportAtOnce()
        {
            var closing = new ClosingTransports();
            var first = new ScriptedTransport();
            var second = new ScriptedTransport();
            closing.Add(first, Left);
            closing.Add(second, Left);

            closing.DisposeAll();
            closing.Tick(Left + Frame);

            Assert.AreEqual(new[] { 1, 1 }, new[] { first.Disposals, second.Disposals });
            Assert.AreEqual(0, closing.Count);
        }

        [Test]
        public void ATransportThatCannotSignalACloseIsDisposedAtOnce()
        {
            var closing = new ClosingTransports();
            LoopbackTransport.CreatePair(4, out LoopbackTransport client, out LoopbackTransport server);

            closing.Add(client, Left);

            Assert.AreEqual(0, closing.Count);
            Assert.AreEqual(TransportSignal.Error, server.Receive(new byte[1]).Signal);
        }

        [Test]
        public void OnlyDatagramsAndTheLocalLoopbackCannotSignalAClose()
        {
            using var udpSocket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            using var tcpSocket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            UdpTransport udp = UdpTransport.Connect(new IPEndPoint(IPAddress.Loopback, 9));
            var tcp = new TcpTransport(tcpSocket);
            var webSocket = new WebSocketTransport(tcpSocket, true, ReadOnlySpan<byte>.Empty);
            LoopbackTransport.CreatePair(4, out LoopbackTransport loopback, out _);

            using (udp)
            {
                Assert.IsFalse(ClosingTransports.SignalsClose(udp));
                Assert.IsFalse(ClosingTransports.SignalsClose(loopback));
                Assert.IsFalse(ClosingTransports.SignalsClose(Encrypted(new UdpDatagramLink(udpSocket, new IPEndPoint(IPAddress.Loopback, 9)))));
                Assert.IsFalse(ClosingTransports.SignalsClose(Simulated(udp)));
                Assert.IsTrue(ClosingTransports.SignalsClose(tcp));
                Assert.IsTrue(ClosingTransports.SignalsClose(webSocket));
                Assert.IsTrue(ClosingTransports.SignalsClose(Encrypted(new MessageDatagramLink(webSocket))));
                Assert.IsTrue(ClosingTransports.SignalsClose(Simulated(tcp)));
            }
        }

        [Test]
        public void TheServerReadsAnOrderlyEndThoughItsLastBytesWereNeverRead()
        {
            using var listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            listener.Bind(new IPEndPoint(IPAddress.Loopback, 0));
            listener.Listen(1);
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            socket.Connect(listener.LocalEndPoint);
            using Socket server = listener.Accept();
            server.ReceiveTimeout = 5000;
            var client = new ClientSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), new MessageDispatcher(TestObjects.Schema()), TestBundles.Protocol());
            client.Start(new TcpTransport(socket), Left);
            server.Send(new byte[4096]);
            Assert.IsTrue(socket.Poll(5_000_000, SelectMode.SelectRead));

            client.Stop();
            client.Tick(Left + Frame);

            Assert.DoesNotThrow(() => ReadToEnd(server));
            server.Shutdown(SocketShutdown.Send);
            Assert.IsTrue(SpinWait.SpinUntil(() => IsDisposed(client, socket), 5000));
        }

        private static bool IsDisposed(ClientSession client, Socket socket)
        {
            client.Tick(Left + Frame);
            try
            {
                return socket.Available < 0;
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
        }

        private static void ReadToEnd(Socket socket)
        {
            var buffer = new byte[4096];
            while (socket.Receive(buffer) > 0)
            {
            }
        }

        private static ITransport Encrypted(IDatagramLink link) =>
            new EncryptedDatagramTransport(link, 1, new ConnectionGrant { Token = new byte[8], ClientKey = new byte[32], ServerKey = new byte[32] });

        private static ITransport Simulated(ITransport inner) =>
            new SimulatedTransport(inner, new NetworkConditions(), () => TimeSpan.Zero, new Random(1));
    }
}
