using System;
using System.Collections.Generic;
using Fomoxa.Net.Transports;
using Fomoxa.Networking.Transports;

namespace Fomoxa.Networking.Sessions
{
    internal sealed class ClosingTransports
    {
        private const int InitialIgnored = 4096;

        public static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

        private readonly List<ClosingTransport> closing = new List<ClosingTransport>();
        private byte[] ignored = new byte[InitialIgnored];

        public int Count => closing.Count;

        public static bool SignalsClose(ITransport transport)
        {
            switch (transport)
            {
                case UdpTransport _:
                case LoopbackTransport _:
                    return false;
                case EncryptedDatagramTransport encrypted:
                    return encrypted.SignalsClose;
                case SimulatedTransport simulated:
                    return SignalsClose(simulated.Inner);
                default:
                    return true;
            }
        }

        public void Add(ITransport transport, TimeSpan now)
        {
            if (!SignalsClose(transport))
            {
                transport.Dispose();
                return;
            }

            closing.Add(new ClosingTransport(transport, now + Patience));
        }

        public void Tick(TimeSpan now)
        {
            for (int index = closing.Count - 1; index >= 0; index--)
            {
                ClosingTransport waiting = closing[index];
                if (HasEnded(waiting.Transport) || now >= waiting.Deadline)
                {
                    closing.RemoveAt(index);
                    waiting.Transport.Dispose();
                    ShrinkWhenEmpty();
                }
            }
        }

        public void DisposeAll()
        {
            foreach (ClosingTransport waiting in closing)
            {
                waiting.Transport.Dispose();
            }

            closing.Clear();
            ShrinkWhenEmpty();
        }

        private void ShrinkWhenEmpty()
        {
            if (closing.Count == 0 && ignored.Length > InitialIgnored)
            {
                ignored = new byte[InitialIgnored];
            }
        }

        private bool HasEnded(ITransport transport)
        {
            while (true)
            {
                ReceiveOutcome received = transport.Receive(ignored);
                switch (received.Signal)
                {
                    case TransportSignal.Ok:
                        break;
                    case TransportSignal.NeedCapacity:
                        ignored = new byte[received.Count];
                        break;
                    case TransportSignal.WouldBlock:
                        return false;
                    default:
                        return true;
                }
            }
        }

        private readonly struct ClosingTransport
        {
            public ClosingTransport(ITransport transport, TimeSpan deadline)
            {
                Transport = transport;
                Deadline = deadline;
            }

            public ITransport Transport { get; }

            public TimeSpan Deadline { get; }
        }
    }
}
