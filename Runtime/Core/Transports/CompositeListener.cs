using System;
using System.Collections.Generic;
using System.Net.Sockets;
using Fomoxa.Net.Transports;

namespace Fomoxa.Networking.Transports
{
    internal sealed class CompositeListener : IListenerTransport
    {
        private readonly IListenerTransport[] listeners;
        private readonly int[] budgets;
        private readonly Queue<int> acceptedBudgets = new Queue<int>();
        private readonly Queue<int> acceptedListeners = new Queue<int>();
        private readonly Queue<ReadOnlyMemory<byte>> acceptedConnectionData = new Queue<ReadOnlyMemory<byte>>();
        private readonly Queue<IGatewayArrival> acceptedArrivals = new Queue<IGatewayArrival>();
        private int nextIndex;

        public CompositeListener(params IListenerTransport[] listeners)
            : this(listeners, null)
        {
        }

        public CompositeListener(IListenerTransport[] listeners, int[] budgets)
        {
            if (listeners == null || listeners.Length == 0)
            {
                throw new ArgumentException("at least one listener is required", nameof(listeners));
            }

            if (budgets != null && budgets.Length != listeners.Length)
            {
                throw new ArgumentException("every listener needs a frame budget", nameof(budgets));
            }

            this.listeners = (IListenerTransport[])listeners.Clone();
            this.budgets = (int[])budgets?.Clone();
        }

        internal SocketError? IPv6Error { get; set; }

        public AcceptOutcome Accept()
        {
            int errorCount = 0;
            for (int attempt = 0; attempt < listeners.Length; attempt++)
            {
                int index = nextIndex;
                IListenerTransport listener = listeners[index];
                nextIndex = (nextIndex + 1) % listeners.Length;

                AcceptOutcome outcome = listener.Accept();
                if (outcome.Status == AcceptStatus.Accepted)
                {
                    RecordBudget(index);
                    acceptedListeners.Enqueue(index);
                    RecordConnectionData(index, outcome.Transport);
                }

                if (outcome.Status == AcceptStatus.Accepted || outcome.Status == AcceptStatus.Progress)
                {
                    return outcome;
                }

                if (outcome.Status == AcceptStatus.Error)
                {
                    errorCount++;
                }
            }

            return errorCount == listeners.Length ? AcceptOutcome.Error : AcceptOutcome.Pending;
        }

        public bool TryTakeAcceptedBudget(out int budget)
        {
            if (acceptedBudgets.Count == 0)
            {
                budget = 0;
                return false;
            }

            budget = acceptedBudgets.Dequeue();
            return true;
        }

        public bool TryTakeAcceptedListener(out int index)
        {
            if (acceptedListeners.Count == 0)
            {
                index = -1;
                return false;
            }

            index = acceptedListeners.Dequeue();
            return true;
        }

        public bool TryTakeAcceptedConnectionData(out ReadOnlyMemory<byte> data)
        {
            if (acceptedConnectionData.Count == 0)
            {
                data = default;
                return false;
            }

            data = acceptedConnectionData.Dequeue();
            return true;
        }

        internal bool TryTakeAcceptedArrival(out IGatewayArrival arrival)
        {
            if (acceptedArrivals.Count == 0)
            {
                arrival = null;
                return false;
            }

            arrival = acceptedArrivals.Dequeue();
            return true;
        }

        internal void LogIPv4Only(NetworkLog log)
        {
            if (IPv6Error.HasValue)
            {
                log.Info($"Fomoxa: the server accepts IPv4 only, because opening the IPv6 socket failed ({IPv6Error})");
            }

            foreach (IListenerTransport listener in listeners)
            {
                NestedComposite(listener)?.LogIPv4Only(log);
            }
        }

        public void Dispose()
        {
            foreach (IListenerTransport listener in listeners)
            {
                listener.Dispose();
            }
        }

        private void RecordConnectionData(int index, ITransport transport)
        {
            if (NestedComposite(listeners[index]) is CompositeListener inner)
            {
                inner.TryTakeAcceptedConnectionData(out _);
                inner.TryTakeAcceptedArrival(out _);
                inner.TryTakeAcceptedListener(out _);
            }

            acceptedConnectionData.Enqueue(transport is IConnectionData connection ? connection.ConnectionData : ReadOnlyMemory<byte>.Empty);
            acceptedArrivals.Enqueue(transport as IGatewayArrival);
        }

        private void RecordBudget(int index)
        {
            if (NestedComposite(listeners[index]) is CompositeListener inner && inner.TryTakeAcceptedBudget(out int innerBudget))
            {
                acceptedBudgets.Enqueue(innerBudget);
            }
            else if (budgets != null)
            {
                acceptedBudgets.Enqueue(budgets[index]);
            }
        }

        private static CompositeListener NestedComposite(IListenerTransport listener)
        {
            while (listener is SimulatedListener simulated)
            {
                listener = simulated.Inner;
            }

            return listener as CompositeListener;
        }
    }
}
