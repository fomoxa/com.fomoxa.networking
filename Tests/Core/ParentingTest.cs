using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ParentingTest
    {
        private const uint PrefabId = 0xA1;
        private const uint Room = 0x5C_0003;
        private const ulong SceneObjectId = 0xABCD_0001_0000_0007;

        [Test]
        public void SetParentTellsTheObserversOfTheChildWithTheTick()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint childId = host.Objects.Spawn(PrefabId, 0);
            host.Run(10);

            Assert.IsTrue(host.Objects.SetParent(childId, parentId, 42));
            host.Run(10);

            Assert.IsTrue(host.Objects.TryGet(childId, out ObjectRow row));
            Assert.AreEqual(parentId, row.ParentId);
            CollectionAssert.AreEqual(new[] { childId }, host.Objects.ChildrenOf(parentId));
            ObjectParentChangedArgs change = client.ParentChanges.Single();
            Assert.AreEqual(childId, change.ObjectId);
            Assert.AreEqual(0u, change.PreviousParentId);
            Assert.AreEqual(parentId, change.ParentId);
            Assert.AreEqual(42u, change.Tick);
            Assert.IsTrue(client.Objects.TryGet(childId, out ObjectRow clientRow));
            Assert.AreEqual(parentId, clientRow.ParentId);
            CollectionAssert.AreEqual(new[] { childId }, client.Objects.ChildrenOf(parentId));

            Assert.IsTrue(host.Objects.SetParent(childId, 0, 43));
            Assert.IsTrue(host.Objects.SetParent(childId, 0, 44));
            host.Run(10);

            Assert.AreEqual(2, client.ParentChanges.Count);
            Assert.AreEqual(0u, client.ParentChanges[1].ParentId);
            Assert.AreEqual(parentId, client.ParentChanges[1].PreviousParentId);
            Assert.AreEqual(0, host.Objects.ChildrenOf(parentId).Count);
            Assert.AreEqual(0, client.Mismatches.Count);
        }

        [Test]
        public void SetParentRefusesWhatCannotBeAParent()
        {
            var host = new Host();
            host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, host.StartedPeers.ToArray(), ScenePhysics.Own);
            host.Run(10);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint childId = host.Objects.Spawn(PrefabId, 0);
            uint grandchildId = host.Objects.Spawn(PrefabId, 0);
            uint elsewhereId = host.Objects.Spawn(PrefabId, 0, room);
            uint sceneId = host.Objects.SpawnScene(SceneObjectId, 0);
            host.Objects.SetParent(childId, parentId, 1);
            host.Objects.SetParent(grandchildId, childId, 1);

            Assert.IsFalse(host.Objects.SetParent(999, parentId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(childId, 999, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(parentId, grandchildId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(parentId, parentId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(elsewhereId, parentId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(sceneId, parentId, 1));
            Assert.IsTrue(host.Objects.SetParent(elsewhereId, 0, 1));
            Assert.IsTrue(host.Objects.SetParent(parentId, sceneId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.MoveToScene(childId, room, 1));
        }

        [Test]
        public void ANewPeerGetsEveryParentBeforeItsChildrenWithTheParentInTheSpawn()
        {
            var host = new Host();
            host.Run(5);
            uint childId = host.Objects.Spawn(PrefabId, 0);
            uint grandchildId = host.Objects.Spawn(PrefabId, 0);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            host.Objects.SetParent(grandchildId, childId, 1);
            host.Objects.SetParent(childId, parentId, 1);

            Client client = host.Connect();
            host.Run(20);

            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {childId}", $"spawn {grandchildId}" }, client.Log);
            CollectionAssert.AreEqual(new[] { 0u, parentId, childId }, client.Spawner.Spawned.Select(spawned => spawned.ParentId));
            Assert.AreEqual(0, client.Mismatches.Count);
        }

        [Test]
        public void AChildIsObservedOnlyWhereItsParentIsEvenByItsOwner()
        {
            var host = new Host();
            Client owner = host.Connect();
            Client other = host.Connect();
            host.Run(20);
            host.Objects.Observes = host.Decide;
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint childId = host.Objects.Spawn(PrefabId, owner.PeerId(host));
            host.Run(10);
            host.Hidden.Add((parentId, owner.PeerId(host)));
            host.Objects.RebuildObservers(parentId);
            host.Run(10);

            Assert.IsTrue(host.Objects.IsObserver(childId, owner.PeerId(host)));
            Assert.IsTrue(host.Objects.SetParent(childId, parentId, 5));
            host.Run(10);

            Assert.IsFalse(host.Objects.IsObserver(childId, owner.PeerId(host)));
            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {childId}", $"despawn {parentId}", $"despawn {childId}" }, owner.Log);
            Assert.AreEqual(1, other.ParentChanges.Count);
            Assert.AreEqual(0, owner.ParentChanges.Count);

            host.Hidden.Clear();
            host.Objects.RebuildObservers(parentId);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {childId}" }, owner.Log.Skip(4));
            Assert.AreEqual(parentId, owner.Spawner.Spawned.Last().ParentId);
            Assert.IsTrue(host.Objects.IsObserver(childId, owner.PeerId(host)));
            Assert.AreEqual(0, owner.Mismatches.Count + other.Mismatches.Count);
        }

        [Test]
        public void WhenTheParentLeavesAPeerTheSubtreeLeavesFirstFromTheLeaves()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            host.Objects.Observes = host.Decide;
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint childId = host.Objects.Spawn(PrefabId, 0);
            uint grandchildId = host.Objects.Spawn(PrefabId, 0);
            host.Objects.SetParent(childId, parentId, 1);
            host.Objects.SetParent(grandchildId, childId, 1);
            host.Run(10);

            host.Hidden.Add((parentId, client.PeerId(host)));
            host.Objects.RebuildObservers();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"despawn {grandchildId}", $"despawn {childId}", $"despawn {parentId}" }, client.Log.Skip(3));
            Assert.AreEqual(0, client.Objects.Count);
            Assert.AreEqual(0, host.Objects.ObserversOf(grandchildId).Count);
        }

        [Test]
        public void DespawningAParentDespawnsTheWholeTreeFromTheLeaves()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint firstId = host.Objects.Spawn(PrefabId, 0);
            uint secondId = host.Objects.Spawn(PrefabId, 0);
            uint grandchildId = host.Objects.Spawn(PrefabId, 0);
            host.Objects.SetParent(firstId, parentId, 1);
            host.Objects.SetParent(secondId, parentId, 1);
            host.Objects.SetParent(grandchildId, firstId, 1);
            var despawned = new List<uint>();
            host.Objects.OnDespawned += despawned.Add;
            host.Run(10);

            Assert.IsTrue(host.Objects.Despawn(parentId));
            host.Run(10);

            CollectionAssert.AreEqual(new[] { secondId, grandchildId, firstId, parentId }, despawned);
            CollectionAssert.AreEqual(despawned.Select(objectId => $"despawn {objectId}"), client.Log.Skip(4));
            Assert.AreEqual(0, host.Objects.Count);
            Assert.AreEqual(0, client.Objects.Count);
        }

        [Test]
        public void MovingAParentMovesItsTreeAndEachChildGetsTheSceneMove()
        {
            var host = new Host();
            Client both = host.Connect();
            Client blue = host.Connect();
            host.Run(20);
            NetworkScene redRoom = host.Scenes.Load(Room, new[] { both.PeerId(host) }, ScenePhysics.Own);
            NetworkScene blueRoom = host.Scenes.Load(Room, new[] { both.PeerId(host), blue.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);
            uint parentId = host.Objects.Spawn(PrefabId, 0, redRoom);
            uint childId = host.Objects.Spawn(PrefabId, 0, redRoom);
            host.Objects.SetParent(childId, parentId, 1);
            host.Run(10);

            Assert.IsTrue(host.Objects.MoveToScene(parentId, blueRoom, 9));
            host.Run(10);

            Assert.IsTrue(host.Objects.TryGet(childId, out ObjectRow row));
            Assert.AreEqual(blueRoom, row.Scene);
            CollectionAssert.AreEqual(new[] { parentId, childId }, both.Moves.Select(move => move.ObjectId));
            Assert.IsTrue(both.Moves.All(move => move.Tick == 9 && move.Scene == blueRoom && move.PreviousScene == redRoom));
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {parentId}", $"spawn {childId}" }, blue.Log);
            Assert.AreEqual(parentId, blue.Spawner.Spawned[1].ParentId);
            Assert.AreEqual(0, both.Mismatches.Count + blue.Mismatches.Count);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void AClientRefusesAParentOrAChildItDoesNotKnow(int which)
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint objectId = host.Objects.Spawn(PrefabId, 0);
            host.Run(10);
            var payloads = new[]
            {
                (TestObjects.SpawnId, TestObjects.ChildSpawn(500, PrefabId, 77), 77u),
                (TestObjects.ParentChangeId, TestObjects.ParentChange(objectId, 78, 3), 78u),
                (TestObjects.ParentChangeId, TestObjects.ParentChange(79, objectId, 3), 79u),
            };

            host.Server.Send(client.PeerId(host), payloads[which].Item1, payloads[which].Item2);
            host.Run(10);

            ObjectMismatchArgs mismatch = client.Mismatches.Single();
            Assert.AreEqual(ObjectMismatchKind.UnknownObject, mismatch.Kind);
            Assert.AreEqual(payloads[which].Item3, mismatch.ObjectId);
            Assert.AreEqual(0, client.ParentChanges.Count);
            CollectionAssert.AreEqual(new[] { $"spawn {objectId}", $"despawn {objectId}" }, client.Log);
        }

        [Test]
        public void TheClientEndsChildrenBeforeTheirParentWhenItsSessionEnds()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint childId = host.Objects.Spawn(PrefabId, 0);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint otherId = host.Objects.Spawn(PrefabId, 0);
            host.Objects.SetParent(childId, parentId, 1);
            host.Run(10);

            client.Session.Stop();

            CollectionAssert.AreEqual(new[] { $"despawn {otherId}", $"despawn {childId}", $"despawn {parentId}" }, client.Log.Skip(3));
        }

        private sealed class Host
        {
            public readonly LoopbackListener Listener = new LoopbackListener(64);
            public readonly ServerSession Server;
            public readonly ServerObjects Objects;
            public readonly List<ulong> StartedPeers = new List<ulong>();
            public readonly List<Client> Clients = new List<Client>();
            public readonly HashSet<(uint, ulong)> Hidden = new HashSet<(uint, ulong)>();
            public TimeSpan Now = TimeSpan.Zero;

            public Host()
            {
                Server = new ServerSession(
                    TestObjects.Schema(),
                    new SessionConfig(),
                    new SessionLimits(),
                    new MessageDispatcher(TestObjects.Schema()),
                    TestBundles.Protocol(TestObjects.Channels()));
                Objects = new ServerObjects(Server, TestObjects.Protocol(TestObjects.Channels()), Read, TestObjects.SceneProtocol(TestObjects.Channels()));
                Server.OnRemoteConnectionState += args =>
                {
                    if (args.State == ConnectionState.Started)
                    {
                        StartedPeers.Add(args.PeerId);
                    }
                };
                Server.Start(Listener);
            }

            public ServerScenes Scenes => Objects.Scenes;

            public bool Decide(uint objectId, ulong peerId) => !Hidden.Contains((objectId, peerId));

            public Client Connect()
            {
                var client = new Client(this);
                Clients.Add(client);
                return client;
            }

            public void Run(int steps)
            {
                for (int step = 0; step < steps; step++)
                {
                    Now += TimeSpan.FromMilliseconds(16);
                    Server.Tick(Now);
                    foreach (Client client in Clients)
                    {
                        client.Session.Tick(Now);
                    }

                    Server.Flush();
                    foreach (Client client in Clients)
                    {
                        client.Session.Flush();
                    }
                }
            }

            private static SpawnData Read(uint objectId) =>
                new SpawnData(0xF1, Vector3.Zero, Quaternion.Identity, Vector3.One, null);
        }

        private sealed class Client
        {
            public readonly ClientSession Session;
            public readonly ClientObjects Objects;
            public readonly List<string> Log = new List<string>();
            public readonly RecordingSpawner Spawner;
            public readonly List<ObjectMismatchArgs> Mismatches = new List<ObjectMismatchArgs>();
            public readonly List<ObjectSceneMovedArgs> Moves = new List<ObjectSceneMovedArgs>();
            public readonly List<ObjectParentChangedArgs> ParentChanges = new List<ObjectParentChangedArgs>();
            private readonly int index;

            public Client(Host host)
            {
                index = host.Clients.Count;
                Spawner = new RecordingSpawner(Log);
                Session = new ClientSession(
                    TestObjects.Schema(),
                    new SessionConfig(),
                    new SessionLimits(),
                    new MessageDispatcher(TestObjects.Schema()),
                    TestBundles.Protocol(TestObjects.Channels()));
                Objects = new ClientObjects(Session, TestObjects.Protocol(TestObjects.Channels()), Spawner, TestObjects.SceneProtocol(TestObjects.Channels()), new SceneHost(Log));
                Objects.OnObjectMismatch += Mismatches.Add;
                Objects.OnSceneMoved += Moves.Add;
                Objects.OnParentChanged += ParentChanges.Add;
                Session.Start(host.Listener.Connect(), host.Now);
            }

            public ulong PeerId(Host host) => Objects.LocalPeerId != 0 ? Objects.LocalPeerId : host.StartedPeers[index];
        }

        private sealed class RecordingSpawner : IObjectSpawner
        {
            public readonly List<SpawnedObject> Spawned = new List<SpawnedObject>();
            private readonly List<string> log;

            public RecordingSpawner(List<string> log)
            {
                this.log = log;
            }

            public SpawnResult Spawn(in SpawnedObject spawned)
            {
                Spawned.Add(spawned);
                log.Add($"spawn {spawned.ObjectId}");
                return SpawnResult.Spawned;
            }

            public void Despawn(uint objectId) => log.Add($"despawn {objectId}");
        }

        private sealed class SceneHost : ISceneHost
        {
            private readonly List<string> log;

            public SceneHost(List<string> log)
            {
                this.log = log;
            }

            public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed)
            {
                log.Add($"load {sceneId:X}");
                loaded();
                return true;
            }

            public void Unload(NetworkScene scene, Action unloaded)
            {
                log.Add("unload");
                unloaded();
            }
        }
    }
}
