using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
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
    public sealed class StandaloneBackendTest
    {
        private const uint PlayerPrefabId = 0x0000_0501;
        private const uint PlayerFingerprint = 0x0000_F1A7;
        private const uint ArenaSceneId = 0x00A1_E7A0;
        private const ulong FirstDoorId = ((ulong)ArenaSceneId << 32) | 11;
        private const ulong SecondDoorId = ((ulong)ArenaSceneId << 32) | 12;
        private const uint DoorFingerprint = 0x0000_D002;
        private const string CounterType = "Game.Counter";
        private const uint TankPrefabId = 0x0000_0502;
        private const uint TankFingerprint = 0x0000_7A4C;
        private const uint PuppetPrefabId = 0x0000_0503;
        private const uint PuppetFingerprint = 0x0000_A417;
        private const double FrameSeconds = 1.0 / 30;

        private FomoxaRegistry registry;
        private MemorySceneFiles files;
        private TimeSpan now;
        private NetworkRuntime server;
        private NetworkRuntime client;
        private NetworkRuntime observer;
        private LoopbackFactory loopback;
        private StandalonePrefabs serverPrefabs;
        private StandalonePrefabs clientPrefabs;
        private StandaloneBehaviours behaviours;
        private List<ObjectMismatchArgs> mismatches;
        private List<Exception> logged;
        private List<string> warnings;

        [SetUp]
        public void SetUp()
        {
            registry = TestObjects.Registry(CountCodec.Schemas());
            foreach (CountCodec codec in CountCodec.All)
            {
                registry.Channels.Set(codec.MessageId, Channel.ReliableOrdered);
            }

            observer = null;
            files = new MemorySceneFiles();
            serverPrefabs = new StandalonePrefabs();
            clientPrefabs = new StandalonePrefabs();
            behaviours = new StandaloneBehaviours();
            behaviours.Register(CounterType, () => new CounterBehaviour());
            serverPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            mismatches = new List<ObjectMismatchArgs>();
            logged = new List<Exception>();
            warnings = new List<string>();
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
        }

        [Test]
        public void APrefabSpawnedOnTheServerReachesTheClientWithItsPose()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() })
            {
                Position = new Vector3(1, 2, 3),
                Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f),
                Scale = new Vector3(2, 2, 2),
            };

            server.ServerManager.Spawn(player);
            Run(5);

            var onClient = (StandaloneEntity)client.ClientManager.Spawned[player.Record.ObjectId];
            Assert.AreEqual(PlayerPrefabId, onClient.PrefabId);
            Assert.AreEqual(player.Position, onClient.Position);
            Assert.AreEqual(player.Rotation, onClient.Rotation);
            Assert.AreEqual(player.Scale, onClient.Scale);
            Assert.IsInstanceOf<CounterBehaviour>(onClient.EntityBehaviours.Single());
            Assert.AreEqual(0, onClient.EntityBehaviours[0].BehaviourIndex);
        }

        [Test]
        public void APrefabWithAnotherFingerprintOnTheClientIsIncompatible()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint + 1, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() });

            server.ServerManager.Spawn(player);
            Run(5);

            Assert.AreEqual(0, client.ClientManager.Spawned.Count);
            Assert.AreEqual(ObjectMismatchKind.IncompatiblePrefab, mismatches.Single().Kind);
        }

        [Test]
        public void AnEntityThatIsNotAStandaloneEntityIsRefused()
        {
            Connect();

            Assert.Throws<ArgumentException>(() => server.ServerManager.Spawn(new ForeignEntity()));
        }

        [Test]
        public void TheOverriddenPoseIsWhatTheServerSends()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            var simulated = new SimulatedEntity(PlayerPrefabId, new Vector3(7, 8, 9));

            server.ServerManager.Spawn(simulated);
            Run(5);

            var onClient = (StandaloneEntity)client.ClientManager.Spawned[simulated.Record.ObjectId];
            Assert.AreEqual(new Vector3(7, 8, 9), onClient.Position);
        }

        [Test]
        public void StateAndRpcsTravelBothWays()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            var counter = new CounterBehaviour();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            var onClient = (CounterBehaviour)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];

            onClient.Add(3);
            Run(5);
            onClient.Add(4);
            Run(5);

            Assert.AreEqual(7, counter.State.Value);
            Assert.AreEqual(7, onClient.State.Value);
            CollectionAssert.AreEqual(new[] { 3, 7 }, onClient.Echoes);
        }

        [Test]
        public void AConsoleServerWithoutAnAnimatorRelaysTheAnimatorStateItsOwnerDecides()
        {
            serverPrefabs.Register(PuppetPrefabId, PuppetFingerprint, () => new StandaloneEntity(PuppetPrefabId, new EntityBehaviour[] { new ConsoleAnimator() }));
            clientPrefabs.Register(PuppetPrefabId, PuppetFingerprint, () => new StandaloneEntity(PuppetPrefabId, new EntityBehaviour[] { new ConsoleAnimator { OwnerDecides = true } }));
            Connect();
            ConnectObserver();
            var onServer = new ConsoleAnimator { OwnerDecides = true };
            var puppet = new StandaloneEntity(PuppetPrefabId, new EntityBehaviour[] { onServer });
            server.ServerManager.Spawn(puppet, client.ClientManager.Objects.LocalPeerId);
            Run(5);
            var onOwner = (ConsoleAnimator)client.ClientManager.Spawned[puppet.Record.ObjectId].EntityBehaviourList()[0];
            var onObserver = (ConsoleAnimator)observer.ClientManager.Spawned[puppet.Record.ObjectId].EntityBehaviourList()[0];

            Assert.AreEqual(0u, onObserver.State.Layout);
            onOwner.Layout = 0x1234_5678;
            onOwner.Speed = 2f;
            Run(5);

            Assert.AreEqual(0x1234_5678u, onServer.State.Layout);
            Assert.AreEqual(2f, onServer.State.Speed);
            Assert.AreEqual(0x1234_5678u, onObserver.State.Layout);
            Assert.AreEqual(2f, onObserver.State.Speed);
        }

        [Test]
        public void AGlobalSceneSpawnsTheObjectsOfItsFileOnBothSides()
        {
            files.Add(ArenaSceneId, Door(FirstDoorId, new Vector3(4, 0, 0)), Door(SecondDoorId, new Vector3(-4, 0, 0)));
            Connect();
            var loaded = new List<NetworkScene>();
            server.ServerManager.Scenes.OnLoaded += loaded.Add;

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId })[0];
            Run(10);

            CollectionAssert.AreEqual(new[] { arena }, loaded);
            StandaloneEntity[] onServer = server.ServerManager.Spawned.Values.Cast<StandaloneEntity>().OrderBy(entity => entity.SceneObjectId).ToArray();
            CollectionAssert.AreEqual(new[] { FirstDoorId, SecondDoorId }, onServer.Select(entity => entity.SceneObjectId));
            Assert.AreEqual(arena, onServer[0].Scene);
            foreach (StandaloneEntity door in onServer)
            {
                var onClient = (StandaloneEntity)client.ClientManager.Spawned[door.Record.ObjectId];
                Assert.AreNotSame(door, onClient);
                Assert.AreEqual(door.SceneObjectId, onClient.SceneObjectId);
                Assert.AreEqual(arena, onClient.Scene);
                Assert.AreEqual(door.Position, onClient.Position);
                Assert.AreEqual(Quaternion.Identity, onClient.Rotation);
                Assert.IsInstanceOf<CounterBehaviour>(onClient.EntityBehaviours.Single());
            }

            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void ABootSceneSpawnsTheObjectsOfItsFileWithoutLoadingTheScene()
        {
            files.Add(ArenaSceneId, Door(FirstDoorId, new Vector3(4, 0, 0)));
            var loaded = new List<NetworkScene>();

            Connect(ArenaSceneId);
            server.ServerManager.Scenes.OnLoaded += loaded.Add;
            Run(10);

            var door = (StandaloneEntity)server.ServerManager.Spawned.Values.Single();
            Assert.AreEqual((FirstDoorId, default(NetworkScene)), (door.SceneObjectId, door.Scene));
            var onClient = (StandaloneEntity)client.ClientManager.Spawned[door.Record.ObjectId];
            Assert.AreNotSame(door, onClient);
            Assert.AreEqual((FirstDoorId, new Vector3(4, 0, 0)), (onClient.SceneObjectId, onClient.Position));
            Assert.IsInstanceOf<CounterBehaviour>(onClient.EntityBehaviours.Single());
            Assert.IsEmpty(loaded);
            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void ABootSceneWithoutAFileIsRefused()
        {
            var log = new NetworkLog(logged.Add, message => { });

            ArgumentException refused = Assert.Throws<ArgumentException>(() => StandaloneRuntime.Create(registry, new NetworkSettings(), new LoopbackFactory(), serverPrefabs, behaviours, files, () => now, log, bootScenes: new[] { ArenaSceneId }));

            StringAssert.Contains("no scene file", refused.Message);
        }

        [Test]
        public void UnloadingTheSceneDespawnsItsObjectsOnBothSides()
        {
            files.Add(ArenaSceneId, Door(FirstDoorId, Vector3.Zero));
            Connect();
            IReadOnlyList<NetworkScene> arena = server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(10);
            Assert.AreEqual(1, client.ClientManager.Spawned.Count);

            server.ServerManager.Scenes.UnloadGlobal(arena);
            Run(10);

            Assert.AreEqual(0, server.ServerManager.Spawned.Count);
            Assert.AreEqual(0, client.ClientManager.Spawned.Count);
        }

        [Test]
        public void TwoInstancesOfOneSceneFileHoldTheirOwnObjectsOnBothSides()
        {
            files.Add(ArenaSceneId, Door(FirstDoorId, new Vector3(4, 0, 0)));
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            ulong peerId = server.ServerManager.StartedPeers.Single();
            var unloaded = new List<NetworkScene>();
            server.ServerManager.Scenes.OnUnloaded += unloaded.Add;

            NetworkScene first = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peerId }, ScenePhysics.Own);
            NetworkScene second = server.ServerManager.Scenes.Load(ArenaSceneId, new[] { peerId }, ScenePhysics.Own);
            var prefab = new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }) { Scene = second };
            server.ServerManager.Spawn(prefab);
            Run(10);

            StandaloneEntity[] doors = server.ServerManager.Spawned.Values.Cast<StandaloneEntity>().Where(entity => entity.SceneObjectId != 0).OrderBy(entity => entity.Scene.Id).ToArray();
            CollectionAssert.AreEqual(new[] { first, second }, doors.Select(door => door.Scene));
            CollectionAssert.AreEqual(new[] { FirstDoorId, FirstDoorId }, doors.Select(door => door.SceneObjectId));
            CollectionAssert.AreEqual(new[] { first, second }, doors.Select(door => ((StandaloneEntity)client.ClientManager.Spawned[door.Record.ObjectId]).Scene));
            Assert.AreNotSame(client.ClientManager.Spawned[doors[0].Record.ObjectId], client.ClientManager.Spawned[doors[1].Record.ObjectId]);
            Assert.AreEqual(second, ((StandaloneEntity)client.ClientManager.Spawned[prefab.Record.ObjectId]).Scene);
            Assert.AreEqual(ArenaSceneId, server.ServerManager.Scenes.SceneIdOf(first));
            Assert.AreEqual(ArenaSceneId, client.ClientManager.Scenes.SceneIdOf(second));
            uint firstDoor = doors[0].Record.ObjectId;

            server.ServerManager.Scenes.Unload(first);
            Run(10);

            CollectionAssert.AreEqual(new[] { first }, unloaded);
            Assert.IsFalse(client.ClientManager.Spawned.ContainsKey(firstDoor));
            Assert.AreEqual(2, client.ClientManager.Spawned.Count);
            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void AFileWrittenForAnotherSceneFileFingerprintFailsTheLoad()
        {
            files.Add(ArenaSceneId, Door(FirstDoorId, Vector3.Zero));
            byte[] bytes = files.Read(ArenaSceneId);
            BinaryPrimitives.WriteUInt64LittleEndian(bytes, BinaryPrimitives.ReadUInt64LittleEndian(bytes) ^ 1);
            Connect();
            var failures = new List<Exception>();
            server.ServerManager.Scenes.OnLoadFailed += (sceneId, exception) => failures.Add(exception);

            server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(5);

            Assert.IsInstanceOf<InvalidDataException>(failures.Single());
            Assert.AreEqual(0, server.ServerManager.Spawned.Count);
            AssertLoggedOnBothSides<InvalidDataException>();
        }

        [Test]
        public void ABehaviourTypeThatIsNotRegisteredFailsTheLoad()
        {
            SceneFileObject door = Door(FirstDoorId, Vector3.Zero);
            door.BehaviourTypes[0] = "Game.Unknown";
            files.Add(ArenaSceneId, door);
            Connect();
            var failures = new List<Exception>();
            server.ServerManager.Scenes.OnLoadFailed += (sceneId, exception) => failures.Add(exception);

            server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(5);

            Assert.IsInstanceOf<InvalidOperationException>(failures.Single());
            StringAssert.Contains("Game.Unknown", failures[0].Message);
            AssertLoggedOnBothSides<InvalidOperationException>();
        }

        private void AssertLoggedOnBothSides<T>()
            where T : Exception
        {
            Assert.AreEqual(2, logged.Count);
            Assert.IsTrue(logged.All(exception => exception is T));
            logged.Clear();
        }

        private static SceneFileObject Door(ulong sceneObjectId, Vector3 position)
        {
            var door = new SceneFileObject
            {
                SceneObjectId = sceneObjectId,
                Fingerprint = DoorFingerprint,
                Pose = new SceneFilePose
                {
                    PositionX = position.X,
                    PositionY = position.Y,
                    PositionZ = position.Z,
                    RotationW = 1,
                    ScaleX = 1,
                    ScaleY = 1,
                    ScaleZ = 1,
                },
            };
            door.BehaviourTypes.Add(CounterType);
            door.BehaviourBodies.Add(-1);
            door.BehaviourBodies2D.Add(-1);
            return door;
        }

        [Test]
        public void ABehaviourOnAChildBodyLearnsItsBodyFromTheSceneFile()
        {
            var sites = new List<BehaviourSite>();
            behaviours.Register("Game.Limb", site =>
            {
                sites.Add(site);
                return new CounterBehaviour();
            });
            SceneFileObject door = Door(FirstDoorId, Vector3.Zero);
            door.BehaviourTypes.Add("Game.Limb");
            door.BehaviourBodies.Add(-1);
            door.BehaviourBodies2D.Add(0);
            door.ChildBodies2D.Add(new SceneFileChildBody2D { PositionY = 1f, Body = SceneFileGeometry.ToFile(new BodyDesc2D(BodyKind.Dynamic, new[] { new ColliderDesc2D(BodyShape2D.Circle(0.25f), Vector2.Zero, 0f, ColliderMaterial.Default, 0, false) }, Vector2.Zero, 0f, 1f, new BodyMotion2D(BodyLocks2D.None, 1f, 0f, 0f))) });
            files.Add(ArenaSceneId, door);
            Connect();

            server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(5);

            Assert.AreEqual(2, sites.Count);
            foreach (BehaviourSite site in sites)
            {
                Assert.IsTrue(site.TryGetBody(out ChildBody body));
                Assert.AreEqual(ChildBody.Of2D(0), body);
            }

            var onServer = (StandaloneEntity)server.ServerManager.Spawned.Values.Single();
            Assert.AreEqual(1f, onServer.Described.ChildBodies2D.Single().Position.Y);
        }

        [Test]
        public void BehaviourBodiesThatDoNotMatchTheBehavioursFailTheLoad()
        {
            SceneFileObject door = Door(FirstDoorId, Vector3.Zero);
            door.BehaviourBodies2D[0] = 0;
            files.Add(ArenaSceneId, door);
            Connect();
            var failures = new List<Exception>();
            server.ServerManager.Scenes.OnLoadFailed += (sceneId, exception) => failures.Add(exception);

            server.ServerManager.Scenes.LoadGlobal(new[] { ArenaSceneId });
            Run(5);

            Assert.IsInstanceOf<InvalidDataException>(failures.Single());
            StringAssert.Contains("BehaviourBodies2D", failures[0].Message);
            Assert.AreEqual(0, server.ServerManager.Spawned.Count);
            AssertLoggedOnBothSides<InvalidDataException>();
        }

        [Test]
        public void AnObjectWithoutObserversSpawnsWithTheStateItReachedMeanwhile()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new CounterBehaviour() }));
            Connect();
            var rule = new SwitchRule();
            server.ServerManager.ObserverRule = rule;
            var counter = new CounterBehaviour();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            counter.State.Value = 7;
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            var onClient = (CounterBehaviour)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(7, onClient.StartedWith);
            Assert.AreEqual(7, onClient.State.Value);
        }

        [Test]
        public void AStateThatSendsOnlyWhenDirtyWaitsForSetStateDirty()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];

            counter.State.Value = 3;
            Run(5);

            Assert.AreEqual(0, onClient.State.Value);

            counter.MarkChanged();
            Run(5);

            Assert.AreEqual(3, onClient.State.Value);

            counter.State.Value = 5;
            Run(5);

            Assert.AreEqual(3, onClient.State.Value);
        }

        [Test]
        public void AStateThatSendsOnlyWhenDirtySpawnsWithTheValueSetBeforeSpawn()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var counter = new MarkedCounter();
            counter.State.Value = 4;
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });

            server.ServerManager.Spawn(player);
            Run(5);

            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(4, onClient.StartedWith);
        }

        [Test]
        public void AStateMarkedDirtyWithoutObserversReachesANewObserverInItsSpawn()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var rule = new SwitchRule();
            server.ServerManager.ObserverRule = rule;
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            counter.State.Value = 7;
            counter.MarkChanged();
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(7, onClient.StartedWith);
        }

        [Test]
        public void AStateChangedWithoutSetStateDirtyKeepsTheSentValueInALaterSpawn()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var rule = new SwitchRule();
            server.ServerManager.ObserverRule = rule;
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            counter.State.Value = 7;
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(0, onClient.StartedWith);
        }

        [Test]
        public void AStateChangedWithoutAMarkLongerThanTheThresholdIsReportedOnceAndNotSent()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect(new NetworkSettings { StateMarkWarning = TimeSpan.FromSeconds(1) });
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);
            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];

            counter.State.Value = 3;
            Run(20);

            CollectionAssert.IsEmpty(warnings);

            Run(20);

            Assert.AreEqual(1, warnings.Count);
            StringAssert.Contains($"MarkedCounter on object {player.Record.ObjectId} (prefab 0x{PlayerPrefabId:X8})", warnings[0]);
            StringAssert.Contains("without SetStateDirty()", warnings[0]);

            Run(60);

            Assert.AreEqual(1, warnings.Count);
            Assert.AreEqual(0, onClient.State.Value);
        }

        [Test]
        public void AStateMarkedWithinTheThresholdIsNotReported()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect(new NetworkSettings { StateMarkWarning = TimeSpan.FromSeconds(1) });
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);

            for (int round = 0; round < 6; round++)
            {
                counter.State.Value++;
                Run(20);
                counter.MarkChanged();
                Run(1);
            }

            CollectionAssert.IsEmpty(warnings);
            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(6, onClient.State.Value);
        }

        [Test]
        public void AStateThatReturnsToTheSentValueRestartsTheCount()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect(new NetworkSettings { StateMarkWarning = TimeSpan.FromSeconds(1) });
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);

            for (int round = 0; round < 4; round++)
            {
                counter.State.Value = 9;
                Run(20);
                counter.State.Value = 0;
                Run(1);
            }

            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void AStateMarkedWhileTheObjectHasNoObserversIsNotReported()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect(new NetworkSettings { StateMarkWarning = TimeSpan.FromSeconds(1) });
            server.ServerManager.ObserverRule = new SwitchRule();
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);

            counter.State.Value = 7;
            counter.MarkChanged();
            Run(60);

            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void TheStateMarkCheckIsOffByDefault()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);

            counter.State.Value = 3;
            Run(150);

            CollectionAssert.IsEmpty(warnings);
        }

        [Test]
        public void MarkedStatesReachClientsInSpawnOrderWhateverTheOrderOfMarking()
        {
            var changes = new List<int>();
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter(changes) }));
            Connect();
            var first = new MarkedCounter();
            var second = new MarkedCounter();
            server.ServerManager.Spawn(new StandaloneEntity(PlayerPrefabId, new[] { first }));
            server.ServerManager.Spawn(new StandaloneEntity(PlayerPrefabId, new[] { second }));
            Run(5);

            first.State.Value = 1;
            second.State.Value = 2;
            second.MarkChanged();
            first.MarkChanged();
            Run(5);

            Assert.AreEqual(new[] { 1, 2 }, changes);
        }

        [Test]
        public void AStateMarkedInTheTickItsObjectBecomesVisibleStartsTheClientWithTheNewValue()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new[] { new MarkedCounter() }));
            Connect();
            var rule = new SwitchRule();
            server.ServerManager.ObserverRule = rule;
            var counter = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new[] { counter });
            server.ServerManager.Spawn(player);
            Run(5);

            counter.State.Value = 7;
            counter.MarkChanged();
            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            var onClient = (MarkedCounter)client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList()[0];
            Assert.AreEqual(7, onClient.StartedWith);
        }

        [Test]
        public void AnObjectWithAComparedAndAMarkedStateSendsOnlyTheComparedOneWithoutAMark()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new CounterBehaviour(), new MarkedCounter() }));
            Connect();
            var compared = new CounterBehaviour();
            var marked = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { compared, marked });
            server.ServerManager.Spawn(player);
            Run(5);
            IReadOnlyList<EntityBehaviour> onClient = client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList();

            compared.State.Value = 3;
            marked.State.Value = 4;
            Run(5);

            Assert.AreEqual(3, ((CounterBehaviour)onClient[0]).State.Value);
            Assert.AreEqual(0, ((MarkedCounter)onClient[1]).State.Value);

            marked.MarkChanged();
            Run(5);

            Assert.AreEqual(4, ((MarkedCounter)onClient[1]).State.Value);

            marked.State.Value = 5;
            Run(5);

            Assert.AreEqual(4, ((MarkedCounter)onClient[1]).State.Value);
        }

        [Test]
        public void AnUnmarkedChangeNextToAComparedStateStaysOutOfALaterSpawn()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new CounterBehaviour(), new MarkedCounter() }));
            Connect();
            var rule = new SwitchRule();
            server.ServerManager.ObserverRule = rule;
            var compared = new CounterBehaviour();
            var marked = new MarkedCounter();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { compared, marked });
            server.ServerManager.Spawn(player);
            Run(5);
            compared.State.Value = 3;
            marked.State.Value = 4;
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            IReadOnlyList<EntityBehaviour> onClient = client.ClientManager.Spawned[player.Record.ObjectId].EntityBehaviourList();
            Assert.AreEqual(3, ((CounterBehaviour)onClient[0]).StartedWith);
            Assert.AreEqual(0, ((MarkedCounter)onClient[1]).StartedWith);
        }

        [Test]
        public void AnObjectThatMovedWithoutObserversReachesANewObserverInOneSettle()
        {
            var onClient = new List<Glider>();
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () =>
            {
                var created = new Glider();
                onClient.Add(created);
                return new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { created });
            });
            Connect();
            var rule = new SwitchRule { Open = true };
            server.ServerManager.ObserverRule = rule;
            var glider = new Glider();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);
            rule.Open = false;
            server.ServerManager.RebuildObservers();
            Run(5);
            for (int step = 1; step <= 5; step++)
            {
                glider.Position = new Vector3(step, 0, 0);
                Run(1);
            }

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(10);

            Assert.AreEqual(2, onClient.Count);
            List<TransformSample> received = onClient[1].Received;
            Assert.AreEqual(1, received.Count);
            Assert.IsTrue(received[0].Settle);
            Assert.AreEqual(new Vector3(5, 0, 0), received[0].LocalPosition);
        }

        [Test]
        public void AnObjectSpawnedWithoutObserversIsSentAndReadOnceItGetsOne()
        {
            var onClient = new List<Glider>();
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () =>
            {
                var created = new Glider();
                onClient.Add(created);
                return new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { created });
            });
            Connect();
            var rule = new SwitchRule { Open = false };
            server.ServerManager.ObserverRule = rule;
            var glider = new Glider { Position = new Vector3(1, 0, 0) };
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);
            glider.Position = new Vector3(4, 0, 0);
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);
            Vector3 afterEntry = onClient[0].Received[onClient[0].Received.Count - 1].LocalPosition;
            glider.Position = new Vector3(6, 0, 0);
            Run(5);

            Assert.AreEqual(1, onClient.Count);
            Assert.AreEqual(new Vector3(4, 0, 0), afterEntry);
            Assert.AreEqual(new Vector3(6, 0, 0), onClient[0].Received[onClient[0].Received.Count - 1].LocalPosition);
        }

        [Test]
        public void ATeleportWithoutObserversReachesTheNextObserverAsASettle()
        {
            List<PoseGlider> onClient = RegisterPoseGliders();
            Connect();
            var rule = new SwitchRule { Open = true };
            server.ServerManager.ObserverRule = rule;
            var glider = new PoseGlider();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);
            rule.Open = false;
            server.ServerManager.RebuildObservers();
            Run(5);
            player.Position = new Vector3(9, 0, 0);
            glider.Sync.Teleport();
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(5);

            Assert.AreEqual(2, onClient.Count);
            List<TransformSample> received = onClient[1].Received;
            Assert.IsTrue(received[received.Count - 1].Settle);
            Assert.AreEqual(new Vector3(9, 0, 0), received[received.Count - 1].LocalPosition);
            Assert.AreEqual(glider.Sync.Generation, received[received.Count - 1].Generation);
            Assert.IsFalse(glider.Sync.SettlePending);
        }

        [Test]
        public void ADespawnedObjectThatWasReadEveryTickIsNoLongerRead()
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new Glider() }));
            Connect();
            var glider = new Glider();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);
            EntityRecord record = player.Record;
            bool readEveryTick = record.TransformOrderNode != null;
            int readsWhileSpawned = glider.Reads;
            Run(5);
            int readsBeforeDespawn = glider.Reads;

            server.ServerManager.Despawn(player);
            Run(5);

            Assert.IsTrue(readEveryTick);
            Assert.AreEqual(readsWhileSpawned + 5, readsBeforeDespawn);
            Assert.IsNull(record.TransformOrderNode);
            Assert.AreEqual(readsBeforeDespawn, glider.Reads);
        }

        [Test]
        public void AnEntityPoseMovedThroughItsSetterReachesTheClientAndSettlesWithoutPerTickReads()
        {
            List<PoseGlider> onClient = RegisterPoseGliders();
            Connect();
            var glider = new PoseGlider();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);
            Assert.IsNull(player.Record.TransformOrderNode);
            Assert.IsFalse(player.Record.TransformQueued);

            for (int step = 1; step <= 3; step++)
            {
                player.Position = new Vector3(step, 0, 0);
                Run(1);
            }

            Run(5);

            List<TransformSample> received = onClient[0].Received;
            Assert.AreEqual(5, received.Count);
            Assert.IsTrue(received[0].Settle);
            Assert.AreEqual(new Vector3(3, 0, 0), received[3].LocalPosition);
            Assert.IsFalse(received[3].Settle);
            Assert.IsTrue(received[4].Settle);
            Assert.AreEqual(new Vector3(3, 0, 0), received[4].LocalPosition);
            Assert.IsNull(player.Record.TransformOrderNode);
            Assert.IsFalse(player.Record.TransformQueued);
        }

        [Test]
        public void AChildEntitySendsItsLocalPoseAndTheClientComposesItUnderTheParent()
        {
            List<PoseGlider> onClient = RegisterPoseGliders();
            Connect();
            var parent = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new PoseGlider() }) { Position = new Vector3(10, 0, 0) };
            var glider = new PoseGlider();
            var child = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider }) { Position = new Vector3(12, 0, 0) };
            server.ServerManager.Spawn(parent);
            server.ServerManager.Spawn(child);
            Run(5);

            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
            Run(5);

            var parentOnClient = (StandaloneEntity)client.ClientManager.Spawned[parent.Record.ObjectId];
            var childOnClient = (StandaloneEntity)client.ClientManager.Spawned[child.Record.ObjectId];
            Assert.AreSame(parentOnClient, childOnClient.Parent);
            Assert.AreEqual(1, glider.Sync.Generation);
            TransformSample last = onClient[1].Received.Last();
            Assert.IsTrue(last.Settle);
            Assert.AreEqual(1, last.Generation);
            Assert.AreEqual(new Vector3(2, 0, 0), last.LocalPosition);
            Assert.AreEqual(new Vector3(2, 0, 0), child.LocalPosition);
            Assert.AreEqual(new Vector3(12, 0, 0), childOnClient.Position);

            int received = onClient[1].Received.Count;
            parent.Position = new Vector3(20, 0, 0);
            Run(5);

            Assert.AreEqual(new Vector3(22, 0, 0), child.Position);
            Assert.AreEqual(received, onClient[1].Received.Count);
        }

        [Test]
        public void ANestedEntitySpawnsWithItsRootAndTheConsoleClientTakesItFromTheRootTree()
        {
            serverPrefabs.Register(TankPrefabId, TankFingerprint, Tank);
            clientPrefabs.Register(TankPrefabId, TankFingerprint, Tank);
            Connect();
            StandaloneEntity tank = Tank();
            tank.Position = new Vector3(10, 0, 0);
            tank.Nested[1].Active = false;

            server.ServerManager.Spawn(tank);
            Run(5);

            Assert.IsNull(tank.Nested[1].Record);
            var tankOnClient = (StandaloneEntity)client.ClientManager.Spawned[tank.Record.ObjectId];
            var turretOnClient = (StandaloneEntity)client.ClientManager.Spawned[tank.Nested[0].Record.ObjectId];
            Assert.AreSame(tankOnClient.Nested[0], turretOnClient);
            Assert.AreSame(tankOnClient, turretOnClient.Parent);
            Assert.IsTrue(turretOnClient.Active);
            Assert.IsFalse(tankOnClient.Nested[1].Active);
            Assert.AreEqual(new Vector3(11, 0, 0), turretOnClient.Position);
            Assert.AreEqual(new Vector3(1, 0, 0), turretOnClient.LocalPosition);

            server.ServerManager.Spawn(tank.Nested[1]);
            Run(5);

            Assert.IsTrue(tank.Nested[1].Active);
            Assert.IsTrue(tankOnClient.Nested[1].Active);
            Assert.AreEqual(3, client.ClientManager.Spawned.Count);

            Assert.IsTrue(server.ServerManager.Despawn(tank.Nested[0]));
            Run(5);

            Assert.IsFalse(tank.Nested[0].Active);
            Assert.AreSame(tank, tank.Nested[0].Parent);
            Assert.IsFalse(tankOnClient.Nested[0].Active);
            Assert.AreSame(tankOnClient, tankOnClient.Nested[0].Parent);

            Assert.Throws<InvalidOperationException>(() => tank.AddNested(new StandaloneEntity(0, Array.Empty<EntityBehaviour>())));
            Assert.IsTrue(server.ServerManager.Despawn(tank));
            Run(5);

            Assert.IsTrue(tank.Nested[1].Active);
            Assert.AreEqual(0, client.ClientManager.Spawned.Count);
            Assert.IsEmpty(mismatches);
        }

        [Test]
        public void ASceneFileObjectWithAParentIsBuiltUnderItAndSpawnsAfterIt()
        {
            SceneFileObject inner = Door(SecondDoorId, new Vector3(6, 0, 0));
            inner.ParentSceneObjectId = FirstDoorId;
            files.Add(ArenaSceneId, inner, Door(FirstDoorId, new Vector3(4, 0, 0)));

            Connect(ArenaSceneId);
            Run(10);

            var outer = (StandaloneEntity)server.ServerManager.Spawned.Values.Single(entity => entity.SceneObjectId == FirstDoorId);
            var nested = (StandaloneEntity)server.ServerManager.Spawned.Values.Single(entity => entity.SceneObjectId == SecondDoorId);
            Assert.AreSame(outer, nested.Parent);
            Assert.AreEqual(new Vector3(2, 0, 0), nested.LocalPosition);
            Assert.IsTrue(server.ServerManager.Objects.TryGet(nested.Record.ObjectId, out ObjectRow row));
            Assert.AreEqual(outer.Record.ObjectId, row.ParentId);
            var nestedOnClient = (StandaloneEntity)client.ClientManager.Spawned[nested.Record.ObjectId];
            Assert.AreSame(client.ClientManager.Spawned[outer.Record.ObjectId], nestedOnClient.Parent);
            Assert.AreEqual(new Vector3(6, 0, 0), nestedOnClient.Position);
            Assert.IsEmpty(mismatches);
            Assert.IsEmpty(logged);
        }

        private static StandaloneEntity Tank()
        {
            var tank = new StandaloneEntity(TankPrefabId, Array.Empty<EntityBehaviour>());
            tank.AddNested(new StandaloneEntity(0, Array.Empty<EntityBehaviour>()) { Position = new Vector3(1, 0, 0) });
            tank.AddNested(new StandaloneEntity(0, Array.Empty<EntityBehaviour>()) { Position = new Vector3(-1, 0, 0) });
            return tank;
        }

        [Test]
        public void AnEntityThatOverridesAPoseGetterIsReadEveryTick()
        {
            List<PoseGlider> onClient = RegisterPoseGliders(syncScale: true);
            Connect();
            var glider = new PoseGlider(syncScale: true);
            var player = new FacingEntity(PlayerPrefabId, glider);
            server.ServerManager.Spawn(player);
            Run(5);
            Assert.IsNotNull(player.Record.TransformOrderNode);

            player.FacesLeft = true;
            Run(5);

            List<TransformSample> received = onClient[0].Received;
            Assert.AreEqual(new Vector3(-1, 1, 1), received[received.Count - 1].LocalScale);
        }

        [Test]
        public void TeleportingAnUnmovedEntityPoseSendsASettleOfTheNextGeneration()
        {
            List<PoseGlider> onClient = RegisterPoseGliders();
            Connect();
            var glider = new PoseGlider();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            server.ServerManager.Spawn(player);
            Run(5);

            glider.Sync.Teleport();
            Run(3);

            List<TransformSample> received = onClient[0].Received;
            Assert.AreEqual(2, received.Count);
            Assert.IsTrue(received[1].Settle);
            Assert.AreEqual(1, received[1].Generation);
        }

        [Test]
        public void AnEntityPoseThatMovedWithoutObserversReachesANewObserverInOneSettle()
        {
            List<PoseGlider> onClient = RegisterPoseGliders();
            Connect();
            var rule = new SwitchRule { Open = true };
            server.ServerManager.ObserverRule = rule;
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new PoseGlider() });
            server.ServerManager.Spawn(player);
            Run(5);
            rule.Open = false;
            server.ServerManager.RebuildObservers();
            Run(5);
            for (int step = 1; step <= 5; step++)
            {
                player.Position = new Vector3(step, 0, 0);
                Run(1);
            }

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            Run(10);

            Assert.AreEqual(2, onClient.Count);
            List<TransformSample> received = onClient[1].Received;
            Assert.AreEqual(1, received.Count);
            Assert.IsTrue(received[0].Settle);
            Assert.AreEqual(new Vector3(5, 0, 0), received[0].LocalPosition);
        }

        [Test]
        public void EntityPosesMovedInOneTickReachTheClientInSpawnOrder()
        {
            var order = new List<int>();
            int created = 0;
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () =>
            {
                var glider = new OrderedPoseGlider(order, created++);
                return new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { glider });
            });
            Connect();
            var first = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new PoseGlider() });
            var second = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new PoseGlider() });
            server.ServerManager.Spawn(first);
            server.ServerManager.Spawn(second);
            Run(5);
            order.Clear();

            second.Position = new Vector3(1, 0, 0);
            first.Position = new Vector3(1, 0, 0);
            Run(1);

            CollectionAssert.AreEqual(new[] { 0, 1 }, order);
        }

        [Test]
        public void ExcludeOwnerLeavesTheOwnerOutOfAnObserversRpc()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: true, ownedByClient: true);

            Assert.AreEqual(1, onServer.Shout(4));
            Run(5);

            CollectionAssert.AreEqual(new[] { "start" }, OptionsOn(client, player).Calls);
            CollectionAssert.AreEqual(new[] { "start", "shout 4" }, OptionsOn(observer, player).Calls);
        }

        [Test]
        public void RunLocallyRunsTheClientHandlerOnTheServerOnceBesideEveryObserver()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: true, ownedByClient: false);

            Assert.AreEqual(2, onServer.Wave(5));
            CollectionAssert.AreEqual(new[] { "wave 5" }, onServer.Calls);
            Run(5);

            CollectionAssert.AreEqual(new[] { "wave 5" }, onServer.Calls);
            CollectionAssert.AreEqual(new[] { "start", "wave 5" }, OptionsOn(client, player).Calls);
            CollectionAssert.AreEqual(new[] { "start", "wave 5" }, OptionsOn(observer, player).Calls);
        }

        [Test]
        public void RunLocallyRunsTheServerHandlerOnTheSendingClientWithItsPeerId()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: false, ownedByClient: true);
            OptionsBehaviour onClient = OptionsOn(client, player);
            string ping = $"ping {client.ClientManager.LocalPeerId} 3";

            Assert.AreEqual(SendResult.Queued, onClient.Ping(3));
            CollectionAssert.AreEqual(new[] { "start", ping }, onClient.Calls);
            CollectionAssert.IsEmpty(onServer.Calls);
            Run(5);

            CollectionAssert.AreEqual(new[] { ping }, onServer.Calls);
            CollectionAssert.AreEqual(new[] { "start", ping }, onClient.Calls);
        }

        [Test]
        public void ALaterObserverGetsTheLastBufferedCallsInTheOrderOfTheirLastCall()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: false, ownedByClient: true);

            onServer.Mark(1);
            onServer.Mark(2);
            onServer.Flag(7);
            onServer.Mark(3);
            Run(5);
            ConnectObserver();
            Run(5);

            CollectionAssert.AreEqual(new[] { "start", "mark 1", "mark 2", "mark 3" }, OptionsOn(client, player).Calls);
            CollectionAssert.AreEqual(new[] { "start", "flag 7", "mark 3" }, OptionsOn(observer, player).Calls);
        }

        [Test]
        public void AnObserverThatEntersBeforeACallInTheSameTickGetsItOnce()
        {
            var rule = new SwitchRule();
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: false, ownedByClient: false, rule);
            onServer.Mark(1);
            Run(5);

            rule.Open = true;
            server.ServerManager.RebuildObservers();
            onServer.Mark(2);
            Run(5);

            CollectionAssert.AreEqual(new[] { "start", "mark 2" }, OptionsOn(client, player).Calls);
        }

        [Test]
        public void ANewOwnerThatEntersDoesNotGetABufferedCallThatExcludesTheOwner()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: false, ownedByClient: false, new SwitchRule());
            onServer.Flag(7);
            onServer.Mark(3);
            Run(5);

            Assert.IsTrue(server.ServerManager.ChangeOwner(player, client.ClientManager.LocalPeerId));
            Run(5);

            CollectionAssert.AreEqual(new[] { "start", "mark 3" }, OptionsOn(client, player).Calls);
        }

        [Test]
        public void DespawnForgetsTheBufferedCalls()
        {
            StandaloneEntity player = SpawnWithOptions(out OptionsBehaviour onServer, observers: false, ownedByClient: false);
            onServer.Mark(3);
            Run(5);

            server.ServerManager.Despawn(player);
            Run(5);
            server.ServerManager.Spawn(player);
            Run(5);

            CollectionAssert.AreEqual(new[] { "start" }, OptionsOn(client, player).Calls);
        }

        private StandaloneEntity SpawnWithOptions(out OptionsBehaviour onServer, bool observers, bool ownedByClient, params IObserverRule[] rules)
        {
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new OptionsBehaviour() }));
            Connect();
            if (observers)
            {
                ConnectObserver();
            }

            onServer = new OptionsBehaviour();
            var player = new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { onServer }) { ObserverRules = rules };
            server.ServerManager.Spawn(player, ownedByClient ? client.ClientManager.LocalPeerId : 0);
            Run(5);
            return player;
        }

        private static OptionsBehaviour OptionsOn(NetworkRuntime runtime, StandaloneEntity onServer) =>
            (OptionsBehaviour)runtime.ClientManager.Spawned[onServer.Record.ObjectId].EntityBehaviourList()[0];

        private List<PoseGlider> RegisterPoseGliders(bool syncScale = false)
        {
            var onClient = new List<PoseGlider>();
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () =>
            {
                var created = new PoseGlider(syncScale);
                onClient.Add(created);
                return new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { created });
            });
            return onClient;
        }

        private void Connect(params uint[] bootScenes) => Connect(new NetworkSettings(), bootScenes);

        private void Connect(NetworkSettings serverSettings, params uint[] bootScenes)
        {
            var factory = new LoopbackFactory();
            loopback = factory;
            var log = new NetworkLog(logged.Add, warnings.Add);
            server = StandaloneRuntime.Create(registry, serverSettings, factory, serverPrefabs, behaviours, files, () => now, log, bootScenes: bootScenes);
            client = StandaloneRuntime.Create(registry, new NetworkSettings(), factory, clientPrefabs, behaviours, files, () => now, log, bootScenes: bootScenes);
            client.ClientManager.OnObjectMismatch += mismatches.Add;
            server.ServerManager.StartConnection(7777);
            client.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        private void ConnectObserver()
        {
            observer = StandaloneRuntime.Create(registry, new NetworkSettings(), loopback, clientPrefabs, behaviours, files, () => now, new NetworkLog(logged.Add, warnings.Add));
            observer.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
            Assert.AreEqual(ConnectionState.Started, observer.ClientManager.State);
        }

        private void Run(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                server.BeginFrame(now, FrameSeconds);
                client.BeginFrame(now, FrameSeconds);
                observer?.BeginFrame(now, FrameSeconds);
                server.EndFrame();
                client.EndFrame();
                observer?.EndFrame();
            }
        }

        private sealed class Count
        {
            public int Value { get; set; }
        }

        private sealed class CountCodec : IMessageCodec<Count>
        {
            public static readonly CountCodec State = new CountCodec(0x2000_0010);
            public static readonly CountCodec Add = new CountCodec(0x2000_0011);
            public static readonly CountCodec Echo = new CountCodec(0x2000_0012);
            public static readonly CountCodec Ping = new CountCodec(0x2000_0013);
            public static readonly CountCodec Shout = new CountCodec(0x2000_0014);
            public static readonly CountCodec Wave = new CountCodec(0x2000_0015);
            public static readonly CountCodec Mark = new CountCodec(0x2000_0016);
            public static readonly CountCodec Flag = new CountCodec(0x2000_0017);

            private readonly byte[] buffer = new byte[sizeof(int)];

            private CountCodec(uint messageId)
            {
                MessageId = messageId;
            }

            public static IEnumerable<CountCodec> All => new[] { State, Add, Echo, Ping, Shout, Wave, Mark, Flag };

            public uint MessageId { get; }

            public static MessageSchema[] Schemas() =>
                All.Select(codec => new MessageSchema(codec.MessageId, codec.MessageId, new ulong[] { codec.MessageId })).ToArray();

            public ReadOnlyMemory<byte> Encode(Count value)
            {
                BinaryPrimitives.WriteInt32LittleEndian(buffer, value.Value);
                return buffer;
            }

            public void Decode(ReadOnlyMemory<byte> payload, ref Count value)
            {
                value ??= new Count();
                value.Value = BinaryPrimitives.ReadInt32LittleEndian(payload.Span);
            }
        }

        private sealed class ConsoleAnimator : EntityBehaviour
        {
            public AnimatorState State { get; } = new AnimatorState();

            public bool OwnerDecides { get; set; }

            public float Speed { get; set; }

            public uint Layout { get; set; }

            internal override void PrepareState()
            {
                State.Layout = Layout;
                State.Speed = Speed;
            }

            protected override void OnRegisterState(NetworkState state)
            {
                state.Use(AnimatorStateNetAdapter.Instance, State);
                state.OwnerAuthority = OwnerDecides;
            }
        }

        private sealed class CounterBehaviour : EntityBehaviour
        {
            public Count State { get; } = new Count();

            public int StartedWith { get; private set; } = -1;

            public List<int> Echoes { get; } = new List<int>();

            public void Add(int amount) => SendServerRpc(CountCodec.Add, new Count { Value = amount });

            public override void OnStartClient() => StartedWith = State.Value;

            protected override void OnRegisterState(NetworkState state) => state.Use(CountCodec.State, State);

            protected override void OnRegisterRpcs(NetworkRpcs rpc)
            {
                rpc.OnServer(CountCodec.Add, (peerId, amount) =>
                {
                    State.Value += amount.Value;
                    SendObserversRpc(CountCodec.Echo, new Count { Value = State.Value });
                }, requireOwnership: false);
                rpc.OnClient(CountCodec.Echo, total => Echoes.Add(total.Value));
            }
        }

        private sealed class OptionsBehaviour : EntityBehaviour
        {
            public List<string> Calls { get; } = new List<string>();

            public SendResult Ping(int value) => SendServerRpc(CountCodec.Ping, new Count { Value = value });

            public int Shout(int value) => SendObserversRpc(CountCodec.Shout, new Count { Value = value });

            public int Wave(int value) => SendObserversRpc(CountCodec.Wave, new Count { Value = value });

            public int Mark(int value) => SendObserversRpc(CountCodec.Mark, new Count { Value = value });

            public int Flag(int value) => SendObserversRpc(CountCodec.Flag, new Count { Value = value });

            public override void OnStartClient() => Calls.Add("start");

            protected override void OnRegisterRpcs(NetworkRpcs rpc)
            {
                rpc.OnServer(CountCodec.Ping, (peerId, count) => Calls.Add($"ping {peerId} {count.Value}"), true, RpcOptions.RunLocally);
                rpc.OnClient(CountCodec.Shout, count => Calls.Add($"shout {count.Value}"), RpcOptions.ExcludeOwner);
                rpc.OnClient(CountCodec.Wave, count => Calls.Add($"wave {count.Value}"), RpcOptions.RunLocally);
                rpc.OnClient(CountCodec.Mark, count => Calls.Add($"mark {count.Value}"), RpcOptions.BufferLast);
                rpc.OnClient(CountCodec.Flag, count => Calls.Add($"flag {count.Value}"), RpcOptions.BufferLast | RpcOptions.ExcludeOwner);
            }
        }

        private sealed class MarkedCounter : EntityBehaviour
        {
            private readonly List<int> changes;

            public MarkedCounter(List<int> changes = null)
            {
                this.changes = changes;
            }

            public Count State { get; } = new Count();

            public int StartedWith { get; private set; } = -1;

            public void MarkChanged() => SetStateDirty();

            public override void OnStartClient() => StartedWith = State.Value;

            protected override void OnRegisterState(NetworkState state) => state.Use(CountCodec.State, State, previous => changes?.Add(State.Value), onlyWhenDirty: true);
        }

        private sealed class Glider : EntityBehaviour, ITransformSource, ITransformReceiver
        {
            public Glider()
            {
                SyncTransform(new TransformSync(new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f)), this, this);
            }

            public Vector3 Position { get; set; }

            public int Reads { get; private set; }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                Reads++;
                localPosition = Position;
                localRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private sealed class PoseGlider : EntityBehaviour, ITransformReceiver
        {
            public PoseGlider(bool syncScale = false)
            {
                Sync = new TransformSync(new TransformSyncSettings(true, true, syncScale, 0.01f, 0.1f, 0.01f));
                SyncTransform(Sync, this);
            }

            public TransformSync Sync { get; }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private sealed class OrderedPoseGlider : EntityBehaviour, ITransformReceiver
        {
            private readonly List<int> order;
            private readonly int index;

            public OrderedPoseGlider(List<int> order, int index)
            {
                this.order = order;
                this.index = index;
                SyncTransform(new TransformSync(new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f)), this);
            }

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => order.Add(index);
        }

        private sealed class FacingEntity : StandaloneEntity
        {
            public FacingEntity(uint prefabId, EntityBehaviour behaviour)
                : base(prefabId, new[] { behaviour })
            {
            }

            public bool FacesLeft { get; set; }

            public override Vector3 Scale
            {
                get => new Vector3(FacesLeft ? -1 : 1, 1, 1);
                set => base.Scale = value;
            }
        }

        private sealed class SwitchRule : IObserverRule
        {
            public bool Open { get; set; }

            public bool RebuildsOnFirstAnchor => false;

            public bool RebuildsPeriodically => true;

            public bool Observes(ObserverContext context, INetworkEntity entity, ulong peerId) => Open;
        }

        private sealed class SimulatedEntity : StandaloneEntity
        {
            private readonly Vector3 simulated;

            public SimulatedEntity(uint prefabId, Vector3 simulated)
                : base(prefabId, new[] { new CounterBehaviour() })
            {
                this.simulated = simulated;
            }

            public override Vector3 Position
            {
                get => simulated;
                set => throw new InvalidOperationException("the simulation owns the position");
            }
        }

        private sealed class ForeignEntity : INetworkEntity, IEntityBehaviours
        {
            public uint PrefabId => PlayerPrefabId;

            public ulong SceneObjectId => 0;

            public bool DespawnWithOwner => true;

            public NetworkVisibility Visibility => NetworkVisibility.Rule;

            public IReadOnlyList<EntityBehaviour> EntityBehaviours => Array.Empty<EntityBehaviour>();

            public EntityRecord Record => null;

            public Vector3 ReadWorldPosition() => Vector3.Zero;

            public void ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale)
            {
                worldPosition = Vector3.Zero;
                worldRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void Bind(EntityRecord record)
            {
            }

            public void Unbind(EntityRecord record)
            {
            }
        }

        internal sealed class MemorySceneFiles : ISceneFiles
        {
            private readonly Dictionary<uint, byte[]> scenes = new Dictionary<uint, byte[]>();

            public void Add(uint sceneId, params SceneFileObject[] objects)
            {
                var file = new SceneFile { SceneId = sceneId };
                file.Objects.AddRange(objects);
                scenes[sceneId] = SceneFileFormat.Write(TestObjects.Registry(), file);
            }

            public bool Knows(uint sceneId) => scenes.ContainsKey(sceneId);

            public byte[] Read(uint sceneId) => scenes[sceneId];
        }

        internal sealed class LoopbackFactory : ITransportFactory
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
