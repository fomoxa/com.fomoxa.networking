using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class OwnerAnimatorTest
    {
        private const uint PrefabId = 0xA1;

        [Test]
        public void TheOwnerSendsItsAnimatorStateAndTheServerTakesItAndForwardsItToTheOthersOnly()
        {
            var game = new Game();
            game.SpawnOwned();

            Assert.IsTrue(game.OwnerPuppet.State.OwnerSending);
            Assert.IsFalse(game.OtherPuppet.State.OwnerSending);
            Assert.IsTrue(game.ServerPuppet.State.OwnerDriven);
            int ownerChanges = game.OwnerPuppet.Changes;
            int serverReads = game.ServerPuppet.Reads;
            game.OwnerPuppet.Speed = 2f;
            game.OwnerPuppet.Blend = 0.5f;
            game.Tick(3);

            Assert.AreEqual(2f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(0.5f, game.ServerPuppet.Model.Floats[0]);
            Assert.AreEqual(2f, game.OtherPuppet.Model.Speed);
            Assert.AreEqual(0.5f, game.OtherPuppet.Model.Floats[0]);
            Assert.AreEqual(ownerChanges, game.OwnerPuppet.Changes);
            Assert.AreEqual(serverReads, game.ServerPuppet.Reads);
            Assert.AreEqual(0f, game.ServerPuppet.PreviousSpeed);

            game.OwnerPuppet.Blend = 0.75f;
            game.Tick(3);

            Assert.AreEqual(0.75f, game.ServerPuppet.Model.Floats[0]);
            Assert.AreEqual(0.75f, game.OtherPuppet.Model.Floats[0]);
            Assert.AreEqual(2f, game.ServerPuppet.PreviousSpeed);
        }

        [Test]
        public void TheFilterSeesTheAcceptedAndIncomingStatesAndADroppedStateStillBasesTheNextDelta()
        {
            var game = new Game();
            var seen = new List<(float Accepted, float Incoming)>();
            game.ServerPuppet.Filter = (accepted, incoming) =>
            {
                seen.Add((accepted.Speed, incoming.Speed));
                return incoming.Speed < 5f;
            };
            game.SpawnOwned();

            game.OwnerPuppet.Speed = 1f;
            game.Tick(2);
            game.OwnerPuppet.Speed = 9f;
            game.Tick(2);

            Assert.AreEqual(1f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(1f, game.OtherPuppet.Model.Speed);

            game.OwnerPuppet.Speed = 3f;
            game.Tick(2);

            Assert.AreEqual(3f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(3f, game.OtherPuppet.Model.Speed);
            Assert.AreEqual(4, seen.Count);
            Assert.AreEqual((0f, 0f), seen[0]);
            Assert.AreEqual((0f, 1f), seen[1]);
            Assert.AreEqual((1f, 9f), seen[2]);
            Assert.AreEqual((1f, 3f), seen[3]);
        }

        [Test]
        public void ABadDeltaFromTheOwnerAsksForItsFullStateAndLaterDeltasWaitForIt()
        {
            var game = new Game();
            game.SpawnOwned();
            game.OwnerPuppet.Speed = 1f;
            game.Tick(2);
            Assert.IsFalse(game.ServerPuppet.StateSlot.AwaitingFull);

            var runsPastTheBase = new byte[202];
            runsPastTheBase[1] = 200;
            game.SendDelta(game.Owner, runsPastTheBase);
            game.Deliver();

            Assert.IsTrue(game.ServerPuppet.StateSlot.AwaitingFull);
            game.SendDelta(game.Owner, new byte[] { 4, 1, 0x40 });
            game.Deliver();
            Assert.AreEqual(1f, game.ServerPuppet.Model.Speed);

            game.Tick(2);

            Assert.IsFalse(game.ServerPuppet.StateSlot.AwaitingFull);
            Assert.AreEqual(1f, game.ServerPuppet.Model.Speed);
            game.OwnerPuppet.Speed = 2f;
            game.Tick(2);
            Assert.AreEqual(2f, game.OtherPuppet.Model.Speed);
        }

        [Test]
        public void AStateFromAPeerThatIsNotTheOwnerIsDropped()
        {
            var game = new Game();
            game.SpawnOwned();

            game.SendFull(game.Other, 8f);
            game.Tick(3);

            Assert.AreEqual(0f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(0f, game.OtherPuppet.Model.Speed);
        }

        [Test]
        public void ChangingTheOwnerHandsTheStateToTheNewOwnerAndTheOldOneGetsTheFullState()
        {
            var game = new Game();
            game.SpawnOwned();
            game.OwnerPuppet.Speed = 2f;
            game.Tick(3);

            Assert.IsTrue(game.Server.ChangeOwner(game.Entity, game.Other.PeerId));
            game.Tick(3);

            Assert.IsFalse(game.OwnerPuppet.State.OwnerSending);
            Assert.IsTrue(game.OtherPuppet.State.OwnerSending);
            Assert.AreEqual(2f, game.OwnerPuppet.Model.Speed);
            Assert.AreEqual(game.Other.PeerId, game.ServerPuppet.StateSlot.DrivenBy);

            game.SendFull(game.Owner, 8f);
            game.OtherPuppet.Speed = 5f;
            game.Tick(3);

            Assert.AreEqual(5f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(5f, game.OwnerPuppet.Model.Speed);

            Assert.IsTrue(game.Server.ChangeOwner(game.Entity, 0));
            game.ServerPuppet.Speed = 6f;
            game.Tick(3);

            Assert.IsFalse(game.ServerPuppet.State.OwnerDriven);
            Assert.IsFalse(game.OtherPuppet.State.OwnerSending);
            Assert.AreEqual(6f, game.OwnerPuppet.Model.Speed);
            Assert.AreEqual(6f, game.OtherPuppet.Model.Speed);
        }

        [Test]
        public void TurningTheModeOffAtRunTimeGivesTheStateBackToTheServer()
        {
            var game = new Game { OwnerAuthority = false };
            game.SpawnOwned();

            Assert.IsFalse(game.OwnerPuppet.State.OwnerSending);
            game.ServerPuppet.State.OwnerAuthority = true;
            game.Tick(3);
            Assert.IsTrue(game.OwnerPuppet.State.OwnerSending);
            game.OwnerPuppet.Speed = 4f;
            game.Tick(3);
            Assert.AreEqual(4f, game.OtherPuppet.Model.Speed);

            game.ServerPuppet.State.OwnerAuthority = false;
            game.ServerPuppet.Speed = 7f;
            game.OwnerPuppet.Speed = 8f;
            game.Tick(3);

            Assert.IsFalse(game.OwnerPuppet.State.OwnerSending);
            Assert.IsFalse(game.ServerPuppet.State.OwnerDriven);
            Assert.AreEqual(7f, game.ServerPuppet.Model.Speed);
            Assert.AreEqual(7f, game.OwnerPuppet.Model.Speed);
            Assert.AreEqual(7f, game.OtherPuppet.Model.Speed);
        }

        [Test]
        public void OwnerAuthorityIsSetOnTheServerAndOnlyForAnAnimatorState()
        {
            var game = new Game();
            game.SpawnOwned();

            Assert.Throws<InvalidOperationException>(() => game.OwnerPuppet.State.OwnerAuthority = false);
            Assert.Throws<InvalidOperationException>(() => new Plain(state => state.OwnerAuthority = true).RegisterNow());
            Assert.Throws<InvalidOperationException>(() => new Plain(state =>
            {
                state.Use(TransformAuthorityNetAdapter.Instance, new TransformAuthority());
                state.OwnerAuthority = true;
            }).RegisterNow());
            Assert.Throws<InvalidOperationException>(() => new Plain(state =>
            {
                state.Use(TransformAuthorityNetAdapter.Instance, new TransformAuthority());
                state.OwnerStateFilter = (accepted, incoming) => true;
            }).RegisterNow());
        }

        private sealed class Game
        {
            public readonly ServerSession ServerSession;
            public readonly ServerEntities Server;
            public readonly Side Owner;
            public readonly Side Other;
            public readonly Puppet ServerPuppet;
            public readonly Puppet OwnerPuppet;
            public readonly Puppet OtherPuppet;
            public readonly ClientEntitiesTest.FakeEntity Entity;
            private readonly LoopbackListener listener;
            private TimeSpan now;
            private uint tick;

            public Game()
            {
                var log = new NetworkLog(exception => throw exception, message => { });
                var dispatcher = new MessageDispatcher(TestObjects.Schema());
                ServerSession = new ServerSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(TestObjects.Channels()));
                var objects = new ServerObjects(ServerSession, TestObjects.Protocol(TestObjects.Channels()), objectId => Server.ReadSpawnData(objectId));
                var clock = new ServerClock(ServerSession, TestObjects.ClockProtocol());
                var inputs = new ServerInputs(ServerSession, objects, TestObjects.InputProtocol(), clock);
                Server = new ServerEntities(this, ServerSession, objects, inputs, dispatcher, TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), TestObjects.InputProtocol(), TestObjects.TransformProtocol(TestObjects.Channels()), new RpcMessageIds(), new ClientEntitiesTest.FakeServerBackend(), log);
                listener = new LoopbackListener(8);
                ServerSession.Start(listener);
                OwnerPuppet = new Puppet("owner");
                OtherPuppet = new Puppet("other");
                Owner = new Side(listener, now, log, OwnerPuppet);
                Run(20);
                Other = new Side(listener, now, log, OtherPuppet);
                Run(20);
                ServerPuppet = new Puppet("server");
                Entity = new ClientEntitiesTest.FakeEntity(PrefabId, ServerPuppet);
            }

            public bool OwnerAuthority { get; set; } = true;

            public void SpawnOwned()
            {
                ServerPuppet.InitialAuthority = OwnerAuthority;
                Server.Spawn(Entity, Owner.PeerId);
                Tick(3);
            }

            public void Tick(int ticks)
            {
                for (int index = 0; index < ticks; index++)
                {
                    tick++;
                    Server.SyncStates(tick);
                    Server.SyncTransforms(tick);
                    Owner.Entities.SyncOwnerStates();
                    Other.Entities.SyncOwnerStates();
                    Run(3);
                }
            }

            public void SendFull(Side side, float speed)
            {
                var state = new AnimatorState { Speed = speed, Floats = { 0f } };
                side.Session.SendToObject(TestObjects.AnimatorStateId, Entity.Record.ObjectId, 0, AnimatorStateNetAdapter.Instance.Encode(state).Span);
            }

            public void SendDelta(Side side, byte[] data)
            {
                var delta = new StateDelta { Data = data };
                side.Session.SendToObject(TestObjects.StateDeltaId, Entity.Record.ObjectId, 0, StateDeltaNetAdapter.Instance.Encode(delta).Span);
            }

            public void Deliver() => Run(3);

            private void Run(int steps)
            {
                for (int step = 0; step < steps; step++)
                {
                    now += TimeSpan.FromMilliseconds(16);
                    ServerSession.Tick(now);
                    Owner?.Session.Tick(now);
                    Other?.Session.Tick(now);
                    ServerSession.Flush();
                    Owner?.Session.Flush();
                    Other?.Session.Flush();
                }
            }
        }

        private sealed class Side
        {
            public readonly ClientSession Session;
            public readonly ClientObjects Objects;
            public readonly ClientEntities Entities;

            public Side(LoopbackListener listener, TimeSpan now, NetworkLog log, Puppet puppet)
            {
                var backend = new ClientEntitiesTest.FakeClientBackend(new List<string>()) { CreateBehaviour = () => puppet };
                var dispatcher = new MessageDispatcher(TestObjects.Schema());
                Session = new ClientSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(TestObjects.Channels()));
                Entities = new ClientEntities(this, Session, dispatcher, TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), TestObjects.TransformProtocol(TestObjects.Channels()), new RpcMessageIds(), null, backend, log);
                Objects = new ClientObjects(Session, TestObjects.Protocol(TestObjects.Channels()), Entities);
                Entities.Attach(Objects);
                Session.Start(listener.Connect(), now);
            }

            public ulong PeerId => Objects.LocalPeerId;
        }

        private sealed class Puppet : ClientEntitiesTest.RecordingBehaviour
        {
            public Puppet(string name)
                : base(name, new List<string>())
            {
            }

            public AnimatorState Model { get; } = new AnimatorState { Floats = { 0f } };

            public NetworkState State { get; private set; }

            public bool InitialAuthority { get; set; }

            public AnimatorStateFilter Filter { get; set; }

            public float Speed { get; set; }

            public float Blend { get; set; }

            public int Changes { get; private set; }

            public int Reads { get; private set; }

            public float PreviousSpeed { get; private set; }

            internal override void PrepareState()
            {
                Reads++;
                Model.Speed = Speed;
                Model.Floats[0] = Blend;
            }

            protected override void OnRegisterState(NetworkState state)
            {
                state.Use(state.Protocol.AnimatorCodec, Model, previous =>
                {
                    Changes++;
                    PreviousSpeed = previous.Speed;
                    Speed = Model.Speed;
                    Blend = Model.Floats[0];
                });
                State = state;
                state.OwnerStateFilter = Filter;
                if (InitialAuthority)
                {
                    state.OwnerAuthority = true;
                }
            }
        }

        private sealed class Plain : EntityBehaviour
        {
            private readonly Action<NetworkState> register;

            public Plain(Action<NetworkState> register)
            {
                this.register = register;
            }

            public void RegisterNow() => Register(new RpcMessageIds(), TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), new InputRules());

            protected override void OnRegisterState(NetworkState state) => register(state);
        }
    }
}
