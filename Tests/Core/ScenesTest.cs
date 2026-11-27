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
    public sealed class ScenesTest
    {
        private const uint PrefabId = 0xA1;
        private const uint Arena = 0x5C_0001;
        private const uint Lobby = 0x5C_0002;
        private const uint Room = 0x5C_0003;

        [Test]
        public void APeerGetsTheGlobalScenesBeforeAnySpawnAndObjectsOfAPendingSceneWait()
        {
            var host = new Host();
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            uint outside = host.Objects.Spawn(PrefabId, 0);
            uint inside = host.Objects.Spawn(PrefabId, 0, arena);
            Client client = host.Connect(manual: true);
            host.Run(20);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}", $"spawn {outside}" }, client.Log);
            Assert.IsFalse(host.Objects.IsObserver(inside, client.PeerId(host)));

            client.Scenes.CompleteNext();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}", $"spawn {outside}", $"spawn {inside}" }, client.Log);
            Assert.AreEqual(arena, client.Spawner.Spawned[1].Scene);
            Assert.IsTrue(host.Scenes.HasLoaded(client.PeerId(host), arena));
        }

        [Test]
        public void AnOwnerSeesItsObjectOnlyAfterLoadingTheScene()
        {
            var host = new Host();
            Client owner = host.Connect(manual: true);
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, owner.PeerId(host), arena);
            host.Run(10);

            Assert.IsFalse(host.Objects.IsObserver(objectId, owner.PeerId(host)));
            owner.Scenes.CompleteNext();
            host.Run(10);

            Assert.IsTrue(host.Objects.IsObserver(objectId, owner.PeerId(host)));
            Assert.IsTrue(owner.Objects.IsOwner(objectId));
        }

        [Test]
        public void ReplacingTheGlobalScenesDespawnsTheirObjectsBeforeTheUnload()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            var removed = new List<NetworkScene>();
            var added = new List<NetworkScene>();
            host.Scenes.OnSceneRemoved += removed.Add;
            host.Scenes.OnSceneAdded += added.Add;
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);
            uint first = host.Objects.Spawn(PrefabId, 0, arena);
            uint second = host.Objects.Spawn(PrefabId, 0, arena);
            host.Run(10);
            client.Log.Clear();

            NetworkScene lobby = host.Scenes.LoadGlobal(new[] { Lobby }, replace: true)[0];
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"despawn {second}", $"despawn {first}", $"unload {Arena:X}", $"load {Lobby:X}" }, client.Log);
            CollectionAssert.AreEqual(new[] { lobby }, host.Scenes.Global);
            CollectionAssert.AreEqual(new[] { arena, lobby }, added);
            CollectionAssert.AreEqual(new[] { arena }, removed);
            Assert.AreEqual(0, host.Objects.Count);
        }

        [Test]
        public void ADespawnerRunsForEveryObjectOfAnUnloadedSceneInReverseSpawnOrder()
        {
            var host = new Host();
            host.Connect();
            host.Run(20);
            var despawned = new List<uint>();
            host.Objects.Despawner = objectId =>
            {
                despawned.Add(objectId);
                host.Objects.Despawn(objectId);
            };
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            uint first = host.Objects.Spawn(PrefabId, 0, arena);
            uint outside = host.Objects.Spawn(PrefabId, 0);
            uint second = host.Objects.Spawn(PrefabId, 0, arena);

            host.Scenes.UnloadGlobal(new[] { arena });

            CollectionAssert.AreEqual(new[] { second, first }, despawned);
            Assert.IsTrue(host.Objects.TryGet(outside, out _));
        }

        [Test]
        public void APerPeerSceneReachesOnlyItsPeersAndHidesItsObjectsFromOthers()
        {
            var host = new Host();
            Client member = host.Connect();
            Client other = host.Connect();
            host.Run(20);

            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host), 999UL });
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, room);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {objectId}" }, member.Log);
            Assert.AreEqual(0, other.Log.Count);
            CollectionAssert.AreEqual(new[] { member.PeerId(host) }, host.Scenes.PeersOf(room));
            Assert.AreEqual(0, host.Scenes.AddPeers(room, new[] { member.PeerId(host) }));
            Assert.AreEqual(1, host.Scenes.AddPeers(room, new[] { other.PeerId(host) }));
        }

        [Test]
        public void TwoInstancesOfOneAssetKeepTheirPeersAndObjectsApart()
        {
            var host = new Host();
            Client red = host.Connect();
            Client blue = host.Connect();
            host.Run(20);

            NetworkScene redRoom = host.Scenes.Load(Room, new[] { red.PeerId(host) }, ScenePhysics.Own);
            NetworkScene blueRoom = host.Scenes.Load(Room, new[] { blue.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);
            uint redObject = host.Objects.Spawn(PrefabId, 0, redRoom);
            uint blueObject = host.Objects.Spawn(PrefabId, 0, blueRoom);
            host.Run(10);

            Assert.AreNotEqual(redRoom, blueRoom);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {redObject}" }, red.Log);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {blueObject}" }, blue.Log);
            CollectionAssert.AreEqual(new[] { redRoom }, red.Objects.LoadedScenes);
            CollectionAssert.AreEqual(new[] { blueRoom }, blue.Objects.LoadedScenes);
            CollectionAssert.AreEquivalent(new[] { redRoom, blueRoom }, host.Scenes.InstancesOf(Room));
            CollectionAssert.AreEqual(new[] { redRoom }, host.Scenes.ScenesOf(red.PeerId(host)));
            Assert.AreEqual(Room, host.Scenes.SceneIdOf(blueRoom));
            CollectionAssert.AreEqual(new[] { ScenePhysics.Own }, red.Scenes.Physics);

            host.Scenes.Unload(redRoom);
            host.Run(10);

            Assert.IsTrue(host.Objects.TryGet(blueObject, out _));
            Assert.IsFalse(host.Objects.TryGet(redObject, out _));
            CollectionAssert.AreEqual(new[] { blueRoom }, host.Scenes.InstancesOf(Room));
        }

        [Test]
        public void ASecondInstanceOfAnAssetNeedsItsOwnPhysics()
        {
            var host = new Host();
            Client member = host.Connect();
            host.Run(20);
            host.Scenes.Load(Room, new[] { member.PeerId(host) });

            Assert.Throws<ArgumentException>(() => host.Scenes.Load(Room, new[] { member.PeerId(host) }));
            Assert.Throws<ArgumentException>(() => host.Scenes.LoadGlobal(new[] { Room }));
            Assert.AreEqual(1, host.Scenes.InstancesOf(Room).Count);
            Assert.AreNotEqual(default(NetworkScene), host.Scenes.Load(Room, new[] { member.PeerId(host) }, ScenePhysics.Own));
        }

        [Test]
        public void InstanceIdsGrowFromOneAndStartAgainAfterTheServerStops()
        {
            var host = new Host();
            host.Connect();
            host.Run(20);

            NetworkScene first = host.Scenes.Load(Room, new ulong[0], ScenePhysics.Own);
            host.Scenes.Unload(first);
            NetworkScene second = host.Scenes.Load(Room, new ulong[0], ScenePhysics.Own);
            NetworkScene global = host.Scenes.LoadGlobal(new[] { Arena })[0];

            Assert.AreEqual(new[] { 1u, 2u, 3u }, new[] { first.Id, second.Id, global.Id });
            Assert.IsFalse(host.Scenes.Contains(first));

            host.Server.Stop();
            host.Server.Start(host.Listener);

            Assert.AreEqual(1u, host.Scenes.Load(Room, new ulong[0]).Id);
        }

        [Test]
        public void AGlobalSceneAndAPerPeerInstanceOfTheSameAssetAreTwoInstances()
        {
            var host = new Host();
            Client member = host.Connect();
            Client other = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);

            NetworkScene global = host.Scenes.LoadGlobal(new[] { Room }, physics: ScenePhysics.Own)[0];
            host.Run(10);

            Assert.AreNotEqual(room, global);
            Assert.IsFalse(host.Scenes.IsGlobal(room));
            Assert.IsTrue(host.Scenes.IsGlobal(global));
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"load {Room:X}" }, member.Log);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}" }, other.Log);
            Assert.Throws<ArgumentException>(() => host.Scenes.AddPeers(global, new[] { member.PeerId(host) }));
            Assert.Throws<ArgumentException>(() => host.Scenes.RemovePeers(global, new[] { member.PeerId(host) }));
            Assert.Throws<ArgumentException>(() => host.Scenes.Unload(global));
            Assert.Throws<ArgumentException>(() => host.Scenes.UnloadGlobal(new[] { room }));
        }

        [Test]
        public void RemovingThePeersOfARoomDespawnsForThemAndKeepsTheRoomUntilItIsUnloaded()
        {
            var host = new Host();
            Client leaving = host.Connect();
            Client staying = host.Connect();
            host.Run(20);
            var removed = new List<NetworkScene>();
            host.Scenes.OnSceneRemoved += removed.Add;
            NetworkScene room = host.Scenes.Load(Room, new[] { leaving.PeerId(host), staying.PeerId(host) });
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, room);
            host.Run(10);
            leaving.Log.Clear();

            Assert.AreEqual(1, host.Scenes.RemovePeers(room, new[] { leaving.PeerId(host), 999UL }));
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"despawn {objectId}", $"unload {Room:X}" }, leaving.Log);
            Assert.IsTrue(host.Objects.IsObserver(objectId, staying.PeerId(host)));

            host.Scenes.RemovePeers(room, new[] { staying.PeerId(host) });
            host.Run(10);

            Assert.AreEqual(0, removed.Count);
            Assert.IsTrue(host.Scenes.Contains(room));
            Assert.IsTrue(host.Objects.TryGet(objectId, out _));

            host.Scenes.Unload(room);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { room }, removed);
            Assert.IsFalse(host.Scenes.Contains(room));
            Assert.AreEqual(0, host.Objects.Count);
        }

        [Test]
        public void ARoomOutlivesItsLastPeerDisconnectingUntilItIsUnloaded()
        {
            var host = new Host();
            Client member = host.Connect();
            host.Run(20);
            var removed = new List<NetworkScene>();
            host.Scenes.OnSceneRemoved += removed.Add;
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            uint objectId = host.Objects.Spawn(PrefabId, 0, room);
            host.Run(10);

            host.Server.Disconnect(member.PeerId(host));

            Assert.IsTrue(host.Scenes.Contains(room));
            Assert.AreEqual(0, host.Scenes.PeersOf(room).Count);
            Assert.IsTrue(host.Objects.TryGet(objectId, out _));
            Assert.AreEqual(0, removed.Count);

            host.Scenes.Unload(room);

            CollectionAssert.AreEqual(new[] { room }, removed);
            Assert.IsFalse(host.Objects.TryGet(objectId, out _));
        }

        [Test]
        public void ThePeerLoadedEventNamesThePeerAndTheInstance()
        {
            var host = new Host();
            Client member = host.Connect(manual: true);
            host.Run(20);
            var reports = new List<(ulong, NetworkScene)>();
            host.Scenes.OnPeerLoaded += (peerId, scene) => reports.Add((peerId, scene));
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            host.Run(10);

            Assert.AreEqual(0, reports.Count);
            member.Scenes.CompleteNext();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { (member.PeerId(host), room) }, reports);
        }

        [Test]
        public void TheClientReportsTheStartAndTheEndOfEveryStep()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);
            var events = new List<string>();
            client.Objects.OnSceneLoadStarted += (scene, sceneId) => events.Add($"started {scene.Id} {sceneId:X}");
            client.Objects.OnSceneLoaded += scene => events.Add($"loaded {scene.Id}");
            client.Objects.OnSceneUnloaded += scene => events.Add($"unloaded {scene.Id}");
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            Assert.AreEqual(Arena, client.Objects.SceneIdOf(arena));
            client.Scenes.CompleteNext();
            host.Run(10);
            host.Scenes.UnloadGlobal(new[] { arena });
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"started {arena.Id} {Arena:X}", $"loaded {arena.Id}", $"unloaded {arena.Id}" }, events);
            Assert.AreEqual(0u, client.Objects.SceneIdOf(arena));
        }

        [Test]
        public void TheClientReportsProgressOnlyForTheRunningLoadAndClampsIt()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);
            var reports = new List<(NetworkScene, float)>();
            client.Objects.OnSceneLoadProgress += (scene, progress) => reports.Add((scene, progress));
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            client.Scenes.ReportNext(0.25f);
            client.Scenes.ReportNext(1.5f);
            client.Scenes.ReportNext(-1f);
            client.Scenes.ReportNext(float.NaN);
            Action<float> finished = client.Scenes.LastProgress;
            client.Scenes.CompleteNext();
            host.Run(10);
            finished(0.5f);

            CollectionAssert.AreEqual(new[] { (arena, 0.25f), (arena, 1f), (arena, 0f), (arena, 0f) }, reports);
        }

        [Test]
        public void TheClientRunsSceneStepsInOrderAndAnUnloadDropsAPendingLoad()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);

            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            NetworkScene lobby = host.Scenes.LoadGlobal(new[] { Lobby })[0];
            host.Run(10);
            host.Scenes.UnloadGlobal(new[] { lobby });
            host.Run(10);
            client.Scenes.CompleteNext();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}" }, client.Log);
            CollectionAssert.AreEquivalent(new[] { arena }, client.Objects.LoadedScenes);
        }

        [Test]
        public void AReconnectKeepsLoadedScenesAndTheFullLoadUnloadsTheRest()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            IReadOnlyList<NetworkScene> scenes = host.Scenes.LoadGlobal(new[] { Arena, Lobby });
            host.Run(10);
            client.Session.Stop();
            host.Run(5);
            host.Scenes.UnloadGlobal(new[] { scenes[0] });
            client.Log.Clear();

            client.Session.Start(host.Listener.Connect(), host.Now);
            host.Run(20);
            uint objectId = host.Objects.Spawn(PrefabId, 0, scenes[1]);
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"unload {Arena:X}", $"spawn {objectId}" }, client.Log);
            CollectionAssert.AreEquivalent(new[] { scenes[1] }, client.Objects.LoadedScenes);
        }

        [Test]
        public void AFullLoadReplacesAKeptInstanceWhoseAssetDiffers()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);
            client.Session.Stop();
            host.Run(5);
            host.Server.Stop();
            host.Server.Start(host.Listener);
            NetworkScene lobby = host.Scenes.LoadGlobal(new[] { Lobby })[0];
            client.Log.Clear();

            client.Session.Start(host.Listener.Connect(), host.Now);
            host.Run(20);

            Assert.AreEqual(arena, lobby);
            CollectionAssert.AreEqual(new[] { $"unload {Arena:X}", $"load {Lobby:X}" }, client.Log);
            Assert.AreEqual(Lobby, client.Objects.SceneIdOf(lobby));
            Assert.IsTrue(host.Scenes.HasLoaded(client.PeerId(host), lobby));
        }

        [Test]
        public void AStopDuringALoadLetsTheLoadFinishAndTheFullLoadUnloadsItAfterwards()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);
            client.Session.Stop();
            host.Run(5);
            host.Scenes.UnloadGlobal(new[] { arena });
            NetworkScene lobby = host.Scenes.LoadGlobal(new[] { Lobby })[0];

            client.Session.Start(host.Listener.Connect(), host.Now);
            host.Run(20);
            CollectionAssert.AreEqual(new[] { $"load {Arena:X}" }, client.Log);

            client.Scenes.CompleteNext();
            host.Run(10);
            client.Scenes.CompleteNext();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}", $"unload {Arena:X}", $"load {Lobby:X}" }, client.Log);
            CollectionAssert.AreEquivalent(new[] { lobby }, client.Objects.LoadedScenes);
            Assert.IsFalse(host.Scenes.HasLoaded(client.PeerId(host), arena));
            Assert.IsTrue(host.Scenes.HasLoaded(client.PeerId(host), lobby));
        }

        [Test]
        public void AnUnloadOfTheSceneBeingLoadedRunsAfterTheLoad()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            host.Scenes.UnloadGlobal(new[] { arena });
            host.Run(10);
            client.Scenes.CompleteNext();
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}", $"unload {Arena:X}" }, client.Log);
            Assert.AreEqual(0, client.Objects.LoadedScenes.Count);
            Assert.IsFalse(host.Scenes.HasLoaded(client.PeerId(host), arena));
        }

        [Test]
        public void AHostThatLoadsSynchronouslyRunsEveryStepInOrder()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);

            IReadOnlyList<NetworkScene> scenes = host.Scenes.LoadGlobal(new[] { Arena, Lobby, Room });
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"load {Arena:X}", $"load {Lobby:X}", $"load {Room:X}" }, client.Log);
            Assert.IsTrue(scenes.All(scene => host.Scenes.HasLoaded(client.PeerId(host), scene)));
        }

        [Test]
        public void LoadingAGlobalSceneAgainReturnsItsInstanceAndSendsNothing()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            var added = new List<NetworkScene>();
            host.Scenes.OnSceneAdded += added.Add;
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            NetworkScene again = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            Assert.AreEqual(arena, again);
            CollectionAssert.AreEqual(new[] { arena }, added);
            CollectionAssert.AreEqual(new[] { $"load {Arena:X}" }, client.Log);
        }

        [Test]
        public void RemovingAPeerOutsideTheRoomChangesNothing()
        {
            var host = new Host();
            Client member = host.Connect();
            Client outsider = host.Connect();
            host.Run(20);
            var removed = new List<NetworkScene>();
            host.Scenes.OnSceneRemoved += removed.Add;
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            host.Run(10);

            Assert.AreEqual(0, host.Scenes.RemovePeers(room, new[] { outsider.PeerId(host) }));
            host.Run(10);

            CollectionAssert.AreEqual(new[] { member.PeerId(host) }, host.Scenes.PeersOf(room));
            Assert.AreEqual(0, outsider.Log.Count);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}" }, member.Log);
            Assert.AreEqual(0, removed.Count);
        }

        [Test]
        public void AnUnknownSceneStopsTheClientWithPrefabMismatch()
        {
            var host = new Host();
            Client client = host.Connect();
            client.Scenes.Unknown.Add(Arena);
            host.Run(20);

            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            Assert.AreEqual(ObjectMismatchKind.UnknownScene, client.Mismatches.Single().Kind);
            Assert.AreEqual(arena, client.Mismatches.Single().Scene);
            Assert.AreEqual(StopReason.PrefabMismatch, client.Stopped.Single().Reason);
        }

        [Test]
        public void ALoadThatFailsLaterStopsTheClientWithPrefabMismatch()
        {
            var host = new Host();
            Client client = host.Connect(manual: true);
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            host.Run(10);

            client.Scenes.FailNext();
            host.Run(10);

            Assert.AreEqual(ObjectMismatchKind.UnknownScene, client.Mismatches.Single().Kind);
            Assert.AreEqual(arena, client.Mismatches.Single().Scene);
            Assert.AreEqual(StopReason.PrefabMismatch, client.Stopped.Single().Reason);
            Assert.AreEqual(0, client.Objects.LoadedScenes.Count);
        }

        [Test]
        public void ASpawnInASceneTheClientHasNotLoadedIsInvalid()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            var spawn = new ObjectSpawn { ObjectId = 7, PrefabId = PrefabId, Scene = 5 };

            host.Server.Send(client.PeerId(host), TestObjects.SpawnId, ObjectSpawnNetAdapter.Instance.Encode(spawn).Span);
            host.Run(10);

            Assert.AreEqual(ObjectMismatchKind.InvalidSpawn, client.Mismatches.Single().Kind);
            Assert.AreEqual(StopReason.ObjectMismatch, client.Stopped.Single().Reason);
        }

        [Test]
        public void ASceneObjectOfAnInstanceCarriesTheInstance()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new[] { client.PeerId(host) });
            host.Run(10);

            uint objectId = host.Objects.SpawnScene(((ulong)Room << 32) | 4, 0, room);
            host.Run(10);

            Assert.AreEqual(objectId, client.Spawner.Spawned.Single().ObjectId);
            Assert.AreEqual(room, client.Spawner.Spawned.Single().Scene);
            Assert.AreEqual(0, client.Mismatches.Count);
        }

        [TestCase(Arena, 1u)]
        [TestCase(Room, 9u)]
        public void ASceneObjectWhoseAssetDiffersFromItsInstanceOrOfAnUnloadedInstanceIsInvalid(uint asset, uint scene)
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            host.Scenes.Load(Room, new[] { client.PeerId(host) });
            host.Run(10);
            var sceneSpawn = new ObjectSceneSpawn { ObjectId = 7, Scene = scene, SceneObjectId = ((ulong)asset << 32) | 4 };

            host.Server.Send(client.PeerId(host), TestObjects.SceneSpawnId, ObjectSceneSpawnNetAdapter.Instance.Encode(sceneSpawn).Span);
            host.Run(10);

            Assert.AreEqual(ObjectMismatchKind.InvalidSpawn, client.Mismatches.Single().Kind);
            Assert.AreEqual(StopReason.ObjectMismatch, client.Stopped.Single().Reason);
        }

        [Test]
        public void TheSameSceneObjectIdMaySpawnOnceInEveryInstance()
        {
            var host = new Host();
            Client red = host.Connect();
            host.Run(20);
            NetworkScene first = host.Scenes.Load(Room, new[] { red.PeerId(host) }, ScenePhysics.Own);
            NetworkScene second = host.Scenes.Load(Room, new[] { red.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);
            ulong door = ((ulong)Room << 32) | 4;

            host.Objects.SpawnScene(door, 0, first);
            host.Objects.SpawnScene(door, 0, second);
            host.Run(10);

            Assert.Throws<ArgumentException>(() => host.Objects.SpawnScene(door, 0, first));
            CollectionAssert.AreEqual(new[] { first, second }, red.Spawner.Spawned.Select(spawned => spawned.Scene));
            Assert.AreEqual(0, red.Mismatches.Count);
        }

        [TestCase(0u, Room, (byte)0)]
        [TestCase(5u, 0u, (byte)0)]
        [TestCase(5u, Room, (byte)2)]
        public void ASceneRefWithoutAnInstanceAnAssetOrAKnownPhysicsModeIsInvalid(uint scene, uint sceneId, byte physics)
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            var load = new SceneLoad();
            load.Scenes.Add(new SceneRef { Scene = 4, SceneId = Arena, Physics = 0 });
            load.Scenes.Add(new SceneRef { Scene = scene, SceneId = sceneId, Physics = physics });

            host.Server.Send(client.PeerId(host), TestObjects.SceneLoadId, SceneLoadNetAdapter.Instance.Encode(load).Span);
            host.Run(10);

            Assert.AreEqual(ObjectMismatchKind.InvalidMessage, client.Mismatches.Single().Kind);
            Assert.AreEqual(StopReason.ObjectMismatch, client.Stopped.Single().Reason);
            Assert.AreEqual(0, client.Log.Count);
        }

        [Test]
        public void ALoadedReportForASceneThePeerDoesNotHaveIsIgnored()
        {
            var host = new Host();
            Client client = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new ulong[0]);
            var loaded = new SceneLoaded();
            loaded.Scenes.Add(room.Id);
            loaded.Scenes.Add(77);

            client.Session.Send(TestObjects.SceneLoadedId, SceneLoadedNetAdapter.Instance.Encode(loaded).Span);
            host.Run(10);

            Assert.IsFalse(host.Scenes.HasLoaded(client.PeerId(host), room));
            Assert.IsFalse(host.Scenes.HasLoaded(client.PeerId(host), new NetworkScene(77)));
        }

        [Test]
        public void SceneCallsCheckTheirArguments()
        {
            var host = new Host();
            host.Connect();
            host.Run(20);
            NetworkScene arena = host.Scenes.LoadGlobal(new[] { Arena })[0];
            var unknown = new NetworkScene(99);

            Assert.Throws<ArgumentException>(() => host.Scenes.LoadGlobal(new[] { 0u }));
            Assert.Throws<ArgumentException>(() => host.Scenes.Load(0, new ulong[0]));
            Assert.Throws<ArgumentException>(() => host.Scenes.UnloadGlobal(new[] { unknown }));
            Assert.Throws<ArgumentException>(() => host.Scenes.AddPeers(unknown, new ulong[0]));
            Assert.Throws<ArgumentException>(() => host.Scenes.RemovePeers(unknown, new ulong[0]));
            Assert.Throws<ArgumentException>(() => host.Scenes.Unload(unknown));
            Assert.Throws<ArgumentException>(() => host.Scenes.Unload(arena));
            Assert.Throws<ArgumentException>(() => host.Objects.Spawn(PrefabId, 0, unknown));
            Assert.Throws<ArgumentNullException>(() => host.Scenes.Load(Room, null));
            host.Objects.Observes = (objectId, peerId) =>
            {
                host.Scenes.LoadGlobal(new[] { Lobby });
                return true;
            };
            Assert.Throws<InvalidOperationException>(() => host.Objects.Spawn(PrefabId, 0));
        }

        [Test]
        public void MovingAnObjectTellsThePeersOfBothInstancesSpawnsItForNewPeersAndDespawnsItForTheRest()
        {
            var host = new Host();
            Client red = host.Connect();
            Client blue = host.Connect();
            Client both = host.Connect();
            host.Run(20);
            NetworkScene redRoom = host.Scenes.Load(Room, new[] { red.PeerId(host), both.PeerId(host) }, ScenePhysics.Own);
            NetworkScene blueRoom = host.Scenes.Load(Room, new[] { blue.PeerId(host), both.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, redRoom);
            host.Run(10);
            var added = new List<ulong>();
            host.Objects.OnObserverAdded += args => added.Add(args.PeerId);

            Assert.IsTrue(host.Objects.MoveToScene(objectId, blueRoom, 42));
            host.Run(10);

            Assert.IsTrue(host.Objects.TryGet(objectId, out ObjectRow row));
            Assert.AreEqual(blueRoom, row.Scene);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {objectId}", $"despawn {objectId}" }, red.Log);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"spawn {objectId}" }, blue.Log);
            Assert.AreEqual(blueRoom, blue.Spawner.Spawned.Single().Scene);
            CollectionAssert.AreEqual(new[] { $"load {Room:X}", $"load {Room:X}", $"spawn {objectId}" }, both.Log);
            ObjectSceneMovedArgs move = both.Moves.Single();
            Assert.AreEqual(objectId, move.ObjectId);
            Assert.AreEqual(redRoom, move.PreviousScene);
            Assert.AreEqual(blueRoom, move.Scene);
            Assert.AreEqual(42u, move.Tick);
            Assert.IsTrue(both.Objects.TryGet(objectId, out ObjectRow clientRow));
            Assert.AreEqual(blueRoom, clientRow.Scene);
            Assert.AreEqual(0, red.Moves.Count + blue.Moves.Count);
            CollectionAssert.AreEqual(new[] { blue.PeerId(host) }, added);
            CollectionAssert.AreEquivalent(new[] { blue.PeerId(host), both.PeerId(host) }, host.Objects.ObserversOf(objectId));
        }

        [Test]
        public void MovingOutOfAnInstanceShowsTheObjectToPeersOutsideIt()
        {
            var host = new Host();
            Client member = host.Connect();
            Client other = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, room);
            host.Run(10);

            Assert.IsTrue(host.Objects.MoveToScene(objectId, default, 7));
            host.Run(10);

            CollectionAssert.AreEqual(new[] { $"spawn {objectId}" }, other.Log);
            Assert.AreEqual(default(NetworkScene), other.Spawner.Spawned.Single().Scene);
            Assert.AreEqual(default(NetworkScene), member.Moves.Single().Scene);
            Assert.AreEqual(room, member.Moves.Single().PreviousScene);
        }

        [Test]
        public void MovingIntoTheCurrentInstanceSendsNothingAndAMoveChecksItsArguments()
        {
            var host = new Host();
            Client member = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, room);
            uint sceneObjectId = host.Objects.SpawnScene(((ulong)Room << 32) | 4, 0, room);
            host.Run(10);
            int logged = member.Log.Count;

            Assert.IsTrue(host.Objects.MoveToScene(objectId, room, 3));
            host.Run(10);

            Assert.AreEqual(logged, member.Log.Count);
            Assert.AreEqual(0, member.Moves.Count);
            Assert.IsFalse(host.Objects.MoveToScene(999, room, 3));
            Assert.Throws<ArgumentException>(() => host.Objects.MoveToScene(sceneObjectId, default, 3));
            Assert.Throws<ArgumentException>(() => host.Objects.MoveToScene(objectId, new NetworkScene(77), 3));
            Assert.IsTrue(host.Objects.TryGet(objectId, out ObjectRow row));
            Assert.AreEqual(room, row.Scene);
        }

        [Test]
        public void ADecisionThatThrowsDuringAMoveLeavesTheObjectWhereItWas()
        {
            var host = new Host();
            Client member = host.Connect();
            host.Run(20);
            NetworkScene first = host.Scenes.Load(Room, new[] { member.PeerId(host) }, ScenePhysics.Own);
            NetworkScene second = host.Scenes.Load(Room, new[] { member.PeerId(host) }, ScenePhysics.Own);
            host.Run(10);
            uint objectId = host.Objects.Spawn(PrefabId, 0, first);
            host.Run(10);
            host.Objects.Observes = (_, _) => throw new InvalidOperationException("rule");

            Assert.Throws<InvalidOperationException>(() => host.Objects.MoveToScene(objectId, second, 3));
            host.Run(10);

            Assert.IsTrue(host.Objects.TryGet(objectId, out ObjectRow row));
            Assert.AreEqual(first, row.Scene);
            Assert.AreEqual(0, member.Moves.Count);
        }

        [TestCase(999u, 0u, ObjectMismatchKind.UnknownObject)]
        [TestCase(1u, 77u, ObjectMismatchKind.InvalidSpawn)]
        [TestCase(2u, 0u, ObjectMismatchKind.InvalidSpawn)]
        public void AMoveTheClientCannotFollowIsAMismatch(uint objectId, uint scene, ObjectMismatchKind kind)
        {
            var host = new Host();
            Client member = host.Connect();
            host.Run(20);
            NetworkScene room = host.Scenes.Load(Room, new[] { member.PeerId(host) });
            host.Run(10);
            host.Objects.Spawn(PrefabId, 0, room);
            host.Objects.SpawnScene(((ulong)Room << 32) | 4, 0, room);
            host.Run(10);

            host.Server.Send(member.PeerId(host), TestObjects.SceneMoveId, TestObjects.SceneMove(objectId, scene, 3));
            host.Run(10);

            Assert.AreEqual(kind, member.Mismatches.Single().Kind);
            Assert.AreEqual(objectId, member.Mismatches.Single().ObjectId);
            Assert.AreEqual(0, member.Moves.Count);
        }

        private sealed class Host
        {
            public readonly LoopbackListener Listener = new LoopbackListener(64);
            public readonly ServerSession Server;
            public readonly ServerObjects Objects;
            public readonly List<ulong> StartedPeers = new List<ulong>();
            public readonly List<Client> Clients = new List<Client>();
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

            public Client Connect(bool manual = false)
            {
                var client = new Client(this, manual);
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
            public readonly FakeSceneHost Scenes;
            public readonly List<ObjectMismatchArgs> Mismatches = new List<ObjectMismatchArgs>();
            public readonly List<ObjectSceneMovedArgs> Moves = new List<ObjectSceneMovedArgs>();
            public readonly List<ConnectionStateArgs> Stopped = new List<ConnectionStateArgs>();
            private readonly int index;

            public Client(Host host, bool manual)
            {
                index = host.Clients.Count;
                Spawner = new RecordingSpawner(Log);
                Scenes = new FakeSceneHost(Log) { Manual = manual };
                Session = new ClientSession(
                    TestObjects.Schema(),
                    new SessionConfig(),
                    new SessionLimits(),
                    new MessageDispatcher(TestObjects.Schema()),
                    TestBundles.Protocol(TestObjects.Channels()));
                Objects = new ClientObjects(Session, TestObjects.Protocol(TestObjects.Channels()), Spawner, TestObjects.SceneProtocol(TestObjects.Channels()), Scenes);
                Objects.OnObjectMismatch += Mismatches.Add;
                Objects.OnSceneMoved += Moves.Add;
                Session.OnClientConnectionState += args =>
                {
                    if (args.State == ConnectionState.Stopped)
                    {
                        Stopped.Add(args);
                    }
                };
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

        private sealed class FakeSceneHost : ISceneHost
        {
            public readonly HashSet<uint> Unknown = new HashSet<uint>();
            public readonly List<ScenePhysics> Physics = new List<ScenePhysics>();
            private readonly List<string> log;
            private readonly Dictionary<NetworkScene, uint> assets = new Dictionary<NetworkScene, uint>();
            private readonly List<Action> pending = new List<Action>();
            private readonly List<Action> failures = new List<Action>();
            private readonly List<Action<float>> progresses = new List<Action<float>>();

            public FakeSceneHost(List<string> log)
            {
                this.log = log;
            }

            public bool Manual { get; set; }

            public Action<float> LastProgress { get; private set; }

            public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics physics, Action<float> progress, Action loaded, Action failed)
            {
                if (Unknown.Contains(sceneId))
                {
                    return false;
                }

                assets[scene] = sceneId;
                Physics.Add(physics);
                LastProgress = progress;
                log.Add($"load {sceneId:X}");
                if (Manual)
                {
                    pending.Add(loaded);
                    failures.Add(failed);
                    progresses.Add(progress);
                }
                else
                {
                    loaded();
                }

                return true;
            }

            public void Unload(NetworkScene scene, Action unloaded)
            {
                assets.Remove(scene, out uint sceneId);
                log.Add($"unload {sceneId:X}");
                unloaded();
            }

            public void ReportNext(float progress) => progresses[0](progress);

            public void CompleteNext()
            {
                Action loaded = pending[0];
                pending.RemoveAt(0);
                failures.RemoveAt(0);
                progresses.RemoveAt(0);
                loaded();
            }

            public void FailNext()
            {
                Action failed = failures[0];
                pending.RemoveAt(0);
                failures.RemoveAt(0);
                progresses.RemoveAt(0);
                failed();
            }
        }
    }
}
