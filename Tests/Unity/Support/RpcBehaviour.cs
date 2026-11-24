using System;
using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Unity.Tests.Support
{
    public abstract class RegistrationCountingBehaviour : NetworkBehaviour
    {
        public int Registrations { get; private set; }

        protected override void OnRegisterGeneratedRpcs(NetworkRpcs rpc)
        {
            Registrations++;
            base.OnRegisterGeneratedRpcs(rpc);
        }
    }

    public sealed partial class RpcBehaviour : RegistrationCountingBehaviour
    {
        public readonly List<string> Calls = new List<string>();

        public SendResult Fire(uint value) => SendReceiveFireServerRpc(value);

        public SendResult Open(uint value) => SendReceiveOpenServerRpc(value);

        public int Announce(uint value) => SendReceiveAnnounceObserversRpc(value);

        public SendResult Whisper(ulong peerId, uint value) => SendReceiveWhisperTargetRpc(peerId, value);

        [ServerRpc]
        private void ReceiveFire(ulong peerId, uint value)
        {
            Calls.Add($"Fire {peerId} {value}");
        }

        [ServerRpc(RequireOwnership = false)]
        private void ReceiveOpen(ulong peerId, uint value)
        {
            Calls.Add($"Open {peerId} {value}");
        }

        [ClientRpc]
        private void ReceiveAnnounce(uint value)
        {
            if (value == RpcCodecs.ThrowingValue)
            {
                throw new InvalidOperationException("Announce failed");
            }

            Calls.Add($"Announce {value}");
        }

        [ClientRpc]
        private void ReceiveWhisper(uint value)
        {
            Calls.Add($"Whisper {value}");
        }
    }
}
