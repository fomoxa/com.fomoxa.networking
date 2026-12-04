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
    public sealed class NestedObjectsTest
    {
        private const uint PrefabId = 0xA1;
        private const ulong OuterSceneObjectId = 0xABCD_0001_0000_0007;
        private const ulong InnerSceneObjectId = 0xABCD_0001_0000_0008;

        [Test]
        public void ANestedSpawnCarriesItsParentAndIndexAndAPeerThatStartsLaterGetsItAfterTheParent()
        {
            var host = new Host();
            Client early = host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint nestedId = host.Objects.SpawnNested(parentId, 2, 0);
            host.Run(10);
            Client late = host.Connect();
            host.Run(20);

            Assert.IsTrue(host.Objects.TryGet(nestedId, out ObjectRow row));
            Assert.IsTrue(row.IsNested);
            Assert.AreEqual(2, row.NestedIndex);
            Assert.AreEqual(parentId, row.ParentId);
            Assert.AreEqual(0u, row.PrefabId);
            CollectionAssert.AreEqual(new[] { nestedId }, host.Objects.ChildrenOf(parentId));
            foreach (Client client in new[] { early, late })
            {
                CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {nestedId}" }, client.Log);
                SpawnedObject spawned = client.Spawner.Spawned[1];
                Assert.IsTrue(spawned.IsNested);
                Assert.AreEqual(2, spawned.NestedIndex);
                Assert.AreEqual(parentId, spawned.ParentId);
                Assert.AreEqual(0u, spawned.PrefabId);
                Assert.IsTrue(client.Objects.TryGet(nestedId, out ObjectRow clientRow));
                Assert.IsTrue(clientRow.IsNested);
                Assert.AreEqual(2, clientRow.NestedIndex);
                Assert.AreEqual(0, client.Mismatches.Count);
            }
        }

        [Test]
        public void SpawnNestedRefusesAMissingParentOrATakenPlaceAndANestedObjectKeepsItsParent()
        {
            var host = new Host();
            host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint otherId = host.Objects.Spawn(PrefabId, 0);
            uint nestedId = host.Objects.SpawnNested(parentId, 0, 0);

            Assert.Throws<ArgumentException>(() => host.Objects.SpawnNested(999, 0, 0));
            Assert.Throws<ArgumentException>(() => host.Objects.SpawnNested(parentId, 0, 0));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(nestedId, otherId, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(nestedId, 0, 1));
            Assert.Throws<ArgumentException>(() => host.Objects.MoveToScene(nestedId, default, 1));
            Assert.IsTrue(host.Objects.SetParent(otherId, nestedId, 1));

            Assert.IsTrue(host.Objects.Despawn(nestedId));
            uint again = host.Objects.SpawnNested(parentId, 0, 0);

            Assert.AreNotEqual(nestedId, again);
            Assert.IsFalse(host.Objects.TryGet(otherId, out ObjectRow _));
        }

        [Test]
        public void ANestedObjectGoesOnlyToPeersThatObserveItsParent()
        {
            var host = new Host();
            Client seen = host.Connect();
            Client blind = host.Connect();
            host.Run(20);
            host.Objects.Observes = host.Decide;
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            host.Hidden.Add((parentId, blind.PeerId(host)));
            host.Objects.RebuildObservers(parentId);
            uint nestedId = host.Objects.SpawnNested(parentId, 0, blind.PeerId(host));
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {nestedId}" }, seen.Log);
            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"despawn {parentId}" }, blind.Log);
            Assert.IsFalse(host.Objects.IsObserver(nestedId, blind.PeerId(host)));

            host.Hidden.Clear();
            host.Objects.RebuildObservers(parentId);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"spawn {parentId}", $"spawn {nestedId}" }, blind.Log.Skip(2));
            Assert.AreEqual(0, seen.Mismatches.Count + blind.Mismatches.Count);
        }

        [TestCase(0, ObjectMismatchKind.UnknownObject, 77u)]
        [TestCase(1, ObjectMismatchKind.DuplicateObject, 501u)]
        [TestCase(2, ObjectMismatchKind.InvalidSpawn, 0u)]
        [TestCase(3, ObjectMismatchKind.InvalidSpawn, 0u)]
        public void AClientRefusesANestedSpawnItCannotPlaceAndANestedObjectThatChangesParent(int which, ObjectMismatchKind kind, uint objectId)
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint nestedId = host.Objects.SpawnNested(parentId, 4, 0);
            host.Run(10);
            var payloads = new[]
            {
                (TestObjects.NestedSpawnId, TestObjects.NestedSpawn(500, 77, 0)),
                (TestObjects.NestedSpawnId, TestObjects.NestedSpawn(501, parentId, 4)),
                (TestObjects.NestedSpawnId, TestObjects.NestedSpawn(502, 0, 0)),
                (TestObjects.ParentChangeId, TestObjects.ParentChange(nestedId, 0, 3)),
            };

            host.Server.Send(client.PeerId(host), payloads[which].Item1, payloads[which].Item2);
            host.Run(10);

            ObjectMismatchArgs mismatch = client.Mismatches.Single();
            Assert.AreEqual(kind, mismatch.Kind);
            Assert.AreEqual(objectId == 0 ? (which == 2 ? 502u : nestedId) : objectId, mismatch.ObjectId);
            Assert.AreEqual(0, client.ParentChanges.Count);
        }

        [Test]
        public void DespawningTheParentDespawnsItsNestedObjectsFromTheLeaves()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint parentId = host.Objects.Spawn(PrefabId, 0);
            uint firstId = host.Objects.SpawnNested(parentId, 0, 0);
            uint innerId = host.Objects.SpawnNested(firstId, 0, 0);
            uint secondId = host.Objects.SpawnNested(parentId, 1, 0);
            host.Run(10);

            host.Objects.Despawn(parentId);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"despawn {secondId}", $"despawn {innerId}", $"despawn {firstId}", $"despawn {parentId}" }, client.Log.Skip(4));
            Assert.AreEqual(0, client.Objects.Count);
        }

        [Test]
        public void ASceneObjectNestedUnderASceneObjectSpawnsWithItsParent()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            uint outerId = host.Objects.SpawnScene(OuterSceneObjectId, 0);

            Assert.Throws<ArgumentException>(() => host.Objects.SpawnScene(InnerSceneObjectId, 0, default, 999));

            uint innerId = host.Objects.SpawnScene(InnerSceneObjectId, 0, default, outerId);
            host.Run(10);

            Assert.IsTrue(client.Objects.TryGet(innerId, out ObjectRow row));
            Assert.AreEqual(outerId, row.ParentId);
            Assert.AreEqual(InnerSceneObjectId, row.SceneObjectId);
            Assert.AreEqual(outerId, client.Spawner.Spawned[1].ParentId);
            Assert.Throws<ArgumentException>(() => host.Objects.SetParent(innerId, 0, 1));
            Assert.AreEqual(0, client.Mismatches.Count);

            host.Objects.Despawn(outerId);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"despawn {innerId}", $"despawn {outerId}" }, client.Log.Skip(2));
        }

        [Test]
        public void WhenTheOwnerLeavesATreeItOwnsDespawnsFromItsRoot()
        {
            var host = new Host();
            Client owner = host.Connect();
            Client other = host.Connect();
            host.Run(20);
            ulong ownerId = owner.PeerId(host);
            uint parentId = host.Objects.Spawn(PrefabId, ownerId);
            uint nestedId = host.Objects.SpawnNested(parentId, 0, ownerId);
            var despawned = new List<uint>();
            var asked = new List<uint>();
            host.Objects.Despawner = objectId =>
            {
                asked.Add(objectId);
                host.Objects.Despawn(objectId);
            };
            host.Objects.OnDespawned += despawned.Add;
            host.Run(10);

            owner.Session.Stop();
            host.Run(20);

            CollectionAssert.AreEqual(new[] { parentId, nestedId }, asked);
            CollectionAssert.AreEqual(new[] { nestedId, parentId }, despawned);
            CollectionAssert.AreEqual(new[] { $"despawn {nestedId}", $"despawn {parentId}" }, other.Log.Skip(2));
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
