using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace Fomoxa.Unity.Tests
{
    public sealed class NetworkScenesTest
    {
        private const uint PrefabId = 0xB3;
        private const uint PlayerPrefabId = 0xB4;
        private const uint Arena = 0x5C00_0001;
        private const uint Room = 0x5C00_0002;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private readonly Dictionary<NetworkManager, PreviewLoader> loaders = new Dictionary<NetworkManager, PreviewLoader>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkObject prefab;
        private TimeSpan now;

        [SetUp]
        public void CreateServer()
        {
            RecordingBehaviour.Clear();
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            prefab = TestPrefabs.Create("Prefab", PrefabId);
            server = CreateManager(network);
            server.ServerManager.StartConnection(1);
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in managers)
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
            }

            foreach (PreviewLoader loader in loaders.Values)
            {
                loader.CloseAll();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            managers.Clear();
            created.Clear();
            loaders.Clear();
            TestPrefabs.DestroyAllInScene();
            RecordingBehaviour.Clear();
        }

        [Test]
        public void AGlobalSceneLoadsOnBothSidesAndItsSceneObjectsReachTheClient()
        {
            NetworkManager client = Connect();
            var loaded = new List<NetworkScene>();
            server.ServerManager.Scenes.OnLoaded += loaded.Add;

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);

            Assert.IsTrue(server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene));
            NetworkObject onServer = SceneObjectIn(serverScene);
            Assert.IsTrue(onServer.IsSpawned);
            CollectionAssert.AreEqual(new[] { arena }, loaded);
            NetworkObject onClient = (NetworkObject)client.ClientManager.Spawned[onServer.ObjectId];
            Assert.AreSame(SceneObjectIn(loaders[client].Scenes.Single()), onClient);
            Assert.IsTrue(onClient.gameObject.activeSelf);
            Assert.IsTrue(server.ServerManager.Scenes.HasLoaded(PeerIdOf(client), arena));
            Assert.IsTrue(client.ClientManager.Scenes.TryGetScene(arena, out Scene clientScene));
            Assert.AreEqual(loaders[client].Scenes.Single(), clientScene);
            Assert.AreEqual(Arena, client.ClientManager.Scenes.SceneIdOf(arena));
        }

        [Test]
        public void APrefabInsideANetworkSceneArrivesInTheSameSceneOnTheClient()
        {
            NetworkManager client = Connect();
            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance.gameObject, serverScene);

            server.ServerManager.Spawn(instance);
            RunFrames(3);

            Assert.AreEqual(loaders[client].Scenes.Single(), ((NetworkObject)client.ClientManager.Spawned[instance.ObjectId]).gameObject.scene);
        }

        [Test]
        public void UnloadingAGlobalSceneDespawnsItsObjectsAndUnloadsBothSides()
        {
            NetworkManager client = Connect();
            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene);
            uint objectId = SceneObjectIn(serverScene).ObjectId;
            RecordingBehaviour.Log.Clear();
            var unloaded = new List<NetworkScene>();
            server.ServerManager.Scenes.OnUnloaded += unloaded.Add;

            server.ServerManager.Scenes.UnloadGlobal(new[] { arena });
            RunFrames(5);

            Assert.IsFalse(server.ServerManager.Spawned.ContainsKey(objectId));
            Assert.IsFalse(client.ClientManager.Spawned.ContainsKey(objectId));
            Assert.IsFalse(server.ServerManager.Scenes.TryGetScene(arena, out _));
            Assert.IsFalse(client.ClientManager.Scenes.TryGetScene(arena, out _));
            Assert.AreEqual(1, loaders[server].Closed.Count);
            Assert.AreEqual(1, loaders[client].Closed.Count);
            CollectionAssert.AreEqual(new[] { arena }, unloaded);
            CollectionAssert.AreEquivalent(new[] { $"{objectId} StopServer", $"{objectId} StopClient" }, RecordingBehaviour.Log);
        }

        [Test]
        public void ReplacingASharedSceneThatIsStillUnloadingWaitsForTheUnload()
        {
            NetworkManager client = Connect();
            loaders[server].HoldUnloads = true;
            NetworkScene old = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);

            NetworkScene fresh = server.ServerManager.Scenes.LoadGlobal(new[] { Arena }, replace: true)[0];
            RunFrames(5);

            Assert.AreNotEqual(old, fresh);
            Assert.AreEqual(1, loaders[server].Scenes.Count);
            Assert.IsFalse(server.ServerManager.Scenes.TryGetScene(fresh, out _));

            loaders[server].FinishUnloads();
            RunFrames(5);

            Assert.AreEqual(2, loaders[server].Scenes.Count);
            Assert.IsTrue(server.ServerManager.Scenes.TryGetScene(fresh, out Scene reloaded));
            Assert.AreEqual(loaders[server].Scenes[1], reloaded);
            NetworkObject sceneObject = SceneObjectIn(reloaded);
            Assert.IsTrue(sceneObject.IsSpawned);
            Assert.IsTrue(client.ClientManager.Spawned.ContainsKey(sceneObject.ObjectId));
        }

        [Test]
        public void ASharedReloadThatLeavesBeforeTheUnloadFinishesNeverLoads()
        {
            loaders[server].HoldUnloads = true;
            NetworkScene first = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(3);
            server.ServerManager.Scenes.UnloadGlobal(new[] { first });
            NetworkScene second = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            server.ServerManager.Scenes.UnloadGlobal(new[] { second });

            loaders[server].FinishUnloads();
            RunFrames(3);

            Assert.AreEqual(1, loaders[server].Scenes.Count);
            Assert.IsFalse(server.ServerManager.Scenes.TryGetScene(first, out _));
            Assert.IsFalse(server.ServerManager.Scenes.TryGetScene(second, out _));
        }

        [Test]
        public void ASceneMissingFromTheRegistryIsRefused()
        {
            Assert.Throws<ArgumentException>(() => server.ServerManager.Scenes.LoadGlobal(new[] { 0x5C00_0099u }));
            Assert.Throws<ArgumentException>(() => server.ServerManager.Scenes.Load(0x5C00_0099u, new ulong[0]));
            Assert.AreEqual(0, server.ServerManager.Scenes.InstancesOf(0x5C00_0099u).Count);
        }

        [Test]
        public void AServerLoadFailureIsReportedAndSpawnsNothing()
        {
            loaders[server].Fail = true;
            var failures = new List<NetworkScene>();
            server.ServerManager.Scenes.OnLoadFailed += (scene, exception) => failures.Add(scene);
            LogAssert.Expect(LogType.Exception, new Regex("preview load failed"));

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(3);

            CollectionAssert.AreEqual(new[] { arena }, failures);
            Assert.IsTrue(server.ServerManager.Scenes.Contains(arena));
            Assert.IsFalse(server.ServerManager.Scenes.TryGetScene(arena, out _));
            Assert.AreEqual(0, server.ServerManager.Spawned.Count);
        }

        [Test]
        public void AClientLoadFailureStopsItWithPrefabMismatch()
        {
            NetworkManager client = Connect();
            loaders[client].Fail = true;
            var stops = new List<ConnectionStateArgs>();
            client.ClientManager.OnClientConnectionState += args =>
            {
                if (args.State == ConnectionState.Stopped)
                {
                    stops.Add(args);
                }
            };
            LogAssert.Expect(LogType.Exception, new Regex("preview load failed"));
            LogAssert.Expect(LogType.Error, new Regex("UnknownScene"));

            server.ServerManager.Scenes.LoadGlobal(new[] { Arena });
            RunFrames(5);

            Assert.AreEqual(StopReason.PrefabMismatch, stops.Single().Reason);
            Assert.IsFalse(stops.Single().WillRetry);
        }

        [Test]
        public void AStoppedServerUnloadsItsScenesAndARestartSkipsScenesStillUnloading()
        {
            loaders[server].HoldUnloads = true;
            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(3);
            server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene);
            NetworkObject sceneObject = SceneObjectIn(serverScene);

            server.ServerManager.StopConnection();
            Assert.AreEqual(1, loaders[server].Unloading.Count);
            server.FindServerSceneObjects = () => new List<NetworkObject> { sceneObject };
            server.ServerManager.StartConnection(1);

            Assert.IsFalse(sceneObject.IsSpawned);
            loaders[server].FinishUnloads();
            Assert.AreEqual(1, loaders[server].Closed.Count);
        }

        [Test]
        public void TheHostClientUsesTheServerScene()
        {
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);

            NetworkScene arena = host.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);

            host.ServerManager.Scenes.TryGetScene(arena, out Scene scene);
            NetworkObject shared = SceneObjectIn(scene);
            Assert.AreEqual(1, loaders[host].Scenes.Count);
            Assert.AreSame(shared, host.ClientManager.Spawned[shared.ObjectId]);
            Assert.IsTrue(host.ServerManager.Scenes.HasLoaded(host.ClientManager.Objects.LocalPeerId, arena));
            Assert.IsTrue(host.ClientManager.Scenes.TryGetScene(arena, out Scene clientScene));
            Assert.AreEqual(scene, clientScene);
        }

        [Test]
        public void ARoomReachesOnlyItsPeer()
        {
            NetworkManager member = Connect();
            NetworkManager other = Connect();

            NetworkScene room = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) });
            RunFrames(5);

            server.ServerManager.Scenes.TryGetScene(room, out Scene serverScene);
            uint objectId = SceneObjectIn(serverScene).ObjectId;
            Assert.IsTrue(member.ClientManager.Spawned.ContainsKey(objectId));
            Assert.IsFalse(other.ClientManager.Spawned.ContainsKey(objectId));
            Assert.AreEqual(0, loaders[other].Scenes.Count);
            CollectionAssert.AreEqual(new[] { PeerIdOf(member) }, server.ServerManager.Scenes.PeersOf(room));
        }

        [Test]
        public void TwoRoomsOfOneSceneHoldTheirOwnSceneObjects()
        {
            NetworkManager red = Connect();
            NetworkManager blue = Connect();

            NetworkScene redRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(red) }, ScenePhysics.Own);
            NetworkScene blueRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(blue) }, ScenePhysics.Own);
            RunFrames(5);

            server.ServerManager.Scenes.TryGetScene(redRoom, out Scene redScene);
            server.ServerManager.Scenes.TryGetScene(blueRoom, out Scene blueScene);
            NetworkObject redCrate = SceneObjectIn(redScene);
            NetworkObject blueCrate = SceneObjectIn(blueScene);
            Assert.AreNotEqual(redScene, blueScene);
            Assert.AreEqual(redCrate.SceneObjectId, blueCrate.SceneObjectId);
            Assert.IsTrue(redCrate.IsSpawned && blueCrate.IsSpawned);
            Assert.AreNotEqual(redCrate.ObjectId, blueCrate.ObjectId);
            Assert.AreSame(SceneObjectIn(loaders[red].Scenes.Single()), red.ClientManager.Spawned[redCrate.ObjectId]);
            Assert.IsFalse(red.ClientManager.Spawned.ContainsKey(blueCrate.ObjectId));
            Assert.AreSame(SceneObjectIn(loaders[blue].Scenes.Single()), blue.ClientManager.Spawned[blueCrate.ObjectId]);

            server.ServerManager.Scenes.Unload(redRoom);
            RunFrames(5);

            Assert.IsTrue(blueCrate.IsSpawned);
            Assert.IsTrue(blue.ClientManager.Spawned.ContainsKey(blueCrate.ObjectId));
            Assert.AreEqual(1, loaders[server].Closed.Count);
        }

        [Test]
        public void TheLoaderGetsTheInstanceAndItsPhysicsModeOnBothSides()
        {
            NetworkManager client = Connect();

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            NetworkScene room = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(client) }, ScenePhysics.Own);
            RunFrames(5);

            const LocalPhysicsMode Own = LocalPhysicsMode.Physics3D | LocalPhysicsMode.Physics2D;
            foreach (NetworkManager manager in new[] { server, client })
            {
                List<SceneLoadRequest> requests = loaders[manager].Requests;
                Assert.AreEqual(2, requests.Count);
                Assert.AreEqual((arena, Arena, LocalPhysicsMode.None), (requests[0].Scene, requests[0].SceneId, requests[0].Physics));
                Assert.AreEqual((room, Room, Own), (requests[1].Scene, requests[1].SceneId, requests[1].Physics));
            }
        }

        [Test]
        public void TheClientReportsTheProgressOfItsLoader()
        {
            NetworkManager client = Connect();
            loaders[server].Progress = new[] { 0.5f };
            loaders[client].Progress = new[] { 0.25f, 0.75f };
            var reports = new List<(NetworkScene, float)>();
            client.ClientManager.Scenes.OnLoadProgress += (scene, progress) => reports.Add((scene, progress));

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);

            CollectionAssert.AreEqual(new[] { (arena, 0.25f), (arena, 0.75f) }, reports);
        }

        [Test]
        public void TryGetNetworkSceneFindsTheInstanceOfAUnitySceneOnBothSides()
        {
            NetworkManager client = Connect();
            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene);
            client.ClientManager.Scenes.TryGetScene(arena, out Scene clientScene);

            Assert.IsTrue(server.ServerManager.Scenes.TryGetNetworkScene(serverScene, out NetworkScene onServer));
            Assert.AreEqual(arena, onServer);
            Assert.IsTrue(client.ClientManager.Scenes.TryGetNetworkScene(clientScene, out NetworkScene onClient));
            Assert.AreEqual(arena, onClient);
            Assert.IsFalse(server.ServerManager.Scenes.TryGetNetworkScene(clientScene, out NetworkScene none));
            Assert.AreEqual(default(NetworkScene), none);
            Assert.IsFalse(client.ClientManager.Scenes.TryGetNetworkScene(network.gameObject.scene, out _));
        }

        [Test]
        public void TheHostClientSeesEveryInstanceThroughTheServer()
        {
            server.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            ulong hostPeer = PeerIdOf(server);

            NetworkScene red = server.ServerManager.Scenes.Load(Room, new[] { hostPeer }, ScenePhysics.Own);
            NetworkScene blue = server.ServerManager.Scenes.Load(Room, new[] { hostPeer }, ScenePhysics.Own);
            RunFrames(5);

            Assert.AreEqual(2, loaders[server].Scenes.Count);
            ClientScenes scenes = server.ClientManager.Scenes;
            Assert.IsTrue(scenes.TryGetScene(red, out Scene redScene));
            Assert.IsTrue(scenes.TryGetScene(blue, out Scene blueScene));
            Assert.AreNotEqual(redScene, blueScene);
            Assert.IsTrue(scenes.TryGetNetworkScene(blueScene, out NetworkScene found));
            Assert.AreEqual(blue, found);
            Assert.IsTrue(server.ServerManager.Scenes.HasLoaded(hostPeer, red));
            Assert.IsTrue(server.ServerManager.Scenes.HasLoaded(hostPeer, blue));
            NetworkObject redCrate = SceneObjectIn(redScene);
            NetworkObject blueCrate = SceneObjectIn(blueScene);
            Assert.AreSame(redCrate, server.ClientManager.Spawned[redCrate.ObjectId]);
            Assert.AreSame(blueCrate, server.ClientManager.Spawned[blueCrate.ObjectId]);
            Assert.AreEqual(2, server.OwnWorlds.Count);
        }

        [Test]
        public void ASecondSharedInstanceOfOneSceneThrows()
        {
            NetworkManager client = Connect();
            server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(client) });

            Assert.Throws<ArgumentException>(() => server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(client) }));
            Assert.DoesNotThrow(() => server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(client) }, ScenePhysics.Own));
        }

        [Test]
        public void OwnInstancesAreSteppedByTheManagerWhenRigidbodyPhysicsDoesNotSimulate()
        {
            NetworkManager client = Connect();
            Assert.IsTrue(server.StepsOwnWorlds);

            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            NetworkScene room = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(client) }, ScenePhysics.Own);
            RunFrames(5);

            Assert.AreEqual(1, server.OwnWorlds.Count);
            Assert.AreEqual(1, client.OwnWorlds.Count);

            server.ServerManager.Scenes.Unload(room);
            RunFrames(5);

            Assert.AreEqual(0, server.OwnWorlds.Count);
            Assert.AreEqual(0, client.OwnWorlds.Count);
            Assert.IsTrue(server.ServerManager.Scenes.Contains(arena));
        }

        [Test]
        public void ARigidbodyBackendThatSimulatesPhysicsStepsOwnInstancesItself()
        {
            var serialized = new SerializedObject(server.GetComponent<RigidbodyPhysics>());
            serialized.FindProperty("simulatePhysics").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();

            Assert.IsFalse(server.StepsOwnWorlds);
        }

        [Test]
        public void AnObjectMovedToAnotherRoomChangesSceneOnBothSidesKeepsItsMotionAndRunsTheCallbacks()
        {
            NetworkManager member = Connect();
            NetworkScene redRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) }, ScenePhysics.Own);
            NetworkScene blueRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) }, ScenePhysics.Own);
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(redRoom, out Scene redScene);
            server.ServerManager.Scenes.TryGetScene(blueRoom, out Scene blueScene);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            Rigidbody rigidbody = instance.gameObject.AddComponent<Rigidbody>();
            rigidbody.useGravity = false;
            SceneManager.MoveGameObjectToScene(instance.gameObject, redScene);
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            var physics = server.GetComponent<RigidbodyPhysics>();
            PhysicsBody before = physics.BodyOf(instance);
            Assert.IsTrue(before.IsValid);
            rigidbody.linearVelocity = new Vector3(0f, 0f, 4f);
            RecordingBehaviour.Clear();

            Assert.IsTrue(server.ServerManager.MoveToScene(instance, blueRoom));

            Assert.AreEqual(blueScene, instance.gameObject.scene);
            Assert.IsFalse(before.IsValid);
            Assert.IsTrue(physics.BodyOf(instance).IsValid);
            Assert.AreEqual(new Vector3(0f, 0f, 4f), rigidbody.linearVelocity);
            Assert.IsTrue(server.ServerManager.MoveToScene(instance, blueRoom));

            RunFrames(3);

            var onClient = (NetworkObject)member.ClientManager.Spawned[instance.ObjectId];
            Assert.IsTrue(member.ClientManager.Scenes.TryGetScene(blueRoom, out Scene clientBlue));
            Assert.AreEqual(clientBlue, onClient.gameObject.scene);
            CollectionAssert.AreEqual(
                new[] { $"{instance.ObjectId} SceneChangedServer {redRoom.Id} {blueRoom.Id}", $"{instance.ObjectId} SceneChangedClient {redRoom.Id} {blueRoom.Id}" },
                RecordingBehaviour.Log);
        }

        [Test]
        public void MovingAParentMovesItsChildAndTheChildBodyIntoTheOtherRoomOnBothSides()
        {
            NetworkManager member = Connect();
            NetworkScene redRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) }, ScenePhysics.Own);
            NetworkScene blueRoom = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) }, ScenePhysics.Own);
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(redRoom, out Scene redScene);
            server.ServerManager.Scenes.TryGetScene(blueRoom, out Scene blueScene);
            NetworkObject parent = UnityEngine.Object.Instantiate(prefab);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab);
            child.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            SceneManager.MoveGameObjectToScene(parent.gameObject, redScene);
            SceneManager.MoveGameObjectToScene(child.gameObject, redScene);
            server.ServerManager.Spawn(parent);
            server.ServerManager.Spawn(child);
            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
            RunFrames(3);
            var physics = server.GetComponent<RigidbodyPhysics>();
            PhysicsBody before = physics.BodyOf(child);
            Assert.IsTrue(before.IsValid);
            RecordingBehaviour.Clear();

            Assert.Throws<ArgumentException>(() => server.ServerManager.MoveToScene(child, blueRoom));
            Assert.IsTrue(server.ServerManager.MoveToScene(parent, blueRoom));

            Assert.AreEqual(blueScene, child.gameObject.scene);
            Assert.AreSame(parent.transform, child.transform.parent);
            Assert.IsFalse(before.IsValid);
            Assert.IsTrue(physics.BodyOf(child).IsValid);

            RunFrames(3);

            var parentOnClient = (NetworkObject)member.ClientManager.Spawned[parent.ObjectId];
            var childOnClient = (NetworkObject)member.ClientManager.Spawned[child.ObjectId];
            Assert.IsTrue(member.ClientManager.Scenes.TryGetScene(blueRoom, out Scene clientBlue));
            Assert.AreEqual(clientBlue, childOnClient.gameObject.scene);
            Assert.AreSame(parentOnClient.transform, childOnClient.transform.parent);
            CollectionAssert.AreEqual(
                new[]
                {
                    $"{parent.ObjectId} SceneChangedServer {redRoom.Id} {blueRoom.Id}",
                    $"{child.ObjectId} SceneChangedServer {redRoom.Id} {blueRoom.Id}",
                    $"{parent.ObjectId} SceneChangedClient {redRoom.Id} {blueRoom.Id}",
                    $"{child.ObjectId} SceneChangedClient {redRoom.Id} {blueRoom.Id}",
                },
                RecordingBehaviour.Log);
        }

        [Test]
        public void MovingToTheDefaultSceneMovesIntoTheActiveSceneAndShowsTheObjectOutsideTheRoom()
        {
            NetworkManager member = Connect();
            NetworkManager other = Connect();
            NetworkScene room = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(member) });
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(room, out Scene roomScene);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance.gameObject, roomScene);
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            Assert.IsFalse(other.ClientManager.Spawned.ContainsKey(instance.ObjectId));

            Assert.IsTrue(server.ServerManager.MoveToScene(instance, default));
            RunFrames(3);

            Assert.AreEqual(SceneManager.GetActiveScene(), instance.gameObject.scene);
            Assert.AreEqual(SceneManager.GetActiveScene(), ((NetworkObject)member.ClientManager.Spawned[instance.ObjectId]).gameObject.scene);
            Assert.AreEqual(SceneManager.GetActiveScene(), ((NetworkObject)other.ClientManager.Spawned[instance.ObjectId]).gameObject.scene);
        }

        [Test]
        public void APooledInstanceTakenIntoANetworkSceneOutlivesTheSceneInThePool()
        {
            NetworkManager client = Connect();
            NetworkObject pooled = TestPrefabs.CreatePooled("Pooled", 0xB5, 0);
            server.Prefabs.Register(pooled);
            client.Prefabs.Register(pooled);
            NetworkScene arena = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(arena, out Scene serverScene);

            NetworkObject instance = server.Prefabs.Take(pooled, new Vector3(3, 0, 0), Quaternion.identity, arena);
            server.ServerManager.Spawn(instance);
            RunFrames(3);

            Assert.AreEqual(serverScene, instance.gameObject.scene);
            var remote = (NetworkObject)client.ClientManager.Spawned[instance.ObjectId];
            Assert.AreEqual(loaders[client].Scenes.Single(), remote.gameObject.scene);
            server.ServerManager.Scenes.UnloadGlobal(new[] { arena });
            RunFrames(5);
            Assert.IsFalse(instance == null);
            Assert.IsFalse(remote == null);
            Assert.AreSame(server.transform, instance.transform.parent.parent);
            Assert.AreSame(client.transform, remote.transform.parent.parent);
            Assert.AreEqual(1, server.Prefabs.ServerPool.CountOf(0xB5));
            Assert.AreEqual(1, client.Prefabs.ClientPool.CountOf(0xB5));
        }

        [Test]
        public void TakeRefusesANetworkSceneThatIsStillLoading()
        {
            Connect();
            NetworkObject pooled = TestPrefabs.CreatePooled("Pooled", 0xB5, 0);
            server.Prefabs.Register(pooled);
            loaders[server].HoldUnloads = true;
            server.ServerManager.Scenes.LoadGlobal(new[] { Arena });
            RunFrames(5);
            NetworkScene fresh = server.ServerManager.Scenes.LoadGlobal(new[] { Arena }, replace: true)[0];
            RunFrames(5);

            Assert.Throws<InvalidOperationException>(() => server.Prefabs.Take(pooled, Vector3.zero, Quaternion.identity, fresh));
            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(0xB5));
            loaders[server].FinishUnloads();
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(fresh, out Scene freshScene);
            Assert.AreEqual(freshScene, server.Prefabs.Take(pooled, Vector3.zero, Quaternion.identity, fresh).gameObject.scene);
        }

        [Test]
        public void AMoveRefusesAnObjectThatIsNotSpawnedASceneObjectAndAnInstanceThatIsStillLoading()
        {
            Connect();
            loaders[server].HoldUnloads = true;
            NetworkScene old = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(old, out Scene oldScene);
            NetworkScene fresh = server.ServerManager.Scenes.LoadGlobal(new[] { Arena }, replace: true)[0];
            RunFrames(5);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            server.ServerManager.Spawn(instance);
            RunFrames(3);

            Assert.IsFalse(server.ServerManager.MoveToScene(UnityEngine.Object.Instantiate(prefab), default));
            Assert.Throws<InvalidOperationException>(() => server.ServerManager.MoveToScene(instance, fresh));
            Assert.AreEqual(SceneManager.GetActiveScene(), instance.gameObject.scene);
            loaders[server].FinishUnloads();
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(fresh, out Scene freshScene);
            Assert.Throws<ArgumentException>(() => server.ServerManager.MoveToScene(SceneObjectIn(freshScene), default));
            Assert.IsTrue(server.ServerManager.MoveToScene(instance, fresh));
            Assert.AreEqual(freshScene, instance.gameObject.scene);
            Assert.AreNotEqual(oldScene, freshScene);
        }

        [Test]
        public void APredictedPlayerGoesFromTheLobbyIntoARoomAndBackWhileAnotherClientWatches()
        {
            NetworkObject playerPrefab = TestPrefabs.Create("Player", PlayerPrefabId);
            playerPrefab.gameObject.AddComponent<ReconcileBehaviour>();
            server.Prefabs.Register(playerPrefab);
            NetworkManager owner = Connect();
            NetworkManager watcher = Connect();
            owner.Prefabs.Register(playerPrefab);
            watcher.Prefabs.Register(playerPrefab);
            NetworkScene lobby = server.ServerManager.Scenes.LoadGlobal(new[] { Arena })[0];
            NetworkScene room = server.ServerManager.Scenes.Load(Room, new[] { PeerIdOf(owner), PeerIdOf(watcher) }, ScenePhysics.Own);
            RunFrames(5);
            server.ServerManager.Scenes.TryGetScene(lobby, out Scene lobbyScene);
            NetworkObject player = UnityEngine.Object.Instantiate(playerPrefab);
            SceneManager.MoveGameObjectToScene(player.gameObject, lobbyScene);
            server.ServerManager.Spawn(player, PeerIdOf(owner));
            RunFrames(30);
            var onServer = player.GetComponent<ReconcileBehaviour>();
            var onOwner = ((NetworkObject)owner.ClientManager.Spawned[player.ObjectId]).GetComponent<ReconcileBehaviour>();
            Assert.IsTrue(onOwner.IsPredicting);

            foreach (NetworkScene target in new[] { room, lobby })
            {
                server.ServerManager.MoveToScene(player, target);
                RunFrames(30);

                foreach (NetworkManager client in new[] { owner, watcher })
                {
                    Assert.IsTrue(client.ClientManager.Scenes.TryGetScene(target, out Scene clientScene));
                    Assert.AreEqual(clientScene, ((NetworkObject)client.ClientManager.Spawned[player.ObjectId]).gameObject.scene);
                }

                Assert.AreSame(onOwner, ((NetworkObject)owner.ClientManager.Spawned[player.ObjectId]).GetComponent<ReconcileBehaviour>());
                Assert.IsTrue(onOwner.IsPredicting);
                uint last = onServer.PositionAt.Keys.Max();
                Assert.AreEqual(onServer.PositionAt[last], onOwner.PositionAt[last]);
            }

            Assert.AreEqual(4, RecordingBehaviour.Log.Count(line => line == $"{player.ObjectId} SceneChangedClient {room.Id} {lobby.Id}" || line == $"{player.ObjectId} SceneChangedClient {lobby.Id} {room.Id}"));
        }

        [Test]
        public void OnAHostTheServerCallbackRunsBeforeTheClientCallback()
        {
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            ulong local = host.ClientManager.Objects.LocalPeerId;
            NetworkScene redRoom = host.ServerManager.Scenes.Load(Room, new[] { local }, ScenePhysics.Own);
            NetworkScene blueRoom = host.ServerManager.Scenes.Load(Room, new[] { local }, ScenePhysics.Own);
            RunFrames(5);
            host.ServerManager.Scenes.TryGetScene(redRoom, out Scene redScene);
            host.ServerManager.Scenes.TryGetScene(blueRoom, out Scene blueScene);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            SceneManager.MoveGameObjectToScene(instance.gameObject, redScene);
            host.ServerManager.Spawn(instance);
            RunFrames(3);
            RecordingBehaviour.Clear();

            host.ServerManager.MoveToScene(instance, blueRoom);
            RunFrames(3);

            Assert.AreEqual(blueScene, instance.gameObject.scene);
            CollectionAssert.AreEqual(
                new[] { $"{instance.ObjectId} SceneChangedServer {redRoom.Id} {blueRoom.Id}", $"{instance.ObjectId} SceneChangedClient {redRoom.Id} {blueRoom.Id}" },
                RecordingBehaviour.Log);
        }

        private static NetworkObject SceneObjectIn(Scene scene) =>
            scene.GetRootGameObjects().Select(root => root.GetComponent<NetworkObject>()).Single(networkObject => networkObject != null);

        private ulong PeerIdOf(NetworkManager client) => client.ClientManager.Objects.LocalPeerId;

        private NetworkManager Connect()
        {
            NetworkManager client = CreateManager(network);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return client;
        }

        private NetworkManager CreateManager(NetworkTransport transport)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(prefab);
            var loader = new PreviewLoader();
            manager.Scenes.Register(Arena, loader.For(Arena));
            manager.Scenes.Register(Room, loader.For(Room));
            loaders.Add(manager, loader);
            created.Add(manager.gameObject);
            managers.Add(manager);
            return manager;
        }

        private void RunFrames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                foreach (NetworkManager manager in managers)
                {
                    manager.RunFrameStart(FrameSeconds, now);
                }

                foreach (NetworkManager manager in managers)
                {
                    manager.RunFrameEnd();
                }
            }
        }

        private sealed class PreviewLoader
        {
            public readonly List<Scene> Scenes = new List<Scene>();
            public readonly List<Scene> Closed = new List<Scene>();
            public readonly List<Action> Unloading = new List<Action>();
            public readonly List<SceneLoadRequest> Requests = new List<SceneLoadRequest>();

            public bool Fail { get; set; }

            public float[] Progress { get; set; } = Array.Empty<float>();

            public bool HoldUnloads { get; set; }

            public ISceneLoader For(uint sceneId) => new Loader(this, sceneId);

            public void FinishUnloads()
            {
                List<Action> pending = Unloading.ToList();
                Unloading.Clear();
                foreach (Action unload in pending)
                {
                    unload();
                }
            }

            public void CloseAll()
            {
                FinishUnloads();
                foreach (Scene scene in Scenes)
                {
                    if (!Closed.Contains(scene))
                    {
                        EditorSceneManager.ClosePreviewScene(scene);
                    }
                }
            }

            private sealed class Loader : ISceneLoader
            {
                private readonly PreviewLoader owner;
                private readonly uint sceneId;

                public Loader(PreviewLoader owner, uint sceneId)
                {
                    this.owner = owner;
                    this.sceneId = sceneId;
                }

                public void Load(SceneLoadRequest request, Action<float> progress, Action<Scene> loaded, Action<Exception> failed)
                {
                    owner.Requests.Add(request);
                    foreach (float value in owner.Progress)
                    {
                        progress(value);
                    }

                    if (owner.Fail)
                    {
                        failed(new InvalidOperationException("preview load failed"));
                        return;
                    }

                    Scene scene = EditorSceneManager.NewPreviewScene();
                    NetworkObject sceneObject = TestPrefabs.CreateSceneObject("Crate", ((ulong)sceneId << 32) | 1);
                    SceneManager.MoveGameObjectToScene(sceneObject.gameObject, scene);
                    owner.Scenes.Add(scene);
                    loaded(scene);
                }

                public void Unload(Scene scene, Action unloaded)
                {
                    void Close()
                    {
                        EditorSceneManager.ClosePreviewScene(scene);
                        owner.Closed.Add(scene);
                        unloaded();
                    }

                    if (owner.HoldUnloads)
                    {
                        owner.Unloading.Add(Close);
                        return;
                    }

                    Close();
                }
            }
        }
    }
}
