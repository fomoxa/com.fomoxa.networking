using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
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
    public sealed class OwnerTransformTest
    {
        private const uint PrefabId = 0xA1;

        [Test]
        public void TheOwnerSendsItsTransformAndTheServerForwardsItToTheOthersOnly()
        {
            var game = new Game();
            game.SpawnOwned();

            Assert.IsTrue(game.OwnerGlider.Sync.OwnerSending);
            Assert.IsFalse(game.OtherGlider.Sync.OwnerSending);
            int ownerReceived = game.OwnerGlider.Received.Count;
            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(3);

            Assert.AreEqual(new Vector3(1f, 0f, 0f), game.ServerGlider.Position);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), game.OtherGlider.Position);
            Assert.AreEqual(ownerReceived, game.OwnerGlider.Received.Count);
        }

        [Test]
        public void TheServerShowsTheOwnerOwnerInterpolationTicksBehindItsNewestSample()
        {
            Assert.AreEqual(1, new TransformSync(Glider.Defaults).OwnerInterpolationTicks);
            Assert.Throws<ArgumentOutOfRangeException>(() => new TransformSync(Glider.Defaults).OwnerInterpolationTicks = -1);
            foreach ((int delay, float shown) in new[] { (2, 2f), (0, 4f) })
            {
                var game = new Game();
                game.ServerGlider.Sync.OwnerInterpolationTicks = delay;
                game.SpawnOwned();

                for (int step = 1; step <= 4; step++)
                {
                    game.OwnerGlider.Position = new Vector3(step, 0f, 0f);
                    game.Tick(1);
                }

                game.Tick(1);
                Assert.AreEqual(shown, game.ServerGlider.Position.X, $"delay {delay}");
            }
        }

        [Test]
        public void ASampleFromAPeerThatIsNotTheOwnerIsDropped()
        {
            var game = new Game();
            game.SpawnOwned();

            game.SendUpdate(game.Other, game.ServerGlider.Sync.UpstreamGeneration, 100, new Vector3(9f, 0f, 0f));
            game.SendUpdate(game.Owner, (byte)(game.ServerGlider.Sync.UpstreamGeneration + 2), 100, new Vector3(8f, 0f, 0f));
            game.Tick(3);

            Assert.AreEqual(Vector3.Zero, game.ServerGlider.Position);
        }

        [Test]
        public void TheFilterSeesTheLastAcceptedSampleAndTheOwnerTicksBetweenAndCanDropASample()
        {
            var game = new Game();
            var seen = new List<(TransformSample Accepted, TransformSample Incoming, uint Ticks)>();
            game.ServerGlider.Sync.OwnerInterpolationTicks = 0;
            game.ServerGlider.Sync.OwnerSampleFilter = (in TransformSample accepted, in TransformSample incoming, uint ticks) =>
            {
                seen.Add((accepted, incoming, ticks));
                return incoming.LocalPosition.X < 5f;
            };
            game.SpawnOwned();

            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(1);
            game.OwnerGlider.Position = new Vector3(2f, 0f, 0f);
            game.Tick(1);
            game.OwnerGlider.Position = new Vector3(10f, 0f, 0f);
            game.Tick(4);

            Assert.AreEqual(4, seen.Count);
            Assert.AreEqual(Vector3.Zero, seen[0].Accepted.LocalPosition);
            Assert.AreEqual(0u, seen[0].Ticks);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), seen[1].Accepted.LocalPosition);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), seen[1].Incoming.LocalPosition);
            Assert.AreEqual(1u, seen[1].Ticks);
            Assert.AreEqual(seen[1].Accepted.Tick + 1, seen[1].Incoming.Tick);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), seen[2].Accepted.LocalPosition);
            Assert.IsTrue(seen[3].Incoming.Settle);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), seen[3].Accepted.LocalPosition);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), game.ServerGlider.Position);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), game.OtherGlider.Position);
        }

        [Test]
        public void TeleportOnTheServerCorrectsTheOwnerAndDropsTheSamplesOfItsOldGeneration()
        {
            var game = new Game();
            game.SpawnOwned();
            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(3);
            byte upstream = game.ServerGlider.Sync.UpstreamGeneration;

            game.ServerGlider.Position = new Vector3(50f, 0f, 0f);
            game.ServerGlider.Sync.Teleport();
            game.OwnerGlider.Position = new Vector3(3f, 0f, 0f);
            game.Tick(4);

            Assert.AreEqual(new Vector3(50f, 0f, 0f), game.OwnerGlider.Position);
            Assert.AreEqual((byte)(upstream + 1), game.OwnerGlider.Sync.OwnerGeneration);
            Assert.AreEqual((byte)(upstream + 1), game.ServerGlider.Sync.UpstreamGeneration);
            Assert.AreEqual(new Vector3(50f, 0f, 0f), game.ServerGlider.Position);
            Assert.AreEqual(new Vector3(50f, 0f, 0f), game.OtherGlider.Position);
            Assert.IsFalse(game.OtherGlider.Received.Exists(sample => sample.LocalPosition.X == 3f));

            game.OwnerGlider.Position = new Vector3(51f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(51f, 0f, 0f), game.ServerGlider.Position);
        }

        [Test]
        public void TeleportOnTheOwnerAppliesAtOnceAndTheServerTeleportsTheOthers()
        {
            var game = new Game();
            game.ServerGlider.Sync.OwnerInterpolationTicks = 3;
            game.SpawnOwned();
            int ownerReceived = game.OwnerGlider.Received.Count;
            byte upstream = game.ServerGlider.Sync.UpstreamGeneration;

            game.OwnerGlider.Position = new Vector3(100f, 0f, 0f);
            game.OwnerGlider.Sync.Teleport();
            game.Tick(3);

            Assert.AreEqual(new Vector3(100f, 0f, 0f), game.ServerGlider.Position);
            Assert.AreEqual((byte)(upstream + 1), game.ServerGlider.Sync.UpstreamGeneration);
            Assert.AreEqual(1, game.ServerGlider.Sync.Generation);
            TransformSample last = game.OtherGlider.Received[game.OtherGlider.Received.Count - 1];
            Assert.IsTrue(last.Settle);
            Assert.AreEqual(1, last.Generation);
            Assert.AreEqual(new Vector3(100f, 0f, 0f), last.LocalPosition);
            Assert.AreEqual(ownerReceived, game.OwnerGlider.Received.Count);
        }

        [Test]
        public void ChangingTheOwnerMovesTheStreamToTheNewOwner()
        {
            var game = new Game();
            game.SpawnOwned();
            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(3);

            Assert.IsTrue(game.Server.ChangeOwner(game.Entity, game.Other.PeerId));
            game.Tick(3);
            Assert.IsFalse(game.OwnerGlider.Sync.OwnerSending);
            Assert.IsTrue(game.OtherGlider.Sync.OwnerSending);
            Assert.AreEqual(1, game.ServerGlider.Sync.Generation);

            game.OwnerGlider.Position = new Vector3(7f, 0f, 0f);
            game.OtherGlider.Position = new Vector3(9f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(9f, 0f, 0f), game.ServerGlider.Position);
            Assert.AreEqual(new Vector3(9f, 0f, 0f), game.OwnerGlider.Position);

            Assert.IsTrue(game.Server.ChangeOwner(game.Entity, 0));
            game.Tick(3);
            Assert.IsFalse(game.OtherGlider.Sync.OwnerSending);
            Assert.IsFalse(game.ServerGlider.Sync.OwnerDriven);
            game.OtherGlider.Position = new Vector3(4f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(9f, 0f, 0f), game.ServerGlider.Position);
        }

        [Test]
        public void TurningOwnerAuthorityOffStopsTheOwnerAndSendsItASettle()
        {
            var game = new Game();
            game.SpawnOwned();
            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(3);
            int ownerReceived = game.OwnerGlider.Received.Count;

            game.ServerGlider.Sync.OwnerAuthority = false;
            game.Tick(3);
            Assert.IsFalse(game.OwnerGlider.Sync.OwnerSending);
            Assert.AreEqual(ownerReceived + 1, game.OwnerGlider.Received.Count);
            Assert.IsTrue(game.OwnerGlider.Received[ownerReceived].Settle);
            Assert.AreEqual(1, game.OwnerGlider.Received[ownerReceived].Generation);

            game.OwnerGlider.Position = new Vector3(6f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), game.ServerGlider.Position);

            game.ServerGlider.Position = new Vector3(2f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), game.OwnerGlider.Position);
        }

        [Test]
        public void TurningOwnerAuthorityOnAtRunTimeStartsTheOwnerAndDropsSamplesOfAnEarlierTurn()
        {
            var game = new Game { OwnerAuthority = false };
            game.SpawnOwned();
            Assert.IsFalse(game.OwnerGlider.Sync.OwnerSending);

            game.ServerGlider.Sync.OwnerAuthority = true;
            game.Tick(3);
            Assert.IsTrue(game.OwnerGlider.Sync.OwnerSending);
            byte firstTurn = game.ServerGlider.Sync.UpstreamGeneration;
            game.OwnerGlider.Position = new Vector3(1f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), game.ServerGlider.Position);

            game.ServerGlider.Sync.OwnerAuthority = false;
            game.Tick(3);
            game.ServerGlider.Sync.OwnerAuthority = true;
            game.Tick(3);
            Assert.AreEqual((byte)(firstTurn + 1), game.ServerGlider.Sync.UpstreamGeneration);
            Assert.AreEqual((byte)(firstTurn + 1), game.OwnerGlider.Sync.OwnerGeneration);

            game.SendUpdate(game.Owner, firstTurn, 1000, new Vector3(30f, 0f, 0f));
            game.Tick(3);
            Assert.AreEqual(new Vector3(1f, 0f, 0f), game.ServerGlider.Position);

            game.OwnerGlider.Position = new Vector3(5f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(5f, 0f, 0f), game.ServerGlider.Position);
        }

        [Test]
        public void AnObjectWithoutAnOwnerKeepsTheServerInCharge()
        {
            var game = new Game();
            game.ServerGlider.Sync.OwnerAuthority = true;
            game.Server.Spawn(game.Entity, 0);
            game.Tick(3);

            Assert.IsFalse(game.ServerGlider.Sync.OwnerDriven);
            Assert.IsFalse(game.OwnerGlider.Sync.OwnerSending);
            game.ServerGlider.Position = new Vector3(3f, 0f, 0f);
            game.Tick(3);
            Assert.AreEqual(new Vector3(3f, 0f, 0f), game.OwnerGlider.Position);
        }

        [Test]
        public void OwnerAuthorityOnAnObjectThatPredictsThrowsAtSpawnAndFromTheSetter()
        {
            var game = new Game();
            game.Server.InputRules = new InputRules { Allowed = true };
            var predicted = new ClientEntitiesTest.FakeEntity(PrefabId, new Predictor(game.ServerCalls), new Glider("server", game.ServerCalls) { OwnerAuthority = true });

            var atSpawn = Assert.Throws<InvalidOperationException>(() => game.Server.Spawn(predicted, game.Owner.PeerId));
            StringAssert.Contains("[NetworkInput] or [NetworkReconcile]", atSpawn.Message);

            var glider = new Glider("server", game.ServerCalls);
            var spawned = new ClientEntitiesTest.FakeEntity(PrefabId, new Predictor(game.ServerCalls), glider);
            game.Server.Spawn(spawned, game.Owner.PeerId);
            Assert.Throws<InvalidOperationException>(() => glider.Sync.OwnerAuthority = true);
            Assert.IsFalse(glider.Sync.OwnerAuthority);
            Assert.IsFalse(glider.Sync.OwnerDriven);
        }

        [Test]
        public void OwnerAuthorityOnASourceThatCannotBeWrittenThrows()
        {
            var game = new Game();
            var readOnly = new ReadOnlyGlider(game.ServerCalls);
            readOnly.Sync.OwnerAuthority = true;
            var entity = new ClientEntitiesTest.FakeEntity(PrefabId, readOnly);

            var thrown = Assert.Throws<InvalidOperationException>(() => game.Server.Spawn(entity, game.Owner.PeerId));
            StringAssert.Contains(nameof(ITransformWriter), thrown.Message);

            var pose = new PoseGlider(game.ServerCalls);
            pose.Sync.OwnerAuthority = true;
            var fakePose = new ClientEntitiesTest.FakeEntity(PrefabId, pose);
            StringAssert.Contains(nameof(ITransformWriter), Assert.Throws<InvalidOperationException>(() => game.Server.Spawn(fakePose, game.Owner.PeerId)).Message);
        }

        [Test]
        public void OwnerAuthorityIsSetOnTheServer()
        {
            var game = new Game();
            game.SpawnOwned();

            Assert.Throws<InvalidOperationException>(() => game.OtherGlider.Sync.OwnerAuthority = true);
            Assert.Throws<InvalidOperationException>(() => game.OtherGlider.Sync.OwnerAuthority = false);
            Assert.Throws<InvalidOperationException>(() => game.OwnerGlider.Sync.OwnerAuthority = false);
            Assert.IsFalse(game.OtherGlider.Sync.OwnerAuthority);
        }

        private sealed class Game
        {
            public readonly List<string> ServerCalls = new List<string>();
            public readonly ServerSession ServerSession;
            public readonly ServerEntities Server;
            public readonly Side Owner;
            public readonly Side Other;
            public readonly Glider ServerGlider;
            public readonly Glider OwnerGlider;
            public readonly Glider OtherGlider;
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
                OwnerGlider = new Glider("owner", new List<string>());
                OtherGlider = new Glider("other", new List<string>());
                Owner = new Side(listener, now, log, OwnerGlider);
                Run(20);
                Other = new Side(listener, now, log, OtherGlider);
                Run(20);
                ServerGlider = new Glider("server", ServerCalls);
                Entity = new ClientEntitiesTest.FakeEntity(PrefabId, ServerGlider);
            }

            public bool OwnerAuthority { get; set; } = true;

            public void SpawnOwned()
            {
                ServerGlider.Sync.OwnerAuthority = OwnerAuthority;
                Server.Spawn(Entity, Owner.PeerId);
                Tick(3);
            }

            public void Tick(int ticks)
            {
                for (int index = 0; index < ticks; index++)
                {
                    tick++;
                    Server.ApplyOwnerTransforms();
                    Server.SyncTransforms(tick);
                    Owner.Entities.SyncOwnerTransforms();
                    Other.Entities.SyncOwnerTransforms();
                    Run(3);
                }
            }

            public void SendUpdate(Side side, byte generation, uint ownerTick, Vector3 position)
            {
                var update = new TransformUpdate { Tick = ownerTick, Mask = SpawnTransform.PositionBit, Generation = generation };
                update.Values.Add(position.X);
                update.Values.Add(position.Y);
                update.Values.Add(position.Z);
                side.Session.SendToObject(TestObjects.TransformUpdateId, Entity.Record.ObjectId, 0, TransformUpdateNetAdapter.Instance.Encode(update).Span);
            }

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

            public Side(LoopbackListener listener, TimeSpan now, NetworkLog log, Glider glider)
            {
                var backend = new ClientEntitiesTest.FakeClientBackend(new List<string>()) { CreateBehaviour = () => glider };
                var dispatcher = new MessageDispatcher(TestObjects.Schema());
                Session = new ClientSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(TestObjects.Channels()));
                Entities = new ClientEntities(this, Session, dispatcher, TestObjects.Channels(), TestObjects.StateProtocol(TestObjects.Channels()), TestObjects.TransformProtocol(TestObjects.Channels()), new RpcMessageIds(), null, backend, log);
                Objects = new ClientObjects(Session, TestObjects.Protocol(TestObjects.Channels()), Entities);
                Entities.Attach(Objects);
                Session.Start(listener.Connect(), now);
            }

            public ulong PeerId => Objects.LocalPeerId;
        }

        private sealed class Glider : ClientEntitiesTest.RecordingBehaviour, ITransformSource, ITransformWriter, ITransformReceiver
        {
            public static readonly TransformSyncSettings Defaults = new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f);

            public Glider(string name, List<string> calls)
                : base(name, calls)
            {
                Sync = new TransformSync(Defaults);
                SyncTransform(Sync, this, this);
            }

            public TransformSync Sync { get; }

            public bool OwnerAuthority
            {
                set => Sync.OwnerAuthority = value;
            }

            public Vector3 Position { get; set; }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                localPosition = Position;
                localRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void WriteLocal(in Vector3 localPosition, in Quaternion localRotation, in Vector3 localScale) => Position = localPosition;

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample)
            {
                Received.Add(sample);
                Position = sample.LocalPosition;
            }
        }

        private sealed class ReadOnlyGlider : ClientEntitiesTest.RecordingBehaviour, ITransformSource, ITransformReceiver
        {
            public ReadOnlyGlider(List<string> calls)
                : base("read only", calls)
            {
                Sync = new TransformSync(Glider.Defaults);
                SyncTransform(Sync, this, this);
            }

            public TransformSync Sync { get; }

            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                localPosition = Vector3.Zero;
                localRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample)
            {
            }
        }

        private sealed class PoseGlider : ClientEntitiesTest.RecordingBehaviour, ITransformReceiver
        {
            public PoseGlider(List<string> calls)
                : base("pose", calls)
            {
                Sync = new TransformSync(Glider.Defaults);
                SyncTransform(Sync, this);
            }

            public TransformSync Sync { get; }

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample)
            {
            }
        }

        private sealed class Predictor : ClientEntitiesTest.RecordingBehaviour
        {
            public Predictor(List<string> calls)
                : base("predictor", calls)
            {
            }

            protected override void OnRegisterInput(NetworkInput input) =>
                input.Use(new ValueCodec(0xC0DE0101), value => value.Number = 1, (value, context) => { });
        }

        private sealed class Value
        {
            public int Number;
        }

        private sealed class ValueCodec : IMessageCodec<Value>
        {
            public ValueCodec(uint messageId)
            {
                MessageId = messageId;
            }

            public uint MessageId { get; }

            public ReadOnlyMemory<byte> Encode(Value value)
            {
                var bytes = new byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(bytes, value.Number);
                return bytes;
            }

            public void Decode(ReadOnlyMemory<byte> payload, ref Value value) =>
                value.Number = BinaryPrimitives.ReadInt32LittleEndian(payload.Span);
        }
    }
}
