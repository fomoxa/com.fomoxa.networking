using System;
using System.Collections.Generic;
using System.Numerics;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class LagCompensationTest
    {
        private const uint PrefabId = 0xB7;

        [Test]
        public void ARewindPosesTheTargetsAtTheViewTickAndClearsThemAfterTheCallback()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(10);

            Vector3? seen = null;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 7.5, () => seen = target.QueryPosition);

            Assert.AreEqual(new Vector3(7.5f, 0f, 0f), seen);
            Assert.IsNull(target.QueryPosition);
            Assert.AreEqual(1, target.Clears);
        }

        [Test]
        public void TheRotationIsInterpolatedSphericallyBetweenTwoTicks()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(4);

            Quaternion? seen = null;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 2.5, () => seen = target.QueryRotation);

            Quaternion expected = Quaternion.Slerp(PoseTarget.RotationAt(2), PoseTarget.RotationAt(3), 0.5f);
            Assert.AreEqual(expected.W, seen.Value.W, 1e-5f);
            Assert.AreEqual(expected.Y, seen.Value.Y, 1e-5f);
        }

        [Test]
        public void TheInterpolationTicksOfTheObjectTransformAreSubtracted()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId, interpolationTicks: 3);
            game.Tick(10);

            Vector3? seen = null;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 8.25, () => seen = target.QueryPosition);

            Assert.AreEqual(5.25f, seen.Value.X, 1e-5f);
        }

        [Test]
        public void AViewTickPastTheNewestTickUsesTheNewestPose()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(5);

            Vector3? seen = null;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 40, () => seen = target.QueryPosition);

            Assert.AreEqual(5f, seen.Value.X);
        }

        [Test]
        public void ATickOlderThanAFullHistoryUsesTheOldestPose()
        {
            var game = new Game();
            game.Server.RewindHistory.Capacity = 4;
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(10);

            Vector3? seen = null;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 1, () => seen = target.QueryPosition);

            Assert.AreEqual(7f, seen.Value.X);
        }

        [Test]
        public void AnObjectSpawnedAfterTheViewTickIsNotRewound()
        {
            var game = new Game();
            game.Tick(6);
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(4);

            bool called = false;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 3, () =>
            {
                called = true;
                Assert.IsNull(target.QueryPosition);
            });

            Assert.IsTrue(called);
            Assert.AreEqual(0, target.Clears);
        }

        [Test]
        public void TheObjectOfThePeerItselfIsNotRewound()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Other.PeerId);
            game.Tick(10);

            game.Server.RewindHistory.Rewind(game.Other.PeerId, 5, () => Assert.IsNull(target.QueryPosition));
            game.Server.RewindHistory.Rewind(game.Owner.PeerId, 5, () => Assert.AreEqual(5f, target.QueryPosition.Value.X));
        }

        [Test]
        public void AnObjectThePeerDoesNotObserveIsNotRewound()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId, visibility: NetworkVisibility.OwnerOnly);
            game.Tick(10);

            Assert.IsFalse(game.Server.Objects.IsObserver(game.Entity.Record.ObjectId, game.Other.PeerId));
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 5, () => Assert.IsNull(target.QueryPosition));
        }

        [Test]
        public void AnObjectWithoutLagCompensationHasNoHistory()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId, lagCompensated: false);
            game.Tick(10);

            Assert.AreEqual(0, game.Server.RewindHistory.HistoryCount);
            Assert.AreEqual(0, game.Entity.RewindCollections);
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 5, () => Assert.IsNull(target.QueryPosition));
        }

        [Test]
        public void TheHistoryOfADespawnedObjectIsDropped()
        {
            var game = new Game();
            game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(3);
            Assert.AreEqual(1, game.Server.RewindHistory.HistoryCount);

            game.Server.Despawn(game.Entity);
            game.Tick(1);

            Assert.AreEqual(0, game.Server.RewindHistory.HistoryCount);
        }

        [Test]
        public void ANestedRewindThrowsAndAnExceptionInTheCallbackStillClearsThePoses()
        {
            var game = new Game();
            PoseTarget target = game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(5);

            Assert.Throws<InvalidOperationException>(() =>
                game.Server.RewindHistory.Rewind(game.Other.PeerId, 3, () => game.Server.RewindHistory.Rewind(game.Other.PeerId, 2, () => { })));
            Assert.IsNull(target.QueryPosition);

            Assert.Throws<FormatException>(() => game.Server.RewindHistory.Rewind(game.Other.PeerId, 3, () => throw new FormatException()));
            Assert.IsNull(target.QueryPosition);
            Assert.AreEqual(2, target.Clears);

            bool called = false;
            game.Server.RewindHistory.Rewind(game.Other.PeerId, 3, () => called = true);
            Assert.IsTrue(called);
        }

        [Test]
        public void ThePosedHookRunsOnceAfterPosingAndOnceAfterClearing()
        {
            var game = new Game();
            game.SpawnMoving(ownerId: game.Owner.PeerId);
            game.Tick(5);
            var calls = new List<string>();
            game.Server.RewindHistory.Posed = () => calls.Add("posed");

            game.Server.RewindHistory.Rewind(game.Other.PeerId, 3, () => calls.Add("callback"));

            CollectionAssert.AreEqual(new[] { "posed", "callback", "posed" }, calls);
        }

        [Test]
        public void TheHistoryLengthIsTheConfiguredTimeAtTheTickRate()
        {
            Assert.AreEqual(31, ServerRewind.CapacityFor(TimeSpan.FromSeconds(1), 30));
            Assert.AreEqual(7, ServerRewind.CapacityFor(TimeSpan.FromSeconds(0.1), 60));
            Assert.AreEqual(2, ServerRewind.CapacityFor(TimeSpan.FromMilliseconds(1), 30));
            Assert.Throws<ArgumentOutOfRangeException>(() => new NetworkSettings().LagCompensationHistory = TimeSpan.Zero);
            Assert.AreEqual(TimeSpan.FromSeconds(1), new NetworkSettings().LagCompensationHistory);
        }

        [Test]
        public void TheViewTickIsTheEstimatedServerTickLessHalfTheRoundTrip()
        {
            var clock = new ClockEstimator(new ClockSettings());
            clock.SetTickRate(30);
            TimeSpan sent = TimeSpan.FromSeconds(10);
            TimeSpan received = sent + TimeSpan.FromMilliseconds(100);
            Assert.IsTrue(clock.AddSample(ClockEstimator.ClientTimeOf(sent), 600, ClockProtocol.NoInputLead, received));

            Assert.AreEqual(600, clock.ViewTickAt(received), 0.1);
            Assert.AreEqual(601.5, clock.ViewTickAt(received + TimeSpan.FromMilliseconds(50)), 0.1);
        }

        [Test]
        public void BodyTargetsPoseTheBodyForQueriesOnlyAndTurnThe2DAngle()
        {
            var world = new PhysicsTest.PointWorld();
            BodyHandle handle = world.CreateBody(new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), new Vector3(1, 2, 3), Quaternion.Identity, 1f));
            var target = new BodyRewindTarget(new PhysicsBody(world, handle));
            target.ReadPose(out Vector3 position, out Quaternion rotation);
            Assert.AreEqual(new Vector3(1, 2, 3), position);

            target.SetQueryPose(new Vector3(4, 5, 6), rotation);
            Assert.AreEqual(new Vector3(4, 5, 6), world.QueryPoses[handle.Value].Position);
            Assert.AreEqual(new Vector3(1, 2, 3), world.GetBody(handle).Position);
            target.ClearQueryPose();
            Assert.IsFalse(world.QueryPoses.ContainsKey(handle.Value));

            var world2D = new PhysicsTest.PointWorld2D();
            BodyHandle handle2D = world2D.CreateBody(new BodyDesc2D(BodyKind.Dynamic, BodyShape2D.Circle(0.5f), new Vector2(1, 2), 0.5f, 1f));
            var target2D = new BodyRewindTarget2D(new PhysicsBody2D(world2D, handle2D));
            target2D.ReadPose(out Vector3 position2D, out Quaternion rotation2D);
            Assert.AreEqual(new Vector3(1, 2, 0), position2D);
            target2D.SetQueryPose(new Vector3(3, 4, 9), rotation2D);
            Assert.AreEqual(new Vector2(3, 4), world2D.QueryPoses[handle2D.Value].Position);
            Assert.AreEqual(0.5f, world2D.QueryPoses[handle2D.Value].Rotation, 1e-5f);
        }

        private sealed class Game
        {
            public readonly ServerSession ServerSession;
            public readonly ServerEntities Server;
            public readonly Side Owner;
            public readonly Side Other;
            public ClientEntitiesTest.FakeEntity Entity;
            private readonly List<PoseTarget> moving = new List<PoseTarget>();
            private readonly LoopbackListener listener;
            private TimeSpan now;
            private uint tick;

            public Game()
            {
                var log = new NetworkLog(exception => throw exception, message => { });
                var dispatcher = new MessageDispatcher(BundleFixture.TestObjects.Schema());
                ServerSession = new ServerSession(BundleFixture.TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(BundleFixture.TestObjects.Channels()));
                var objects = new ServerObjects(ServerSession, BundleFixture.TestObjects.Protocol(BundleFixture.TestObjects.Channels()), objectId => Server.ReadSpawnData(objectId));
                var clock = new ServerClock(ServerSession, BundleFixture.TestObjects.ClockProtocol());
                var inputs = new ServerInputs(ServerSession, objects, BundleFixture.TestObjects.InputProtocol(), clock);
                Server = new ServerEntities(this, ServerSession, objects, inputs, dispatcher, BundleFixture.TestObjects.Channels(), BundleFixture.TestObjects.StateProtocol(BundleFixture.TestObjects.Channels()), BundleFixture.TestObjects.InputProtocol(), BundleFixture.TestObjects.TransformProtocol(BundleFixture.TestObjects.Channels()), new RpcMessageIds(), new ClientEntitiesTest.FakeServerBackend(), log);
                listener = new LoopbackListener(8);
                ServerSession.Start(listener);
                Owner = new Side(listener, now, log);
                Run(20);
                Other = new Side(listener, now, log);
                Run(20);
            }

            public PoseTarget SpawnMoving(ulong ownerId, int interpolationTicks = -1, NetworkVisibility visibility = NetworkVisibility.Rule, bool lagCompensated = true)
            {
                var behaviour = new ClientEntitiesTest.RecordingBehaviour("server", new List<string>());
                if (interpolationTicks >= 0)
                {
                    var sync = new TransformSync(new TransformSyncSettings(true, true, false, 0f, 0f, 0f)) { InterpolationTicks = interpolationTicks };
                    behaviour.SetTransform(sync, new StillSource(), new IgnoredReceiver(), TransformTarget.Source);
                }

                Entity = new ClientEntitiesTest.FakeEntity(PrefabId, behaviour) { Visibility = visibility, LagCompensated = lagCompensated };
                var target = new PoseTarget();
                Entity.RewindTargets.Add(target);
                moving.Add(target);
                target.MoveTo(tick);
                Server.Spawn(Entity, ownerId);
                return target;
            }

            public void Tick(int ticks)
            {
                for (int index = 0; index < ticks; index++)
                {
                    tick++;
                    foreach (PoseTarget target in moving)
                    {
                        target.MoveTo(tick);
                    }

                    Server.SyncStates(tick);
                    Server.SyncTransforms(tick);
                    Server.RewindHistory.Record(tick);
                    Run(3);
                }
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

            public Side(LoopbackListener listener, TimeSpan now, NetworkLog log)
            {
                var backend = new ClientEntitiesTest.FakeClientBackend(new List<string>());
                var dispatcher = new MessageDispatcher(BundleFixture.TestObjects.Schema());
                Session = new ClientSession(BundleFixture.TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(BundleFixture.TestObjects.Channels()));
                Entities = new ClientEntities(this, Session, dispatcher, BundleFixture.TestObjects.Channels(), BundleFixture.TestObjects.StateProtocol(BundleFixture.TestObjects.Channels()), BundleFixture.TestObjects.TransformProtocol(BundleFixture.TestObjects.Channels()), new RpcMessageIds(), null, backend, log);
                Objects = new ClientObjects(Session, BundleFixture.TestObjects.Protocol(BundleFixture.TestObjects.Channels()), Entities);
                Entities.Attach(Objects);
                Session.Start(listener.Connect(), now);
            }

            public ulong PeerId => Objects.LocalPeerId;
        }

        private sealed class PoseTarget : IRewindTarget
        {
            private Vector3 position;
            private Quaternion rotation = Quaternion.Identity;

            public Vector3? QueryPosition { get; private set; }

            public Quaternion? QueryRotation { get; private set; }

            public int Clears { get; private set; }

            public static Quaternion RotationAt(uint tick) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, tick * 0.3f);

            public void MoveTo(uint tick)
            {
                position = new Vector3(tick, 0f, 0f);
                rotation = RotationAt(tick);
            }

            public void ReadPose(out Vector3 position, out Quaternion rotation)
            {
                position = this.position;
                rotation = this.rotation;
            }

            public void SetQueryPose(Vector3 position, Quaternion rotation)
            {
                QueryPosition = position;
                QueryRotation = rotation;
            }

            public void ClearQueryPose()
            {
                QueryPosition = null;
                QueryRotation = null;
                Clears++;
            }
        }

        private sealed class StillSource : ITransformSource
        {
            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                localPosition = Vector3.Zero;
                localRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }
        }

        private sealed class IgnoredReceiver : ITransformReceiver
        {
            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample)
            {
            }
        }
    }
}
