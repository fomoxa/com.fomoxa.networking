using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class NestedNetworkObjectTest
    {
        private const uint TankPrefabId = 0xC1;
        private const uint PooledTankPrefabId = 0xC2;
        private const uint ItemPrefabId = 0xC3;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private NetworkManager server;
        private NetworkManager client;
        private NetworkObject tankPrefab;
        private NetworkObject pooledTankPrefab;
        private NetworkObject itemPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateManagers()
        {
            RecordingBehaviour.Clear();
            now = TimeSpan.Zero;
            var network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            server = CreateManager(network);
            client = CreateManager(network);
            tankPrefab = Tank(TestPrefabs.Create("Tank", TankPrefabId));
            pooledTankPrefab = Tank(TestPrefabs.CreatePooled("PooledTank", PooledTankPrefabId, 1));
            itemPrefab = TestPrefabs.Create("Item", ItemPrefabId);
            foreach (NetworkManager manager in new[] { server, client })
            {
                manager.Prefabs.Register(tankPrefab);
                manager.Prefabs.Register(pooledTankPrefab);
                manager.Prefabs.Register(itemPrefab);
            }
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in new[] { client, server })
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            created.Clear();
            TestPrefabs.DestroyAllInScene();
            RecordingBehaviour.Clear();
        }

        [Test]
        public void SpawningATankSpawnsItsActiveNestedObjectsOnBothSidesInTheirPlaces()
        {
            Connect();
            ulong ownerId = client.ClientManager.Objects.LocalPeerId;
            NetworkObject tank = UnityEngine.Object.Instantiate(tankPrefab, new Vector3(10, 0, 0), Quaternion.Euler(0, 90, 0));
            NetworkObject turret = Part(tank, "Turret");
            NetworkObject gun = Part(tank, "Gun");
            NetworkObject hatch = Part(tank, "Hatch");

            server.ServerManager.Spawn(tank, ownerId);
            RunFrames(5);

            Assert.IsTrue(turret.IsSpawned);
            Assert.IsTrue(gun.IsSpawned);
            Assert.IsFalse(hatch.IsSpawned);
            Assert.AreEqual(ownerId, gun.OwnerId);
            Assert.AreEqual(new[] { $"{tank.ObjectId} StartServer", $"{turret.ObjectId} StartServer", $"{gun.ObjectId} StartServer" }, RecordingBehaviour.Log.GetRange(0, 3));
            var remoteTank = (NetworkObject)client.ClientManager.Spawned[tank.ObjectId];
            var remoteTurret = (NetworkObject)client.ClientManager.Spawned[turret.ObjectId];
            var remoteGun = (NetworkObject)client.ClientManager.Spawned[gun.ObjectId];
            Assert.AreSame(Part(remoteTank, "Turret"), remoteTurret);
            Assert.AreSame(Part(remoteTank, "Gun"), remoteGun);
            Assert.IsTrue(remoteTurret.gameObject.activeSelf);
            Assert.IsTrue(remoteGun.IsOwner);
            Assert.IsFalse(Part(remoteTank, "Hatch").gameObject.activeSelf);
            Assert.IsFalse(Part(remoteTank, "Hatch").IsSpawned);
            AssertNear(turret.transform.position, remoteTurret.transform.position);
            AssertNear(gun.transform.position, remoteGun.transform.position);
            Assert.AreEqual(3, client.ClientManager.Spawned.Count);

            server.ServerManager.Spawn(hatch);
            RunFrames(5);

            Assert.IsTrue(hatch.gameObject.activeSelf);
            Assert.AreSame(Part(remoteTank, "Hatch"), client.ClientManager.Spawned[hatch.ObjectId]);
            Assert.IsTrue(Part(remoteTank, "Hatch").gameObject.activeSelf);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        [Test]
        public void ALateClientGetsTheNestedObjectsAfterTheirRootAtTheServerPose()
        {
            server.ServerManager.StartConnection(1);
            NetworkObject tank = UnityEngine.Object.Instantiate(tankPrefab, new Vector3(-3, 0, 2), Quaternion.identity);
            server.ServerManager.Spawn(tank);
            NetworkObject turret = Part(tank, "Turret");
            turret.transform.localPosition = new Vector3(0, 2, 0);

            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);

            var remoteTurret = (NetworkObject)client.ClientManager.Spawned[turret.ObjectId];
            AssertNear(new Vector3(0, 2, 0), remoteTurret.transform.localPosition);
            Assert.AreSame(Part((NetworkObject)client.ClientManager.Spawned[tank.ObjectId], "Turret"), remoteTurret);
            Assert.Less(RecordingBehaviour.Log.IndexOf($"{tank.ObjectId} StartClient"), RecordingBehaviour.Log.IndexOf($"{turret.ObjectId} StartClient"));
        }

        [Test]
        public void ANestedObjectStaysInItsPlaceButHoldsOtherObjects()
        {
            Connect();
            NetworkObject tank = UnityEngine.Object.Instantiate(tankPrefab);
            NetworkObject other = UnityEngine.Object.Instantiate(tankPrefab);
            NetworkObject turret = Part(tank, "Turret");
            NetworkObject item = UnityEngine.Object.Instantiate(itemPrefab);

            Assert.Throws<ArgumentException>(() => server.ServerManager.Spawn(turret));

            server.ServerManager.Spawn(tank);
            server.ServerManager.Spawn(other);
            server.ServerManager.Spawn(item);
            RunFrames(5);

            Assert.Throws<ArgumentException>(() => server.ServerManager.SetParent(turret, null));
            Assert.Throws<ArgumentException>(() => server.ServerManager.SetParent(turret, other));
            Assert.Throws<ArgumentException>(() => server.ServerManager.MoveToScene(turret, default));
            Assert.IsTrue(server.ServerManager.SetParent(item, turret));
            RunFrames(5);

            var remoteTurret = (NetworkObject)client.ClientManager.Spawned[turret.ObjectId];
            Assert.AreSame(turret.transform, item.transform.parent);
            Assert.AreSame(remoteTurret.transform, ((NetworkObject)client.ClientManager.Spawned[item.ObjectId]).transform.parent);
        }

        [Test]
        public void DespawningANestedObjectTurnsItOffInPlaceAndItSpawnsAgain()
        {
            Connect();
            NetworkObject tank = UnityEngine.Object.Instantiate(tankPrefab);
            NetworkObject turret = Part(tank, "Turret");
            NetworkObject gun = Part(tank, "Gun");
            server.ServerManager.Spawn(tank);
            RunFrames(5);
            var remoteTank = (NetworkObject)client.ClientManager.Spawned[tank.ObjectId];

            Assert.IsTrue(server.ServerManager.Despawn(turret));
            RunFrames(5);

            Assert.IsFalse(turret == null);
            Assert.IsFalse(turret.gameObject.activeSelf);
            Assert.IsFalse(turret.IsSpawned);
            Assert.IsFalse(gun.IsSpawned);
            Assert.IsTrue(gun.gameObject.activeSelf);
            Assert.AreSame(tank, turret.transform.parent.GetComponentInParent<NetworkObject>());
            Assert.IsFalse(Part(remoteTank, "Turret").gameObject.activeSelf);
            Assert.AreEqual(1, client.ClientManager.Spawned.Count);

            server.ServerManager.Spawn(turret);
            RunFrames(5);

            Assert.IsTrue(turret.gameObject.activeSelf);
            Assert.IsTrue(gun.IsSpawned);
            Assert.IsTrue(Part(remoteTank, "Turret").IsSpawned);
            Assert.IsTrue(Part(remoteTank, "Gun").IsSpawned);

            Assert.IsTrue(server.ServerManager.Despawn(tank));
            RunFrames(5);

            Assert.IsTrue(tank == null);
            Assert.IsTrue(remoteTank == null);
            Assert.AreEqual(0, client.ClientManager.Spawned.Count);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        [Test]
        public void APooledTankComesBackWithItsPartsOnAndATankThatLostAPartIsDestroyed()
        {
            Connect();
            NetworkObject tank = server.Prefabs.Take(pooledTankPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(tank);
            RunFrames(5);
            server.ServerManager.Despawn(Part(tank, "Turret"));
            server.ServerManager.Despawn(tank);
            RunFrames(5);

            NetworkObject again = server.Prefabs.Take(pooledTankPrefab, Vector3.zero, Quaternion.identity);

            Assert.AreSame(tank, again);
            Assert.IsTrue(Part(again, "Turret").gameObject.activeSelf);
            Assert.IsFalse(Part(again, "Hatch").gameObject.activeSelf);

            server.ServerManager.Spawn(again);
            RunFrames(5);

            Assert.IsTrue(Part(again, "Turret").IsSpawned);
            var remoteTank = (NetworkObject)client.ClientManager.Spawned[again.ObjectId];
            Assert.IsTrue(Part(remoteTank, "Turret").IsSpawned);
            Assert.IsFalse(Part(remoteTank, "Hatch").gameObject.activeSelf);

            UnityEngine.Object.DestroyImmediate(Part(again, "Gun").gameObject);
            RunFrames(5);
            int waiting = PoolRootOf(server).childCount;
            server.ServerManager.Despawn(again);
            RunFrames(5);

            Assert.IsTrue(again == null);
            Assert.AreEqual(waiting, PoolRootOf(server).childCount);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        private static NetworkObject Tank(NetworkObject root)
        {
            var mount = new GameObject("Mount");
            mount.transform.SetParent(root.transform, false);
            mount.transform.localPosition = new Vector3(0, 1, 0);
            NetworkObject turret = TestPrefabs.Create("Turret", 0);
            turret.transform.SetParent(mount.transform, false);
            turret.transform.localPosition = new Vector3(1, 0, 0);
            NetworkObject gun = TestPrefabs.Create("Gun", 0);
            gun.transform.SetParent(turret.transform, false);
            gun.transform.localPosition = new Vector3(0, 0, 2);
            NetworkObject hatch = TestPrefabs.Create("Hatch", 0);
            hatch.transform.SetParent(root.transform, false);
            hatch.gameObject.SetActive(false);
            return root;
        }

        private static NetworkObject Part(NetworkObject root, string name)
        {
            foreach (NetworkObject part in root.GetComponentsInChildren<NetworkObject>(true))
            {
                if (part.name == name)
                {
                    return part;
                }
            }

            return null;
        }

        private static Transform PoolRootOf(NetworkManager manager) => manager.transform.Find("Fomoxa Pool");

        private static void AssertNear(Vector3 expected, Vector3 actual) =>
            Assert.Less(Vector3.Distance(expected, actual), 1e-4f, $"expected {expected}, got {actual}");

        private NetworkManager CreateManager(NetworkTransport transport)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            created.Add(manager.gameObject);
            return manager;
        }

        private void Connect()
        {
            server.ServerManager.StartConnection(1);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
        }

        private void RunFrames(int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                foreach (NetworkManager manager in new[] { server, client })
                {
                    manager.RunFrameStart(FrameSeconds, now);
                }

                foreach (NetworkManager manager in new[] { server, client })
                {
                    manager.RunFrameEnd();
                }
            }
        }
    }
}
