using System.Collections.Generic;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;

namespace Fomoxa.Unity.Tests.Support
{
    public static class AuthenticationCodecs
    {
        public const uint JoinId = 0x2000_0051;
        public const uint FullId = 0x2000_0052;
    }

    public sealed partial class CodeAuthenticator : NetworkAuthenticator
    {
        public readonly List<string> Calls = new List<string>();

        public uint Code { get; set; }

        public uint Expected { get; set; }

        public override void RegisterServer(ServerAuthentication server)
        {
            try
            {
                server.On(CodeAuthenticatorJoinNetAdapter.Instance, (context, model) => { });
                Calls.Add("RegisterServer before the generated registration");
            }
            catch (HandlerRegistrationException)
            {
                Calls.Add("RegisterServer after the generated registration");
            }
        }

        public override void OnClientAuthenticating(ClientAuthenticationContext context) =>
            Calls.Add($"Sent {SendJoinServerAuthenticationMessage(context, Code)}");

        public SendResult Ask(ClientAuthenticationContext context, uint code) => SendJoinServerAuthenticationMessage(context, code);

        [ServerAuthenticationMessage]
        private void Join(ServerAuthenticationContext context, uint code)
        {
            Calls.Add($"Join {context.PeerId} {code}");
            if (code == Expected)
            {
                context.Accept();
                return;
            }

            SendFullClientAuthenticationMessage(context, 8);
            context.Reject();
        }

        [ClientAuthenticationMessage]
        private void Full(ClientAuthenticationContext context, uint players) => Calls.Add($"Full {players}");
    }

    public sealed partial class UngeneratedAuthenticator : NetworkAuthenticator
    {
        public System.Exception Error { get; private set; }

        public override void OnClientAuthenticating(ClientAuthenticationContext context)
        {
            try
            {
                SendHelloServerAuthenticationMessage(context, "hi");
            }
            catch (System.InvalidOperationException error)
            {
                Error = error;
            }
        }

        [ServerAuthenticationMessage]
        private void Hello(ServerAuthenticationContext context, string name)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class CodeAuthenticatorJoinNetAdapter : GeneratedAdapter<FomoxaMessageModels.CodeAuthenticatorJoin>
    {
        public static readonly CodeAuthenticatorJoinNetAdapter Instance = new CodeAuthenticatorJoinNetAdapter();

        private CodeAuthenticatorJoinNetAdapter()
            : base(AuthenticationCodecs.JoinId, model => model.Code, (model, read) => model.Code = read)
        {
        }
    }

    [MessageAdapter("net")]
    public sealed class CodeAuthenticatorFullNetAdapter : GeneratedAdapter<FomoxaMessageModels.CodeAuthenticatorFull>
    {
        public static readonly CodeAuthenticatorFullNetAdapter Instance = new CodeAuthenticatorFullNetAdapter();

        private CodeAuthenticatorFullNetAdapter()
            : base(AuthenticationCodecs.FullId, model => model.Players, (model, read) => model.Players = read)
        {
        }
    }
}

namespace FomoxaMessageModels
{
    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    [Fomoxa.Networking.NetworkChannel("net", Fomoxa.Networking.Channel.ReliableOrdered)]
    public sealed class CodeAuthenticatorJoin
    {
        public uint Code { get; set; }
    }

    [Fomoxa.Network]
    [Fomoxa.Codec("net")]
    [Fomoxa.Networking.NetworkChannel("net", Fomoxa.Networking.Channel.ReliableOrdered)]
    public sealed class CodeAuthenticatorFull
    {
        public uint Players { get; set; }
    }
}
