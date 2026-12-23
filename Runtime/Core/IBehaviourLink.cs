using System;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Networking
{
    internal interface IBehaviourLink
    {
        INetworkEntity Entity { get; }

        bool SpawnedOnServer { get; }

        bool SpawnedOnClient { get; }

        bool IsReplaying { get; }

        RpcMessageIds RpcIds(bool server);

        SendResult SendToServer(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body);

        ulong LocalClientPeerId { get; }

        int SendToObservers(uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body, RpcOptions options);

        SendResult SendToObserver(ulong peerId, uint messageId, byte behaviourIndex, ReadOnlySpan<byte> body);
    }
}
