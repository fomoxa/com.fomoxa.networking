using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Net.Transports;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class StandalonePhysicsTest
    {
        private const uint BallPrefabId = 0x0000_0B01;
        private const uint BallFingerprint = 0x0000_0BA1;
        private const uint TrackedBallPrefabId = 0x0000_0B02;
        private const uint TrackedBallFingerprint = 0x0000_0BA2;
        private const uint RagdollPrefabId = 0x0000_0B03;
        private const uint RagdollFingerprint = 0x0000_0BA3;
        private const uint CratePrefabId = 0x0000_0B04;
        private const uint CrateFingerprint = 0x0000_0BA4;
        private const uint ArenaSceneId = 0x00A1_E7A0;
        private const ulong CrateId = ((ulong)ArenaSceneId << 32) | 21;
        private const double FrameSeconds = 1.0 / 30;
        private static readonly BodyMotion2D CrateMotion = new BodyMotion2D(BodyLocks2D.Rotation, 1.5f, 0.25f, 0.5f);

        private FomoxaRegistry registry;
        private SceneFiles files;
        private TimeSpan now;
        private NetworkRuntime server;
        private NetworkRuntime client;
        private StandalonePrefabs prefabs;
        private FakePhysicsScenes serverPhysics;
        private FakePhysicsScenes clientPhysics;
        private List<Exception> logged;

        [SetUp]
        public void SetUp()
        {
            registry = TestObjects.Registry();
            files = new SceneFiles();
            prefabs = new StandalonePrefabs();
            prefabs.Register(BallPrefabId, BallFingerprint, () => new BallEntity());
            serverPhysics = new FakePhysicsScenes();
            clientPhysics = new FakePhysicsScenes();
            logged = new List<Exception>();
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
        }

        [Test]
        public void ASceneWithGeometryLoadsIntoThePhysicsOfBothSidesAndItsObjectsGetTheirBodies()
        {
            var file = new SceneFile { SceneId = ArenaSceneId };
            file.Colliders.Add(SceneFileGeometry.ToFile(new ColliderDesc(BodyShape.Box(Vector3.One), Vector3.Zero, Quaternion.Identity, ColliderMaterial.Default, 0, false)));
            file.Objects.Add(Crate(CrateId, new Vector2(4f, 0f), 0.5f));
            files.Add(file);
            Connect();

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId })[0];
            Run(10);

            Assert.AreEqual(1, serverPhysics.Loaded.Count);
            Assert.AreEqual(1, serverPhysics.Loaded[0].Colliders.Count);
            Assert.AreEqual(1, clientPhysics.Loaded.Count);
            var onServer = (StandaloneEntity)server.ServerManager.Spawned[FindObjectId(server, CrateId)];
            var onClient = (StandaloneEntity)client.ClientManager.Spawned[FindObjectId(server, CrateId)];
            Assert.IsTrue(onServer.Body2D.IsValid);
            Assert.IsTrue(onClient.Body2D.IsValid);
            Assert.AreEqual(0.5f, serverPhysics.Created2D[0].Rotation);
            BodyMotion2D motion = serverPhysics.Created2D[0].Motion;
            Assert.AreEqual((BodyLocks2D.Rotation, 1.5f, 0.25f, 0.5f), (motion.Locks, motion.GravityScale, motion.LinearDamping, motion.AngularDamping));
            Assert.AreEqual(new Vector3(4f, 0f, 0f), onServer.Position);
            CollectionAssert.Contains(serverPhysics.Calls, $"load {arena.Id} 0x{ArenaSceneId:X8}");
            CollectionAssert.Contains(clientPhysics.Calls, $"load {arena.Id} 0x{ArenaSceneId:X8}");
            CollectionAssert.Contains(serverPhysics.Calls, $"body2D {arena.Id}");
            CollectionAssert.Contains(clientPhysics.Calls, $"body2D {arena.Id}");
        }

        [Test]
        public void ABootSceneLoadsItsGeometryIntoThePhysicsOfBothSidesAtOnce()
        {
            var file = new SceneFile { SceneId = ArenaSceneId };
            file.Colliders.Add(SceneFileGeometry.ToFile(new ColliderDesc(BodyShape.Box(Vector3.One), Vector3.Zero, Quaternion.Identity, ColliderMaterial.Default, 0, false)));
            files.Add(file);
            var factory = new LoopbackFactory();
            var log = new NetworkLog(logged.Add, message => { });

            server = StandaloneRuntime.Create(registry, new NetworkSettings { PhysicsBackend = PhysicsBackend.Rapier }, factory, prefabs, new StandaloneBehaviours(), files, () => now, log, serverPhysics, new[] { ArenaSceneId });
            client = StandaloneRuntime.Create(registry, new NetworkSettings { PhysicsBackend = PhysicsBackend.Rapier }, factory, prefabs, new StandaloneBehaviours(), files, () => now, log, clientPhysics, new[] { ArenaSceneId });

            CollectionAssert.AreEqual(new[] { $"load 0 0x{ArenaSceneId:X8}" }, serverPhysics.Calls);
            CollectionAssert.AreEqual(new[] { $"load 0 0x{ArenaSceneId:X8}" }, clientPhysics.Calls);
        }

        [Test]
        public void EachInstanceOfOneSceneHasItsOwnWorldAndAnEntityOutsideNetworkScenesUsesTheDefaultWorld()
        {
            var file = new SceneFile { SceneId = ArenaSceneId };
            file.Objects.Add(Crate(CrateId, Vector2.Zero, 0f));
            files.Add(file);
            Connect();
            ulong peer = client.ClientManager.Objects.LocalPeerId;

            NetworkScene red = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            NetworkScene blue = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            Run(10);
            var inRed = new BallEntity { Scene = red };
            var outside = new BallEntity();
            server.ServerManager.Spawn(inRed);
            server.ServerManager.Spawn(outside);
            Run(5);

            foreach (FakePhysicsScenes physics in new[] { serverPhysics, clientPhysics })
            {
                CollectionAssert.IsSubsetOf(new[] { $"load {red.Id} 0x{ArenaSceneId:X8}", $"load {blue.Id} 0x{ArenaSceneId:X8}", $"body2D {red.Id}", $"body2D {blue.Id}", $"body {red.Id}", "body 0" }, physics.Calls);
            }
        }

        [Test]
        public void AMovedEntityGetsItsBodyInTheNewInstanceWithItsMotionAndBothSidesHearOfTheMove()
        {
            var onClient = new List<SceneRecorder>();
            prefabs.Register(TrackedBallPrefabId, TrackedBallFingerprint, () =>
            {
                var created = new SceneRecorder();
                onClient.Add(created);
                return new TrackedBall(created);
            });
            files.Add(new SceneFile { SceneId = ArenaSceneId });
            Connect();
            ulong peer = client.ClientManager.Objects.LocalPeerId;
            NetworkScene red = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            NetworkScene blue = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            Run(10);
            var recorder = new SceneRecorder();
            var ball = new TrackedBall(recorder) { Scene = red, Position = new Vector3(1f, 2f, 3f) };
            server.ServerManager.Spawn(ball);
            Run(5);
            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(0f, 0f, 4f);
            body.AngularVelocity = new Vector3(1f, 0f, 0f);
            BodyState before = ball.Body.State;
            serverPhysics.Calls.Clear();
            clientPhysics.Calls.Clear();

            Assert.IsTrue(server.ServerManager.MoveToScene(ball, blue));

            CollectionAssert.AreEqual(new[] { "remove", $"body {blue.Id}" }, serverPhysics.Calls);
            Assert.AreEqual(blue, ball.Scene);
            Assert.AreEqual(before.Position, ball.Body.Position);
            Assert.AreEqual(before.Velocity, ball.Body.Velocity);
            Assert.AreEqual(before.AngularVelocity, ball.Body.AngularVelocity);
            CollectionAssert.AreEqual(new[] { $"server {red.Id} {blue.Id}" }, recorder.Log);

            Run(5);

            var moved = (StandaloneEntity)client.ClientManager.Spawned[ball.Record.ObjectId];
            Assert.AreEqual(blue, moved.Scene);
            CollectionAssert.IsSubsetOf(new[] { "remove", $"body {blue.Id}" }, clientPhysics.Calls);
            CollectionAssert.AreEqual(new[] { $"client {red.Id} {blue.Id}" }, onClient.Single().Log);
            Assert.IsTrue(server.ServerManager.MoveToScene(ball, blue));
            Assert.AreEqual(1, recorder.Log.Count);
        }

        [Test]
        public void AMovedBodyKeepsTheKindTheServerHoldsItIn()
        {
            RegisterTrackedBalls(() => new OwnedPoseBall());
            files.Add(new SceneFile { SceneId = ArenaSceneId });
            Connect();
            ulong peer = client.ClientManager.Objects.LocalPeerId;
            NetworkScene red = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            NetworkScene blue = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peer }, ScenePhysics.Own);
            Run(10);
            var decider = new OwnedPoseBall();
            decider.Sync.OwnerAuthority = true;
            var ball = new TrackedBall(decider) { Scene = red };
            server.ServerManager.Spawn(ball, peer);
            Run(5);
            Assert.AreEqual(BodyKind.Kinematic, serverPhysics.World.GetKind(ball.Body.Handle));

            server.ServerManager.MoveToScene(ball, blue);

            Assert.AreEqual(BodyKind.Kinematic, serverPhysics.World.GetKind(ball.Body.Handle));
            decider.Sync.OwnerAuthority = false;
            Run(5);
            Assert.AreEqual(BodyKind.Dynamic, serverPhysics.World.GetKind(ball.Body.Handle));
        }

        [Test]
        public void ThePoseOfAnEntityWithABodyIsThePoseOfTheBody()
        {
            Connect();
            var ball = new BallEntity { Position = new Vector3(1f, 2f, 3f) };

            server.ServerManager.Spawn(ball);
            Run(2);
            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(3f, 0f, 0f);
            Run(10);

            Assert.IsTrue(ball.Body.IsValid);
            Assert.Greater(ball.Position.X, 1f);
            Assert.AreEqual(ball.Body.Position, ball.Position);
            ball.Position = new Vector3(-5f, 0f, 0f);
            Assert.AreEqual(new Vector3(-5f, 0f, 0f), ball.Body.Position);
            Assert.IsTrue(((StandaloneEntity)client.ClientManager.Spawned[ball.Record.ObjectId]).Body.IsValid);
        }

        [Test]
        public void AConsoleServerRewindsTheBodyOfALagCompensatedEntityForQueriesOnly()
        {
            Connect();
            var ball = new BallEntity { LagCompensated = true };
            server.ServerManager.Spawn(ball);
            Run(2);
            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(3f, 0f, 0f);
            var poses = new Dictionary<uint, Vector3>();
            for (int frame = 0; frame < 10; frame++)
            {
                Run(1);
                poses[server.TimeManager.Tick] = ball.Body.Position;
            }

            uint viewed = server.TimeManager.Tick - 4;
            ulong peer = client.ClientManager.Objects.LocalPeerId;
            Vector3 present = ball.Body.Position;
            Vector3? queried = null;
            server.ServerManager.Rewind(peer, viewed, () => queried = serverPhysics.World.QueryPoses[ball.Body.Handle.Value].Position);

            Assert.AreEqual(poses[viewed], queried);
            Assert.AreEqual(present, ball.Body.Position);
            Assert.IsEmpty(serverPhysics.World.QueryPoses);
            Assert.AreEqual(server.TimeManager.Tick, client.TimeManager.ViewTick, 1.0);
            Assert.Throws<InvalidOperationException>(() => client.ServerManager.Rewind(peer, viewed, () => { }));
        }

        [Test]
        public void ADespawnedEntityLosesItsBodiesAndKeepsItsLastPose()
        {
            Connect();
            var ball = new BallEntity();
            server.ServerManager.Spawn(ball);
            Run(2);
            PhysicsBody body = ball.Body;
            body.Position = new Vector3(6f, 0f, 0f);

            server.ServerManager.Despawn(ball);
            Run(2);

            Assert.IsFalse(ball.Body.IsValid);
            Assert.AreEqual(new Vector3(6f, 0f, 0f), ball.Position);
            Assert.AreEqual(0, serverPhysics.World.Count);
            Assert.AreEqual(0, clientPhysics.World.Count);
        }

        [Test]
        public void UnloadingASceneUnloadsItsGeometryAndTheBodiesOfItsObjects()
        {
            var file = new SceneFile { SceneId = ArenaSceneId };
            file.Objects.Add(Crate(CrateId, Vector2.Zero, 0f));
            files.Add(file);
            Connect();
            IReadOnlyList<NetworkScene> arena = server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(10);

            server.ServerManager.Scenes.UnloadGlobal(arena);
            Run(10);

            CollectionAssert.Contains(serverPhysics.Calls, $"unload {arena[0].Id}");
            CollectionAssert.Contains(clientPhysics.Calls, $"unload {arena[0].Id}");
            Assert.AreEqual(0, serverPhysics.World2D.Count);
            Assert.AreEqual(0, clientPhysics.World2D.Count);
        }

        [Test]
        public void ThePredictionBackendAsksThePhysicsForWorldsHistoriesAndProxies()
        {
            var physics = new FakePhysicsScenes();
            var prediction = new StandalonePredictionBackend(physics);
            var ball = new BallEntity();
            ball.AttachBodies(physics);
            var worlds = new List<IPhysicsSimulation>();

            prediction.WorldsOf(ball, worlds);
            prediction.PlaceProxy(ball);
            prediction.EndProxy(ball);

            CollectionAssert.AreEqual(new IPhysicsSimulation[] { physics.World }, worlds);
            Assert.AreSame(prediction.HistoryOf(physics.World, 4), physics.HistoryOf(physics.World, 4));
            CollectionAssert.IsSubsetOf(new[] { $"proxy {ball.Body.Handle.Value}", "end proxy" }, physics.Calls);
            Assert.Throws<NotSupportedException>(() => new StandalonePredictionBackend(null).HistoryOf(physics.World, 4));
        }

        [Test]
        public void PhysicsOfAnotherBackendIsRefused()
        {
            var log = new NetworkLog(logged.Add, message => { });

            Assert.Throws<ArgumentException>(() => StandaloneRuntime.Create(registry, new NetworkSettings(), new LoopbackFactory(), prefabs, new StandaloneBehaviours(), files, () => now, log, serverPhysics));
        }

        [Test]
        public void ASceneObjectGetsTheChildBodiesOfItsFileAtTheirPoseInTheEntity()
        {
            var file = new SceneFile { SceneId = ArenaSceneId };
            SceneFileObject crate = Crate(CrateId, new Vector2(4f, 0f), MathF.PI / 2f);
            crate.ChildBodies2D.Add(new SceneFileChildBody2D
            {
                PositionX = 1f,
                Rotation = 0.25f,
                Body = SceneFileGeometry.ToFile(new BodyDesc2D(BodyKind.Dynamic, new[] { new ColliderDesc2D(BodyShape2D.Box(new Vector2(0.5f, 0.25f)), Vector2.Zero, 0f, ColliderMaterial.Default, 0, false) }, Vector2.Zero, 0f, 2f, CrateMotion)),
            });
            crate.ChildBodies.Add(new SceneFileChildBody
            {
                PositionY = 2f,
                RotationW = 1f,
                Body = SceneFileGeometry.ToFile(new BodyDesc(BodyKind.Kinematic, new[] { new ColliderDesc(BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, ColliderMaterial.Default, 0, false) }, Vector3.Zero, Quaternion.Identity, 1f, BodyMotion.Default)),
            });
            file.Objects.Add(crate);
            files.Add(file);
            Connect();

            server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(10);

            var onServer = (StandaloneEntity)server.ServerManager.Spawned[FindObjectId(server, CrateId)];
            Assert.AreEqual(2, onServer.Bodies2D.Count);
            Assert.AreEqual(onServer.Body2D, onServer.Bodies2D[0]);
            Assert.AreEqual(4f, onServer.Bodies2D[1].Position.X, 1e-5f);
            Assert.AreEqual(1f, onServer.Bodies2D[1].Position.Y, 1e-5f);
            Assert.AreEqual((MathF.PI / 2f) + 0.25f, onServer.Bodies2D[1].Rotation, 1e-5f);
            Assert.AreEqual(1, onServer.Bodies.Count);
            AssertNear(new Vector3(2f, 0f, 0f), onServer.Bodies[0].Position);
            Assert.AreEqual(2f, serverPhysics.Created2D[1].Mass);
            var onClient = (StandaloneEntity)client.ClientManager.Spawned[FindObjectId(server, CrateId)];
            Assert.AreEqual(2, onClient.Bodies2D.Count);
        }

        private static SceneFileObject Crate(ulong sceneObjectId, Vector2 position, float angle)
        {
            Quaternion rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);
            return new SceneFileObject
            {
                SceneObjectId = sceneObjectId,
                Fingerprint = 0xC0,
                Pose = new SceneFilePose { PositionX = position.X, PositionY = position.Y, RotationX = rotation.X, RotationY = rotation.Y, RotationZ = rotation.Z, RotationW = rotation.W, ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f },
                Body2D = SceneFileGeometry.ToFile(new BodyDesc2D(BodyKind.Dynamic, new[] { new ColliderDesc2D(BodyShape2D.Circle(0.5f), Vector2.Zero, 0f, ColliderMaterial.Default, 0, false) }, position, angle, 1f, CrateMotion)),
            };
        }

        [Test]
        public void AnEntityWithABodyIsReadOnlyWhileThePhysicsReportsItMoving()
        {
            var physics = new ReportingPhysicsScenes();
            serverPhysics = physics;
            List<List<TransformSample>> onClient = RegisterTrackedBalls(() => new PoseBall());
            Connect();
            var ball = new TrackedBall(new PoseBall());
            server.ServerManager.Spawn(ball);
            Run(5);
            Assert.IsNull(ball.Record.TransformOrderNode);

            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(3f, 0f, 0f);
            Run(5);
            Assert.AreEqual(1, onClient[0].Count);

            physics.Awake.Add(ball);
            Run(5);
            Assert.Greater(onClient[0].Count, 1);
            Assert.IsFalse(onClient[0][onClient[0].Count - 1].Settle);

            body.Velocity = Vector3.Zero;
            physics.Awake.Remove(ball);
            Run(5);
            TransformSample last = onClient[0][onClient[0].Count - 1];
            Assert.IsTrue(last.Settle);
            Assert.AreEqual(ball.Position, last.LocalPosition);
            Assert.IsFalse(ball.Record.TransformQueued);
        }

        [Test]
        public void ABodyWrittenInATickHandlerIsSentInThatTick()
        {
            var physics = new ReportingPhysicsScenes();
            serverPhysics = physics;
            List<List<TransformSample>> onClient = RegisterTrackedBalls(() => new PoseBall());
            Connect();
            var ball = new TrackedBall(new PoseBall());
            server.ServerManager.Spawn(ball);
            Run(5);
            int settled = onClient[0].Count;
            uint writtenAt = 0;
            void Write()
            {
                if (writtenAt == 0)
                {
                    writtenAt = server.TimeManager.Tick;
                    PhysicsBody body = ball.Body;
                    body.Position = new Vector3(2f, 0f, 0f);
                    physics.Written.Add(ball);
                }
            }

            server.TimeManager.OnTick += Write;
            Run(5);
            server.TimeManager.OnTick -= Write;

            Assert.Greater(onClient[0].Count, settled);
            Assert.AreEqual(writtenAt, onClient[0][settled].Tick);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), onClient[0][settled].LocalPosition);
        }

        [Test]
        public void WithoutMotionReportsAnEntityWithABodyIsReadEveryTick()
        {
            List<List<TransformSample>> onClient = RegisterTrackedBalls(() => new PoseBall());
            Connect();
            var ball = new TrackedBall(new PoseBall());
            server.ServerManager.Spawn(ball);
            Run(5);
            Assert.IsNotNull(ball.Record.TransformOrderNode);

            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(3f, 0f, 0f);
            Run(5);

            Assert.Greater(onClient[0].Count, 1);
        }

        [Test]
        public void ABodyRootThatSyncsScaleIsReadEveryTick()
        {
            var physics = new ReportingPhysicsScenes();
            serverPhysics = physics;
            List<List<TransformSample>> onClient = RegisterTrackedBalls(() => new RootFollower(false));
            Connect();
            var follower = new RootFollower(false);
            var ball = new TrackedBall(follower);
            server.ServerManager.Spawn(ball);
            Run(5);
            Assert.IsNull(ball.Record.TransformOrderNode);
            follower.Scale = new Vector3(2f, 2f, 2f);
            Run(5);
            Assert.AreEqual(1, onClient[0].Count);

            follower.Sync.Settings = new TransformSyncSettings(true, true, true, 0.01f, 0.1f, 0.01f);
            Run(5);

            Assert.IsNotNull(ball.Record.TransformOrderNode);
            Assert.AreEqual(new Vector3(2f, 2f, 2f), onClient[0][onClient[0].Count - 1].LocalScale);
        }

        [Test]
        public void AnEntityWhoseBodyNoLongerReportsMotionFallsBackToPerTickReads()
        {
            var physics = new ReportingPhysicsScenes();
            serverPhysics = physics;
            List<List<TransformSample>> onClient = RegisterTrackedBalls(() => new PoseBall());
            Connect();
            var ball = new TrackedBall(new PoseBall());
            server.ServerManager.Spawn(ball);
            Run(5);

            physics.Reports = false;
            physics.Awake.Add(ball);
            Run(1);
            physics.Awake.Clear();
            PhysicsBody body = ball.Body;
            body.Velocity = new Vector3(3f, 0f, 0f);
            Run(5);

            Assert.IsNotNull(ball.Record.TransformOrderNode);
            Assert.Greater(onClient[0].Count, 1);
        }

        [Test]
        public void ChildBodiesFollowTheRootBodyAtTheirPoseInTheEntityAndAreListedInOrder()
        {
            var physics = new FakePhysicsScenes();
            var ragdoll = new Ragdoll();
            ragdoll.Position = new Vector3(1f, 2f, 0f);
            ragdoll.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);

            ragdoll.AttachBodies(physics);

            Assert.AreEqual(3, ragdoll.Bodies.Count);
            Assert.AreEqual(ragdoll.Body, ragdoll.Bodies[0]);
            AssertNear(new Vector3(1f, 3f, 0f), ragdoll.Bodies[1].Position);
            AssertNear(new Vector3(2f, 2f, 0f), ragdoll.Bodies[2].Position);
            Assert.AreEqual(1f, MathF.Abs(Quaternion.Dot(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f), ragdoll.Bodies[2].Rotation)), 1e-5f);
            Assert.AreEqual(1, ragdoll.Bodies2D.Count);
            Assert.AreEqual(1f, ragdoll.Bodies2D[0].Position.X, 1e-5f);
            Assert.AreEqual(2.5f, ragdoll.Bodies2D[0].Position.Y, 1e-5f);
            Assert.AreEqual((MathF.PI / 2f) + 0.25f, ragdoll.Bodies2D[0].Rotation, 1e-5f);

            ragdoll.DetachBodies(physics);

            Assert.AreEqual(0, ragdoll.Bodies.Count);
            Assert.AreEqual(0, ragdoll.Bodies2D.Count);
            Assert.IsFalse(ragdoll.Body.IsValid);
        }

        [Test]
        public void AMovedBodyKeepsWhetherItIsEnabled()
        {
            var physics = new FakePhysicsScenes();
            var ragdoll = new Ragdoll();
            ragdoll.AttachBodies(physics);
            PhysicsBody2D limb = ragdoll.Bodies2D[0];
            limb.Velocity = new Vector2(2f, 0f);
            limb.Enabled = false;

            ragdoll.MoveTo(new NetworkScene(7), physics);

            Assert.IsFalse(ragdoll.Bodies2D[0].Enabled);
            Assert.AreNotEqual(limb.Handle, ragdoll.Bodies2D[0].Handle);
            Assert.AreEqual(new Vector2(2f, 0f), ragdoll.Bodies2D[0].Velocity);
            PhysicsBody2D moved = ragdoll.Bodies2D[0];
            moved.Enabled = true;
            ragdoll.MoveTo(new NetworkScene(8), physics);
            Assert.IsTrue(ragdoll.Bodies2D[0].Enabled);
        }

        [Test]
        public void AMoved3DBodyKeepsWhetherItIsEnabled()
        {
            var physics = new FakePhysicsScenes();
            var ragdoll = new Ragdoll();
            ragdoll.AttachBodies(physics);
            PhysicsBody limb = ragdoll.Bodies[1];
            limb.Velocity = new Vector3(2f, 0f, 0f);
            limb.Enabled = false;

            ragdoll.MoveTo(new NetworkScene(7), physics);

            Assert.IsTrue(ragdoll.Bodies[0].Enabled);
            Assert.IsFalse(ragdoll.Bodies[1].Enabled);
            Assert.AreNotEqual(limb.Handle, ragdoll.Bodies[1].Handle);
            Assert.AreEqual(new Vector3(2f, 0f, 0f), ragdoll.Bodies[1].Velocity);
            PhysicsBody moved = ragdoll.Bodies[1];
            moved.Enabled = true;
            ragdoll.MoveTo(new NetworkScene(8), physics);
            Assert.IsTrue(ragdoll.Bodies[1].Enabled);
        }

        [Test]
        public void AChildPoseComesFromItsBodyOrFromItsDeclarationAndAnUnknownIndexThrows()
        {
            var physics = new FakePhysicsScenes();
            var ragdoll = new Ragdoll();
            ragdoll.Position = new Vector3(5f, 0f, 0f);
            var poses = (IChildBodyPoses)ragdoll;

            poses.ReadChildPose(ChildBody.Of(0), out Vector3 declared, out Quaternion declaredRotation);
            poses.ReadChildPose(ChildBody.Of2D(0), out Vector3 declared2D, out Quaternion declaredRotation2D);
            ragdoll.AttachBodies(physics);
            PhysicsBody limb = ragdoll.Bodies[1];
            limb.Position = new Vector3(5f, 2f, 0f);
            poses.ReadChildPose(ChildBody.Of(0), out Vector3 moved, out Quaternion movedRotation);

            Assert.AreEqual(new Vector3(1f, 0f, 0f), declared);
            Assert.AreEqual(Quaternion.Identity, declaredRotation);
            Assert.AreEqual(new Vector3(0.5f, 0f, 0f), declared2D);
            Assert.AreEqual(0.25f, 2f * MathF.Atan2(declaredRotation2D.Z, declaredRotation2D.W), 1e-5f);
            AssertNear(new Vector3(0f, 2f, 0f), moved);
            Assert.AreEqual(Quaternion.Identity, movedRotation);
            Assert.Throws<InvalidOperationException>(() => poses.ReadChildPose(ChildBody.Of(2), out _, out _));
            Assert.Throws<InvalidOperationException>(() => poses.ReadChildPose(ChildBody.Of2D(1), out _, out _));
        }

        [Test]
        public void AnOwnerMovesItsEntityAndTheServerHoldsTheBodyKinematicUntilItTakesTheTransformBack()
        {
            RegisterTrackedBalls(() => new OwnedPoseBall());
            Connect();
            var decider = new OwnedPoseBall();
            decider.Sync.OwnerAuthority = true;
            var ball = new TrackedBall(decider);
            server.ServerManager.Spawn(ball, client.ClientManager.Objects.LocalPeerId);
            Run(5);

            var onClient = (StandaloneEntity)client.ClientManager.Spawned[ball.Record.ObjectId];
            Assert.IsTrue(((OwnedPoseBall)onClient.EntityBehaviours[0]).Sync.OwnerSending);
            Assert.AreEqual(BodyKind.Kinematic, serverPhysics.World.GetKind(ball.Body.Handle));
            onClient.Position = new Vector3(3f, 1f, 0f);
            Run(10);

            Assert.AreEqual(new Vector3(3f, 1f, 0f), ball.Position);
            Assert.AreEqual(new Vector3(3f, 1f, 0f), ball.Body.Position);

            decider.Sync.OwnerAuthority = false;
            Run(5);

            Assert.AreEqual(BodyKind.Dynamic, serverPhysics.World.GetKind(ball.Body.Handle));
            Assert.IsFalse(((OwnedPoseBall)onClient.EntityBehaviours[0]).Sync.OwnerSending);
        }

        [Test]
        public void AChildPoseWrittenInTheSpaceOfTheEntityReadsBackAndNamesItsBody()
        {
            var physics = new FakePhysicsScenes();
            var ragdoll = new Ragdoll();
            ragdoll.Position = new Vector3(1f, 2f, 0f);
            ragdoll.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
            ragdoll.AttachBodies(physics);
            var target = (IEntityPoseTarget)ragdoll;
            var poses = (IChildBodyPoses)ragdoll;
            Quaternion turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.3f);

            target.WriteChildPose(ChildBody.Of(0), new Vector3(0f, 3f, 0f), turn);
            target.WriteChildPose(ChildBody.Of2D(0), new Vector3(0.5f, 1f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.4f));
            poses.ReadChildPose(ChildBody.Of(0), out Vector3 limb, out Quaternion limbRotation);
            poses.ReadChildPose(ChildBody.Of2D(0), out Vector3 limb2D, out Quaternion limbRotation2D);
            var bodies = new List<PhysicsBody>();
            var bodies2D = new List<PhysicsBody2D>();
            target.CollectRootBodies(bodies, bodies2D);
            target.CollectChildBody(ChildBody.Of(0), bodies, bodies2D);
            target.CollectChildBody(ChildBody.Of2D(0), bodies, bodies2D);

            AssertNear(new Vector3(-2f, 2f, 0f), ragdoll.Bodies[1].Position);
            AssertNear(new Vector3(0f, 3f, 0f), limb);
            Assert.AreEqual(1f, MathF.Abs(Quaternion.Dot(turn, limbRotation)), 1e-5f);
            AssertNear(new Vector3(0.5f, 1f, 0f), limb2D);
            Assert.AreEqual(0.4f, 2f * MathF.Atan2(limbRotation2D.Z, limbRotation2D.W), 1e-5f);
            CollectionAssert.AreEqual(new[] { ragdoll.Body, ragdoll.Bodies[1] }, bodies);
            CollectionAssert.AreEqual(new[] { ragdoll.Bodies2D[0] }, bodies2D);
        }

        [Test]
        public void AChildBodyIsNamedByAnIndexThatIsNotNegativeAndCannotSyncScale()
        {
            Assert.AreEqual(3, ChildBody.Of(3).Index);
            Assert.IsTrue(ChildBody.Of2D(3).Is2D);
            Assert.AreNotEqual(ChildBody.Of(3), ChildBody.Of2D(3));
            Assert.AreEqual(ChildBody.Of(3), ChildBody.Of(3));
            Assert.Throws<ArgumentOutOfRangeException>(() => ChildBody.Of(-1));
            Assert.Throws<ArgumentOutOfRangeException>(() => ChildBody.Of2D(-1));
            Assert.Throws<ArgumentException>(() => new LimbFollower(ChildBody.Of(0), true));
        }

        [Test]
        public void AChildBodySlotSendsThePoseOfTheBodyInTheSpaceOfTheEntityWhileThePhysicsReportsMotion()
        {
            var physics = new ReportingPhysicsScenes();
            serverPhysics = physics;
            var onClient = new List<List<TransformSample>>();
            prefabs.Register(RagdollPrefabId, RagdollFingerprint, () =>
            {
                var follower = new LimbFollower(ChildBody.Of(0), false);
                onClient.Add(follower.Received);
                return new Ragdoll(follower);
            });
            Connect();
            var ragdoll = new Ragdoll(new LimbFollower(ChildBody.Of(0), false));
            ragdoll.Position = new Vector3(5f, 0f, 0f);
            server.ServerManager.Spawn(ragdoll);
            Run(5);
            Assert.IsNull(ragdoll.Record.TransformOrderNode);
            Assert.AreEqual(1, onClient[0].Count);
            AssertNear(new Vector3(1f, 0f, 0f), onClient[0][0].LocalPosition);

            PhysicsBody limb = ragdoll.Bodies[1];
            limb.Position = new Vector3(5f, 2f, 0f);
            Run(5);
            Assert.AreEqual(1, onClient[0].Count);

            physics.Awake.Add(ragdoll);
            Run(5);
            physics.Awake.Remove(ragdoll);
            Run(5);

            TransformSample last = onClient[0][onClient[0].Count - 1];
            Assert.IsTrue(last.Settle);
            AssertNear(new Vector3(0f, 2f, 0f), last.LocalPosition);
            Assert.AreEqual(Vector3.One, last.LocalScale);
        }

        [Test]
        public void TheConsoleClientProxiesTheRootAndTheSynchronizedChildBodiesOnly()
        {
            var physics = new FakePhysicsScenes();
            var prediction = new StandalonePredictionBackend(physics);
            var ragdoll = new Ragdoll(new LimbFollower(ChildBody.Of(1), false));
            ragdoll.AttachBodies(physics);

            prediction.PlaceProxy(ragdoll);

            CollectionAssert.Contains(physics.Calls, $"proxy {ragdoll.Bodies[0].Handle.Value}");
            CollectionAssert.DoesNotContain(physics.Calls, $"proxy {ragdoll.Bodies[1].Handle.Value}");
            CollectionAssert.Contains(physics.Calls, $"proxy {ragdoll.Bodies[2].Handle.Value}");
            CollectionAssert.DoesNotContain(physics.Calls, $"proxy2D {ragdoll.Bodies2D[0].Handle.Value}");
        }

        [Test]
        public void AChildKeepsItsWorldPoseOrItsLocalPoseAndItsBodyFollowsTheParent()
        {
            var physics = new FakePhysicsScenes();
            var parent = new KinematicCrate(BodyKind.Kinematic)
            {
                Position = new Vector3(1f, 0f, 0f),
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f),
                Scale = new Vector3(2f, 2f, 2f),
            };
            var child = new KinematicCrate(BodyKind.Kinematic) { Position = new Vector3(1f, 2f, 0f) };
            child.AttachBodies(physics);

            child.SetParent(parent);

            Assert.AreSame(parent, child.Parent);
            AssertNear(new Vector3(1f, 0f, 0f), child.LocalPosition);
            AssertNear(new Vector3(1f, 2f, 0f), child.Position);
            AssertNear(new Vector3(0.5f, 0.5f, 0.5f), child.Scale);
            Assert.AreEqual(1f, MathF.Abs(Quaternion.Dot(Quaternion.Identity, child.Rotation)), 1e-5f);

            parent.Position = new Vector3(5f, 0f, 0f);

            AssertNear(new Vector3(5f, 2f, 0f), child.Position);
            AssertNear(new Vector3(1f, 2f, 0f), child.Body.Position);
            child.FollowParent();
            AssertNear(new Vector3(5f, 2f, 0f), child.Body.Position);

            child.LocalPosition = new Vector3(0f, 1f, 0f);

            AssertNear(new Vector3(3f, 0f, 0f), child.Position);
            AssertNear(new Vector3(3f, 0f, 0f), child.Body.Position);

            child.SetParent(null);

            Assert.IsNull(child.Parent);
            AssertNear(new Vector3(3f, 0f, 0f), child.Position);
            AssertNear(new Vector3(1f, 1f, 1f), child.Scale);

            child.SetParent(parent, false);

            AssertNear(new Vector3(3f, 0f, 0f), child.LocalPosition);
            AssertNear(new Vector3(5f, 6f, 0f), child.Position);
            AssertNear(new Vector3(5f, 6f, 0f), child.Body.Position);
            Assert.Throws<ArgumentException>(() => parent.SetParent(child));
            Assert.Throws<ArgumentException>(() => child.SetParent(child));
            Assert.IsFalse(child.HasDynamicBody());
        }

        [Test]
        public void ParentedKinematicBodiesFollowTheirParentBeforeEachStepAndADynamicChildIsRefused()
        {
            var onClient = new List<KinematicCrate>();
            prefabs.Register(CratePrefabId, CrateFingerprint, () =>
            {
                var created = new KinematicCrate(BodyKind.Kinematic);
                onClient.Add(created);
                return created;
            });
            Connect();
            var parent = new KinematicCrate(BodyKind.Kinematic) { Position = new Vector3(1f, 0f, 0f) };
            var child = new KinematicCrate(BodyKind.Kinematic) { Position = new Vector3(3f, 0f, 0f) };
            var loose = new KinematicCrate(BodyKind.Dynamic);
            server.ServerManager.Spawn(parent);
            server.ServerManager.Spawn(child);
            server.ServerManager.Spawn(loose);
            Run(5);

            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
            Assert.Throws<InvalidOperationException>(() => server.ServerManager.SetParent(loose, parent));
            Run(5);

            Assert.AreSame(onClient[0], onClient[1].Parent);
            Assert.IsNull(onClient[2].Parent);
            AssertNear(new Vector3(2f, 0f, 0f), onClient[1].LocalPosition);
            AssertNear(new Vector3(3f, 0f, 0f), onClient[1].Body.Position);

            parent.Position = new Vector3(5f, 0f, 0f);
            Run(1);

            AssertNear(new Vector3(7f, 0f, 0f), child.Body.Position);

            server.ServerManager.Despawn(parent);
            Run(5);

            Assert.IsNull(child.Record);
            Assert.IsNull(child.Parent);
            Assert.AreEqual(1, client.ClientManager.Spawned.Count);
        }

        private static void AssertNear(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.X, actual.X, 1e-5f);
            Assert.AreEqual(expected.Y, actual.Y, 1e-5f);
            Assert.AreEqual(expected.Z, actual.Z, 1e-5f);
        }

        private List<List<TransformSample>> RegisterTrackedBalls(Func<IPoseReceiver> create)
        {
            var onClient = new List<List<TransformSample>>();
            prefabs.Register(TrackedBallPrefabId, TrackedBallFingerprint, () =>
            {
                IPoseReceiver created = create();
                onClient.Add(created.Received);
                return new TrackedBall((EntityBehaviour)created);
            });
            return onClient;
        }

        private static uint FindObjectId(NetworkRuntime runtime, ulong sceneObjectId)
        {
            foreach (KeyValuePair<uint, INetworkEntity> entry in runtime.ServerManager.Spawned)
            {
                if (entry.Value.SceneObjectId == sceneObjectId)
                {
                    return entry.Key;
                }
            }

            Assert.Fail($"scene object {sceneObjectId} is not spawned");
            return 0;
        }

        [Test]
        public void ANetworkObjectOfAPooledPrefabGetsItsBodyAtEachSpawnAndReadsTheWorldOfItsScene()
        {
            var manager = new NetworkManager(registry, new NetworkSettings { PhysicsBackend = PhysicsBackend.Rapier }, new LoopbackFactory(), files, () => now, new NetworkLog(logged.Add, message => { }), serverPhysics);
            var body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
            manager.Prefabs.Register(BallPrefabId, BallFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Body = body, Pooled = true });
            manager.ServerManager.StartConnection(7777);
            NetworkObject ball = manager.Prefabs.Take(BallPrefabId, new Vector3(1, 2, 3), Quaternion.Identity);

            Assert.IsFalse(ball.PhysicsBody.IsValid);
            Assert.AreSame(serverPhysics.World, ball.PhysicsWorld);
            Assert.AreSame(serverPhysics.World2D, ball.PhysicsWorld2D);

            manager.ServerManager.Spawn(ball);
            PhysicsBody first = ball.PhysicsBody;

            Assert.IsTrue(first.IsValid);
            Assert.AreEqual(new Vector3(1, 2, 3), first.Position);
            Assert.AreEqual(first.Handle, ball.PhysicsBodies.Single().Handle);
            Assert.IsEmpty(ball.PhysicsBodies2D);

            first.Enabled = false;
            manager.ServerManager.Despawn(ball);

            Assert.IsFalse(first.IsValid);
            Assert.AreEqual(0, serverPhysics.World.Count);

            NetworkObject again = manager.Prefabs.Take(BallPrefabId, new Vector3(5, 0, 0), Quaternion.Identity);
            manager.ServerManager.Spawn(again);

            Assert.AreSame(ball, again);
            Assert.IsTrue(again.PhysicsBody.IsValid);
            Assert.IsTrue(again.PhysicsBody.Enabled);
            Assert.AreEqual(new Vector3(5, 0, 0), again.PhysicsBody.Position);
        }

        [Test]
        public void TryGetObjectFindsTheNetworkObjectOfABodyOnlyInTheWorldThatGaveTheBody()
        {
            var manager = new NetworkManager(registry, new NetworkSettings { PhysicsBackend = PhysicsBackend.Rapier }, new LoopbackFactory(), files, () => now, new NetworkLog(logged.Add, message => { }), serverPhysics);
            var body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
            var body2D = new BodyDesc2D(BodyKind.Dynamic, BodyShape2D.Circle(0.5f), Vector2.Zero, 0f, 1f);
            manager.Prefabs.Register(BallPrefabId, BallFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Body = body });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Body2D = body2D });
            manager.ServerManager.StartConnection(7777);
            NetworkObject ball = manager.Prefabs.Take(BallPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject disc = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);
            manager.ServerManager.Spawn(ball);
            manager.ServerManager.Spawn(disc);

            Assert.AreEqual(ball.PhysicsBody.Handle, disc.PhysicsBody2D.Handle);
            Assert.IsTrue(manager.TryGetObject(serverPhysics.World, ball.PhysicsBody.Handle, out NetworkObject found));
            Assert.AreSame(ball, found);
            Assert.IsTrue(manager.TryGetObject(serverPhysics.World2D, disc.PhysicsBody2D.Handle, out found));
            Assert.AreSame(disc, found);
            Assert.IsFalse(manager.TryGetObject(clientPhysics.World, ball.PhysicsBody.Handle, out found));
            Assert.IsNull(found);
            Assert.IsFalse(manager.TryGetObject((IPhysicsWorld)null, ball.PhysicsBody.Handle, out found));

            BodyHandle handle = ball.PhysicsBody.Handle;
            manager.ServerManager.Despawn(ball);

            Assert.IsFalse(manager.TryGetObject(serverPhysics.World, handle, out found));
            Assert.IsNull(found);
        }

        private void Connect()
        {
            var factory = new LoopbackFactory();
            var log = new NetworkLog(logged.Add, message => { });
            var settings = new NetworkSettings { PhysicsBackend = PhysicsBackend.Rapier };
            server = StandaloneRuntime.Create(registry, settings, factory, prefabs, new StandaloneBehaviours(), files, () => now, log, serverPhysics);
            client = StandaloneRuntime.Create(registry, settings, factory, prefabs, new StandaloneBehaviours(), files, () => now, log, clientPhysics);
            server.ServerManager.StartConnection(7777);
            client.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        private void Run(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                server.BeginFrame(now, FrameSeconds);
                client.BeginFrame(now, FrameSeconds);
                server.EndFrame();
                client.EndFrame();
            }
        }

        private sealed class BallEntity : StandaloneEntity
        {
            public BallEntity()
                : base(BallPrefabId, Array.Empty<EntityBehaviour>())
            {
            }

            public override bool TryGetBody(out BodyDesc body)
            {
                body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
                return true;
            }
        }

        private sealed class KinematicCrate : StandaloneEntity
        {
            private readonly BodyKind kind;

            public KinematicCrate(BodyKind kind)
                : base(CratePrefabId, Array.Empty<EntityBehaviour>())
            {
                this.kind = kind;
            }

            public override bool TryGetBody(out BodyDesc body)
            {
                body = new BodyDesc(kind, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
                return true;
            }
        }

        private sealed class Ragdoll : StandaloneEntity
        {
            public Ragdoll(params EntityBehaviour[] behaviours)
                : base(RagdollPrefabId, behaviours)
            {
            }

            public override bool TryGetBody(out BodyDesc body)
            {
                body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
                return true;
            }

            public override void GetChildBodies(List<ChildBodyDesc> into)
            {
                into.Add(new ChildBodyDesc(new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.25f), Vector3.Zero, Quaternion.Identity, 1f), new Vector3(1f, 0f, 0f), Quaternion.Identity));
                into.Add(new ChildBodyDesc(new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.25f), Vector3.Zero, Quaternion.Identity, 1f), new Vector3(0f, -1f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f)));
            }

            public override void GetChildBodies2D(List<ChildBodyDesc2D> into) =>
                into.Add(new ChildBodyDesc2D(new BodyDesc2D(BodyKind.Dynamic, BodyShape2D.Circle(0.25f), Vector2.Zero, 0f, 1f), new Vector2(0.5f, 0f), 0.25f));
        }

        private sealed class LimbFollower : EntityBehaviour, ITransformReceiver, IPoseReceiver
        {
            public LimbFollower(ChildBody body, bool syncScale)
            {
                SyncTransform(new TransformSync(new TransformSyncSettings(true, true, syncScale, 0.01f, 0.1f, 0.01f)), body, this);
            }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private interface IPoseReceiver
        {
            List<TransformSample> Received { get; }
        }

        private sealed class TrackedBall : StandaloneEntity
        {
            public TrackedBall(EntityBehaviour behaviour)
                : base(TrackedBallPrefabId, new[] { behaviour })
            {
                if (behaviour is RootFollower follower)
                {
                    follower.Entity = this;
                }
            }

            public override bool TryGetBody(out BodyDesc body)
            {
                body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 1f);
                return true;
            }
        }

        private sealed class PoseBall : EntityBehaviour, ITransformReceiver, IPoseReceiver
        {
            public PoseBall()
            {
                SyncTransform(new TransformSync(new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f)), this);
            }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private sealed class SceneRecorder : EntityBehaviour
        {
            public List<string> Log { get; } = new List<string>();

            public override void OnSceneChangedServer(NetworkScene previous, NetworkScene current) => Log.Add($"server {previous.Id} {current.Id}");

            public override void OnSceneChangedClient(NetworkScene previous, NetworkScene current) => Log.Add($"client {previous.Id} {current.Id}");
        }

        private sealed class OwnedPoseBall : EntityBehaviour, ITransformReceiver, IPoseReceiver
        {
            public OwnedPoseBall()
            {
                Sync = new TransformSync(new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f));
                SyncTransform(Sync, this);
            }

            public TransformSync Sync { get; }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private sealed class RootFollower : EntityBehaviour, ITransformSource, ITransformReceiver, IPoseReceiver
        {
            public RootFollower(bool syncScale)
            {
                Sync = new TransformSync(new TransformSyncSettings(true, true, syncScale, 0.01f, 0.1f, 0.01f));
                SetTransform(Sync, this, this, TransformTarget.BodyRoot);
            }

            public TransformSync Sync { get; }

            public StandaloneEntity Entity { get; set; }

            public Vector3 Scale { get; set; } = Vector3.One;

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                localPosition = Entity.Position;
                localRotation = Entity.Rotation;
                localScale = Scale;
            }

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private sealed class ReportingPhysicsScenes : FakePhysicsScenes, IPhysicsMotion
        {
            public readonly HashSet<INetworkEntity> Awake = new HashSet<INetworkEntity>();
            public readonly List<INetworkEntity> Written = new List<INetworkEntity>();

            public bool Reports { get; set; } = true;

            public bool ReportsMotion(INetworkEntity entity) => Reports && HasBodies(entity);

            public void CollectMoved(List<INetworkEntity> into)
            {
                into.AddRange(Awake);
                into.AddRange(Written);
                Written.Clear();
            }
        }

        internal class FakePhysicsScenes : IPhysicsScenes
        {
            public readonly List<string> Calls = new List<string>();
            public readonly List<SceneFile> Loaded = new List<SceneFile>();
            public readonly List<BodyDesc2D> Created2D = new List<BodyDesc2D>();
            public readonly FakeWorld World = new FakeWorld();
            public readonly FakeWorld2D World2D = new FakeWorld2D();
            private readonly Dictionary<INetworkEntity, List<BodyHandle>> bodies = new Dictionary<INetworkEntity, List<BodyHandle>>();
            private readonly Dictionary<INetworkEntity, List<BodyHandle>> bodies2D = new Dictionary<INetworkEntity, List<BodyHandle>>();
            private readonly Dictionary<IPhysicsSimulation, PhysicsHistory> histories = new Dictionary<IPhysicsSimulation, PhysicsHistory>();
            private readonly Dictionary<IPhysicsSimulation, IContactTracker> trackers = new Dictionary<IPhysicsSimulation, IContactTracker>();

            public Dictionary<(IPhysicsSimulation World, BodyHandle Body, int Collider), List<BodyHandle>> Touching { get; } = new Dictionary<(IPhysicsSimulation World, BodyHandle Body, int Collider), List<BodyHandle>>();

            public PhysicsBackend Backend => PhysicsBackend.Rapier;

            public void LoadScene(NetworkScene scene, SceneFile file)
            {
                Loaded.Add(file);
                Calls.Add($"load {scene.Id} 0x{file.SceneId:X8}");
            }

            public void UnloadScene(NetworkScene scene) => Calls.Add($"unload {scene.Id}");

            public IPhysicsWorld WorldOf(NetworkScene scene) => World;

            public IPhysicsWorld2D WorldOf2D(NetworkScene scene) => World2D;

            public INetworkEntity EntityOf(IPhysicsSimulation world, BodyHandle body)
            {
                Dictionary<INetworkEntity, List<BodyHandle>> owned = world == World ? bodies : world == World2D ? bodies2D : null;
                if (owned != null)
                {
                    foreach (KeyValuePair<INetworkEntity, List<BodyHandle>> entry in owned)
                    {
                        if (entry.Value.Contains(body))
                        {
                            return entry.Key;
                        }
                    }
                }

                return null;
            }

            public PhysicsBody AddBody(INetworkEntity entity, NetworkScene scene, in BodyDesc body)
            {
                Calls.Add($"body {scene.Id}");
                BodyHandle handle = World.CreateBody(body);
                Track(bodies, entity, handle);
                return new PhysicsBody(World, handle);
            }

            public PhysicsBody2D AddBody2D(INetworkEntity entity, NetworkScene scene, in BodyDesc2D body)
            {
                Calls.Add($"body2D {scene.Id}");
                Created2D.Add(body);
                BodyHandle handle = World2D.CreateBody(body);
                Track(bodies2D, entity, handle);
                return new PhysicsBody2D(World2D, handle);
            }

            public void RemoveBodies(INetworkEntity entity)
            {
                Calls.Add("remove");
                if (bodies.Remove(entity, out List<BodyHandle> handles))
                {
                    handles.ForEach(handle => World.RemoveBody(handle));
                }

                if (bodies2D.Remove(entity, out List<BodyHandle> handles2D))
                {
                    handles2D.ForEach(handle => World2D.RemoveBody(handle));
                }
            }

            public StaticGroup AddStatic(NetworkScene scene, IReadOnlyList<ColliderDesc> colliders) => throw new NotSupportedException();

            public StaticGroup AddStatic2D(NetworkScene scene, IReadOnlyList<ColliderDesc2D> colliders) => throw new NotSupportedException();

            public void RemoveStatic(StaticGroup group) => throw new NotSupportedException();

            public PhysicsBody AddBody(NetworkScene scene, in BodyDesc body) => throw new NotSupportedException();

            public PhysicsBody2D AddBody2D(NetworkScene scene, in BodyDesc2D body) => throw new NotSupportedException();

            public void RemoveBody(PhysicsBody body) => throw new NotSupportedException();

            public void RemoveBody2D(PhysicsBody2D body) => throw new NotSupportedException();

            public void WorldsOf(INetworkEntity entity, List<IPhysicsSimulation> worlds)
            {
                if (bodies.ContainsKey(entity))
                {
                    worlds.Add(World);
                }

                if (bodies2D.ContainsKey(entity))
                {
                    worlds.Add(World2D);
                }
            }

            public PhysicsHistory HistoryOf(IPhysicsSimulation world, int capacity)
            {
                if (!histories.TryGetValue(world, out PhysicsHistory history))
                {
                    history = new PhysicsHistory(world, capacity);
                    histories.Add(world, history);
                }

                return history;
            }

            public void PlaceProxy(INetworkEntity entity, PhysicsBody body) => Calls.Add($"proxy {body.Handle.Value}");

            public void PlaceProxy(INetworkEntity entity, PhysicsBody2D body) => Calls.Add($"proxy2D {body.Handle.Value}");

            public void EndProxy(INetworkEntity entity) => Calls.Add("end proxy");

            public void WorldsToStep(List<IPhysicsSimulation> worlds)
            {
                worlds.Add(World);
                worlds.Add(World2D);
            }

            public IContactTracker TrackerOf(IPhysicsSimulation world) => trackers.TryGetValue(world, out IContactTracker tracker) ? tracker : null;

            public void SetContactTracker(IPhysicsSimulation world, IContactTracker tracker) => trackers[world] = tracker;

            public void CollectTouching(IPhysicsSimulation world, BodyHandle body, int collider, List<BodyHandle> into)
            {
                if (Touching.TryGetValue((world, body, collider), out List<BodyHandle> touched))
                {
                    into.AddRange(touched);
                }
            }

            public bool HasBodies(INetworkEntity entity) => bodies.ContainsKey(entity) || bodies2D.ContainsKey(entity);

            private static void Track(Dictionary<INetworkEntity, List<BodyHandle>> owned, INetworkEntity entity, BodyHandle handle)
            {
                if (!owned.TryGetValue(entity, out List<BodyHandle> handles))
                {
                    handles = new List<BodyHandle>();
                    owned.Add(entity, handles);
                }

                handles.Add(handle);
            }
        }

        internal sealed class FakeWorld : IPhysicsWorld
        {
            private readonly Dictionary<int, BodyState> states = new Dictionary<int, BodyState>();
            private readonly Dictionary<int, BodyDesc> descs = new Dictionary<int, BodyDesc>();
            private readonly Dictionary<int, BodyKind> kinds = new Dictionary<int, BodyKind>();
            private readonly HashSet<int> disabled = new HashSet<int>();
            private int next = 1;

            public int Count => states.Count;

            public PhysicsBackend Backend => PhysicsBackend.Rapier;

            public void Step(float seconds)
            {
                foreach (int handle in new List<int>(states.Keys))
                {
                    if (GetKind(new BodyHandle(handle)) == BodyKind.Dynamic)
                    {
                        BodyState state = states[handle];
                        state.Position += state.Velocity * seconds;
                        states[handle] = state;
                    }
                }
            }

            public PhysicsSnapshot CreateSnapshot() => new Snapshot();

            public void Save(PhysicsSnapshot into)
            {
                ((Snapshot)into).States = new Dictionary<int, BodyState>(states);
            }

            public void Load(PhysicsSnapshot from)
            {
                foreach (KeyValuePair<int, BodyState> entry in ((Snapshot)from).States)
                {
                    if (states.ContainsKey(entry.Key))
                    {
                        states[entry.Key] = entry.Value;
                    }
                }
            }

            public BodyHandle CreateBody(in BodyDesc desc)
            {
                int handle = next++;
                descs.Add(handle, desc);
                states.Add(handle, new BodyState { Position = desc.Position, Rotation = desc.Rotation });
                return new BodyHandle(handle);
            }

            public bool RemoveBody(BodyHandle body)
            {
                disabled.Remove(body.Value);
                return states.Remove(body.Value) & descs.Remove(body.Value);
            }

            public bool Contains(BodyHandle body) => states.ContainsKey(body.Value);

            public BodyState GetBody(BodyHandle body) => states[body.Value];

            public BodyKind GetKind(BodyHandle body) => kinds.TryGetValue(body.Value, out BodyKind kind) ? kind : descs[body.Value].Kind;

            public void SetKind(BodyHandle body, BodyKind kind) => kinds[body.Value] = kind;

            public float GetMass(BodyHandle body) => descs[body.Value].Mass;

            public void SetBody(BodyHandle body, in BodyState state) => states[body.Value] = state;

            public void SetRewindable(BodyHandle body, bool rewindable)
            {
            }

            public void SetEnabled(BodyHandle body, bool enabled)
            {
                if (enabled)
                {
                    disabled.Remove(body.Value);
                }
                else
                {
                    disabled.Add(body.Value);
                }
            }

            public bool IsEnabled(BodyHandle body) => states.ContainsKey(body.Value) && !disabled.Contains(body.Value);

            public void SetCollisionIgnored(BodyHandle a, BodyHandle b, bool ignored)
            {
            }

            public BoundingBox GetBounds(BodyHandle body) => new BoundingBox(states[body.Value].Position, states[body.Value].Position);

            public Dictionary<int, (Vector3 Position, Quaternion Rotation)> QueryPoses { get; } = new Dictionary<int, (Vector3 Position, Quaternion Rotation)>();

            public void SetQueryPose(BodyHandle body, Vector3 position, Quaternion rotation) => QueryPoses[body.Value] = (position, rotation);

            public void ClearQueryPose(BodyHandle body) => QueryPoses.Remove(body.Value);

            public void AddForce(BodyHandle body, Vector3 force)
            {
            }

            public void AddImpulse(BodyHandle body, Vector3 impulse)
            {
                BodyState state = states[body.Value];
                state.Velocity += impulse / descs[body.Value].Mass;
                states[body.Value] = state;
            }

            public void AddTorque(BodyHandle body, Vector3 torque)
            {
            }

            public void AddTorqueImpulse(BodyHandle body, Vector3 torqueImpulse)
            {
            }

            public void AddForceAtPoint(BodyHandle body, Vector3 force, Vector3 point)
            {
            }

            public void AddImpulseAtPoint(BodyHandle body, Vector3 impulse, Vector3 point)
            {
            }

            public bool Raycast(Vector3 origin, Vector3 direction, float maxDistance, in QueryFilter filter, out RayHit hit)
            {
                hit = default;
                return false;
            }

            public bool ShapeCast(in BodyShape shape, Vector3 position, Quaternion rotation, Vector3 direction, float maxDistance, in QueryFilter filter, out RayHit hit)
            {
                hit = default;
                return false;
            }

            public int Overlap(in BodyShape shape, Vector3 position, Quaternion rotation, in QueryFilter filter, BodyHandle[] results) => 0;

            public int GetContactPoints(BodyHandle body, BodyHandle other, in QueryFilter filter, List<ContactPointInfo> into)
            {
                into.Clear();
                return 0;
            }

            private sealed class Snapshot : PhysicsSnapshot
            {
                public Dictionary<int, BodyState> States = new Dictionary<int, BodyState>();
            }
        }

        internal sealed class FakeWorld2D : IPhysicsWorld2D
        {
            private readonly Dictionary<int, BodyState2D> states = new Dictionary<int, BodyState2D>();
            private readonly Dictionary<int, BodyDesc2D> descs = new Dictionary<int, BodyDesc2D>();
            private readonly Dictionary<int, BodyKind> kinds = new Dictionary<int, BodyKind>();
            private readonly HashSet<int> disabled = new HashSet<int>();
            private int next = 1;

            public int Count => states.Count;

            public PhysicsBackend Backend => PhysicsBackend.Rapier;

            public void Step(float seconds)
            {
                foreach (int handle in new List<int>(states.Keys))
                {
                    if (GetKind(new BodyHandle(handle)) == BodyKind.Dynamic)
                    {
                        BodyState2D state = states[handle];
                        state.Position += state.Velocity * seconds;
                        states[handle] = state;
                    }
                }
            }

            public PhysicsSnapshot CreateSnapshot() => new Snapshot();

            public void Save(PhysicsSnapshot into)
            {
                ((Snapshot)into).States = new Dictionary<int, BodyState2D>(states);
            }

            public void Load(PhysicsSnapshot from)
            {
                foreach (KeyValuePair<int, BodyState2D> entry in ((Snapshot)from).States)
                {
                    if (states.ContainsKey(entry.Key))
                    {
                        states[entry.Key] = entry.Value;
                    }
                }
            }

            public BodyHandle CreateBody(in BodyDesc2D desc)
            {
                int handle = next++;
                descs.Add(handle, desc);
                states.Add(handle, new BodyState2D { Position = desc.Position, Rotation = desc.Rotation });
                return new BodyHandle(handle);
            }

            public bool RemoveBody(BodyHandle body)
            {
                disabled.Remove(body.Value);
                return states.Remove(body.Value) & descs.Remove(body.Value);
            }

            public bool Contains(BodyHandle body) => states.ContainsKey(body.Value);

            public BodyState2D GetBody(BodyHandle body) => states[body.Value];

            public BodyKind GetKind(BodyHandle body) => kinds.TryGetValue(body.Value, out BodyKind kind) ? kind : descs[body.Value].Kind;

            public void SetKind(BodyHandle body, BodyKind kind) => kinds[body.Value] = kind;

            public float GetMass(BodyHandle body) => descs[body.Value].Mass;

            public void SetBody(BodyHandle body, in BodyState2D state) => states[body.Value] = state;

            public void SetRewindable(BodyHandle body, bool rewindable)
            {
            }

            public void SetEnabled(BodyHandle body, bool enabled)
            {
                if (enabled)
                {
                    disabled.Remove(body.Value);
                }
                else
                {
                    disabled.Add(body.Value);
                }
            }

            public bool IsEnabled(BodyHandle body) => states.ContainsKey(body.Value) && !disabled.Contains(body.Value);

            public void SetCollisionIgnored(BodyHandle a, BodyHandle b, bool ignored)
            {
            }

            public BoundingBox2D GetBounds(BodyHandle body) => new BoundingBox2D(states[body.Value].Position, states[body.Value].Position);

            public Dictionary<int, (Vector2 Position, float Rotation)> QueryPoses { get; } = new Dictionary<int, (Vector2 Position, float Rotation)>();

            public void SetQueryPose(BodyHandle body, Vector2 position, float rotation) => QueryPoses[body.Value] = (position, rotation);

            public void ClearQueryPose(BodyHandle body) => QueryPoses.Remove(body.Value);

            public void AddForce(BodyHandle body, Vector2 force)
            {
            }

            public void AddImpulse(BodyHandle body, Vector2 impulse)
            {
                BodyState2D state = states[body.Value];
                state.Velocity += impulse / descs[body.Value].Mass;
                states[body.Value] = state;
            }

            public void AddTorque(BodyHandle body, float torque)
            {
            }

            public void AddTorqueImpulse(BodyHandle body, float torqueImpulse)
            {
            }

            public void AddForceAtPoint(BodyHandle body, Vector2 force, Vector2 point)
            {
            }

            public void AddImpulseAtPoint(BodyHandle body, Vector2 impulse, Vector2 point)
            {
            }

            public bool Raycast(Vector2 origin, Vector2 direction, float maxDistance, in QueryFilter filter, out RayHit2D hit)
            {
                hit = default;
                return false;
            }

            public bool ShapeCast(in BodyShape2D shape, Vector2 position, float rotation, Vector2 direction, float maxDistance, in QueryFilter filter, out RayHit2D hit)
            {
                hit = default;
                return false;
            }

            public int Overlap(in BodyShape2D shape, Vector2 position, float rotation, in QueryFilter filter, BodyHandle[] results) => 0;

            public int GetContactPoints(BodyHandle body, BodyHandle other, in QueryFilter filter, List<ContactPointInfo2D> into)
            {
                into.Clear();
                return 0;
            }

            private sealed class Snapshot : PhysicsSnapshot
            {
                public Dictionary<int, BodyState2D> States = new Dictionary<int, BodyState2D>();
            }
        }

        private sealed class SceneFiles : ISceneFiles
        {
            private readonly Dictionary<uint, byte[]> scenes = new Dictionary<uint, byte[]>();

            public void Add(SceneFile file) => scenes[file.SceneId] = SceneFileFormat.Write(TestObjects.Registry(), file);

            public bool Knows(uint sceneId) => scenes.ContainsKey(sceneId);

            public byte[] Read(uint sceneId) => scenes[sceneId];
        }

        private sealed class LoopbackFactory : ITransportFactory
        {
            private readonly LoopbackListener listener = new LoopbackListener(256);

            public int FrameBudget => FomoxaWire.MaxDataFrameSize;

            public IListenerTransport CreateListener(ushort port, out ushort boundPort)
            {
                boundPort = port;
                return listener;
            }

            public ITransportConnector CreateConnector(string address, ushort port) => new Connector(listener);
        }

        private sealed class Connector : ITransportConnector
        {
            private readonly LoopbackListener listener;

            public Connector(LoopbackListener listener)
            {
                this.listener = listener;
            }

            public ConnectStatus Poll(out ITransport transport)
            {
                transport = listener.Connect();
                return ConnectStatus.Connected;
            }

            public void Dispose()
            {
            }
        }
    }
}
