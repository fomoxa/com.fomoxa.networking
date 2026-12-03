using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Tests
{
    public sealed class PrefabPoolTest
    {
        private const uint PrefabId = 0xA1;
        private const uint PooledPrefabId = 0xD4;
        private const int WarmupCount = 3;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private NetworkManager server;
        private NetworkManager client;
        private NetworkObject prefab;
        private NetworkObject pooledPrefab;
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
            prefab = TestPrefabs.Create("Prefab", PrefabId);
            pooledPrefab = TestPrefabs.CreatePooled("Pooled", PooledPrefabId, WarmupCount);
            pooledPrefab.transform.localScale = new Vector3(2, 2, 2);
            foreach (NetworkManager manager in new[] { server, client })
            {
                manager.Prefabs.Register(prefab);
                manager.Prefabs.Register(pooledPrefab);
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
        public void TheServerWarmsItsPoolWhenItStartsAndDestroysItWhenItStops()
        {
            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(PooledPrefabId));

            server.ServerManager.StartConnection(1);

            Assert.AreEqual(WarmupCount, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(PrefabId));
            Assert.AreEqual(0, server.Prefabs.ClientPool.CountOf(PooledPrefabId));
            NetworkObject[] waiting = PoolRootOf(server).GetComponentsInChildren<NetworkObject>(true);
            Assert.AreEqual(WarmupCount, waiting.Length);
            Assert.IsFalse(PoolRootOf(server).gameObject.activeSelf);
            Assert.AreSame(server.transform, PoolRootOf(server).parent);
            foreach (NetworkObject instance in waiting)
            {
                Assert.IsFalse(instance.gameObject.activeSelf);
                Assert.AreEqual(PooledPrefabId, instance.PrefabId);
            }

            server.ServerManager.StopConnection();

            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
            foreach (NetworkObject instance in waiting)
            {
                Assert.IsTrue(instance == null);
            }
        }

        [Test]
        public void TakeGivesAnInactiveInstanceAtThePoseInTheActiveScene()
        {
            server.ServerManager.StartConnection(1);

            NetworkObject instance = server.Prefabs.Take(pooledPrefab, new Vector3(1, 2, 3), Quaternion.Euler(0, 90, 0));

            Assert.IsFalse(instance.gameObject.activeSelf);
            Assert.IsNull(instance.transform.parent);
            Assert.AreEqual(SceneManager.GetActiveScene(), instance.gameObject.scene);
            Assert.AreEqual(new Vector3(1, 2, 3), instance.transform.position);
            Assert.That(Quaternion.Angle(Quaternion.Euler(0, 90, 0), instance.transform.rotation), Is.LessThan(0.01f));
            Assert.AreEqual(new Vector3(2, 2, 2), instance.transform.localScale);
            Assert.AreEqual(WarmupCount - 1, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
            Assert.IsFalse(instance.IsSpawned);
        }

        [Test]
        public void TakeCreatesAnInstanceWhenThePoolIsEmpty()
        {
            var taken = new List<NetworkObject>();
            server.ServerManager.StartConnection(1);

            for (int count = 0; count <= WarmupCount; count++)
            {
                taken.Add(server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity));
            }

            Assert.AreEqual(WarmupCount + 1, new HashSet<NetworkObject>(taken).Count);
            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
        }

        [Test]
        public void SpawnActivatesATakenInstanceAndDespawnReturnsItForTheNextTake()
        {
            Connect();
            NetworkObject instance = server.Prefabs.Take(pooledPrefab, new Vector3(4, 5, 6), Quaternion.identity);

            server.ServerManager.Spawn(instance);
            RunFrames(3);

            Assert.IsTrue(instance.gameObject.activeSelf);
            var remote = (NetworkObject)client.ClientManager.Spawned[instance.ObjectId];
            Assert.AreEqual(new Vector3(4, 5, 6), remote.transform.position);
            Assert.AreEqual(new Vector3(2, 2, 2), remote.transform.localScale);
            Assert.IsTrue(server.ServerManager.Despawn(instance));
            Assert.IsFalse(instance == null);
            Assert.IsFalse(instance.gameObject.activeSelf);
            Assert.AreSame(PoolRootOf(server), instance.transform.parent);
            Assert.AreEqual(WarmupCount, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
            Assert.AreSame(instance, server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity));
        }

        [Test]
        public void TheClientTakesFromItsPoolAndDespawnReturnsTheInstance()
        {
            Connect();
            Assert.AreEqual(WarmupCount, client.Prefabs.ClientPool.CountOf(PooledPrefabId));
            NetworkObject instance = server.Prefabs.Take(pooledPrefab, new Vector3(1, 0, 0), Quaternion.identity);

            server.ServerManager.Spawn(instance);
            RunFrames(3);

            var remote = (NetworkObject)client.ClientManager.Spawned[instance.ObjectId];
            Assert.IsTrue(remote.gameObject.activeSelf);
            Assert.IsNull(remote.transform.parent);
            Assert.AreEqual(SceneManager.GetActiveScene(), remote.gameObject.scene);
            Assert.AreEqual(WarmupCount - 1, client.Prefabs.ClientPool.CountOf(PooledPrefabId));
            Assert.AreEqual(new[] { "1 StartServer", "1 StartClient" }, RecordingBehaviour.Log);
            server.ServerManager.Despawn(instance);
            RunFrames(3);
            Assert.AreEqual(new[] { "1 StartServer", "1 StartClient", "1 StopServer", "1 StopClient" }, RecordingBehaviour.Log);
            Assert.IsFalse(remote == null);
            Assert.IsFalse(remote.gameObject.activeSelf);
            Assert.AreSame(PoolRootOf(client), remote.transform.parent);
            Assert.AreEqual(WarmupCount, client.Prefabs.ClientPool.CountOf(PooledPrefabId));

            NetworkObject next = server.Prefabs.Take(pooledPrefab, new Vector3(9, 0, 0), Quaternion.identity);
            server.ServerManager.Spawn(next);
            RunFrames(3);
            Assert.AreSame(remote, client.ClientManager.Spawned[next.ObjectId]);
            Assert.AreEqual(new Vector3(9, 0, 0), remote.transform.position);
        }

        [Test]
        public void TheClientPoolIsDestroyedWhenTheSessionEnds()
        {
            Connect();
            NetworkObject instance = server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(instance);
            RunFrames(3);
            var remote = (NetworkObject)client.ClientManager.Spawned[instance.ObjectId];

            client.ClientManager.StopConnection();

            Assert.IsTrue(remote == null);
            Assert.AreEqual(0, client.Prefabs.ClientPool.CountOf(PooledPrefabId));
            Assert.AreEqual(0, PoolRootOf(client).childCount);
        }

        [Test]
        public void AnInstantiatedInstanceOfAPooledPrefabAlsoGoesToThePool()
        {
            Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(pooledPrefab);
            server.ServerManager.Spawn(instance);
            RunFrames(3);

            server.ServerManager.Despawn(instance);

            Assert.IsFalse(instance == null);
            Assert.AreEqual(WarmupCount + 1, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
        }

        [Test]
        public void ReturnPutsATakenInstanceBackAndRefusesASpawnedOne()
        {
            Connect();
            NetworkObject taken = server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity);

            server.Prefabs.Return(taken);

            Assert.AreEqual(WarmupCount, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
            Assert.AreSame(PoolRootOf(server), taken.transform.parent);
            NetworkObject spawned = server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(spawned);
            Assert.Throws<InvalidOperationException>(() => server.Prefabs.Return(spawned));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Return(UnityEngine.Object.Instantiate(prefab)));
            Assert.Throws<ArgumentNullException>(() => server.Prefabs.Return(null));
        }

        [Test]
        public void ReturnWhileTheServerIsStoppedDestroysTheInstance()
        {
            NetworkObject taken = server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity);

            server.Prefabs.Return(taken);

            Assert.IsTrue(taken == null);
            Assert.AreEqual(0, server.Prefabs.ServerPool.CountOf(PooledPrefabId));
        }

        [Test]
        public void TakeRefusesAPrefabThatIsNotPooledOrNotRegistered()
        {
            server.ServerManager.StartConnection(1);
            NetworkObject unregistered = TestPrefabs.CreatePooled("Unregistered", 0xE5, 0);

            Assert.Throws<ArgumentNullException>(() => server.Prefabs.Take(null, Vector3.zero, Quaternion.identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(prefab, Vector3.zero, Quaternion.identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(unregistered, Vector3.zero, Quaternion.identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(UnityEngine.Object.Instantiate(pooledPrefab), Vector3.zero, Quaternion.identity));
            Assert.Throws<ArgumentException>(() => server.Prefabs.Take(pooledPrefab, Vector3.zero, Quaternion.identity, new NetworkScene(99)));
        }

        [Test]
        public void APooledPrefabRefusesAFactory()
        {
            NetworkObject other = TestPrefabs.CreatePooled("Other", 0xE6, 1);
            var registry = new PrefabRegistry();

            Assert.Throws<ArgumentException>(() => registry.SetFactory(other, (position, rotation) => null));
            Assert.Throws<ArgumentException>(() => server.Prefabs.SetFactory(pooledPrefab, (position, rotation) => null));
            Assert.IsFalse(registry.Contains(0xE6));
        }

        [Test]
        public void AReusedInstanceStartsWithAStillBodyAtItsNewPose()
        {
            NetworkObject bodyPrefab = TestPrefabs.CreatePooled("Body", 0xE7, 0);
            bodyPrefab.gameObject.AddComponent<Rigidbody>().useGravity = false;
            server.Prefabs.Register(bodyPrefab);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = server.Prefabs.Take(bodyPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(instance);
            var body = instance.GetComponent<Rigidbody>();
            body.linearVelocity = new Vector3(5, 0, 0);
            body.angularVelocity = new Vector3(0, 3, 0);
            server.ServerManager.Despawn(instance);

            NetworkObject reused = server.Prefabs.Take(bodyPrefab, new Vector3(0, 7, 0), Quaternion.Euler(0, 0, 45));
            server.ServerManager.Spawn(reused);

            Assert.AreSame(instance, reused);
            Assert.AreEqual(Vector3.zero, body.linearVelocity);
            Assert.AreEqual(Vector3.zero, body.angularVelocity);
            Assert.AreEqual(new Vector3(0, 7, 0), body.position);
            Assert.That(Quaternion.Angle(Quaternion.Euler(0, 0, 45), body.rotation), Is.LessThan(0.01f));
        }

        [Test]
        public void AReusedInstanceStartsWithAStill2DBodyAtItsNewPose()
        {
            NetworkObject bodyPrefab = TestPrefabs.CreatePooled("Body2D", 0xE8, 0);
            bodyPrefab.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0f;
            server.Prefabs.Register(bodyPrefab);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = server.Prefabs.Take(bodyPrefab, Vector3.zero, Quaternion.identity);
            server.ServerManager.Spawn(instance);
            var body = instance.GetComponent<Rigidbody2D>();
            body.linearVelocity = new Vector2(5, 0);
            body.angularVelocity = 30f;
            server.ServerManager.Despawn(instance);

            NetworkObject reused = server.Prefabs.Take(bodyPrefab, new Vector3(0, 7, 0), Quaternion.Euler(0, 0, 45));
            server.ServerManager.Spawn(reused);

            Assert.AreSame(instance, reused);
            Assert.AreEqual(Vector2.zero, body.linearVelocity);
            Assert.AreEqual(0f, body.angularVelocity);
            Assert.AreEqual(new Vector2(0, 7), body.position);
            Assert.AreEqual(45f, body.rotation, 0.01f);
        }

        [Test]
        public void AReusedInstanceForgetsTheTransformAndAnimatorStateOfItsLastUse()
        {
            NetworkObject movingPrefab = TestPrefabs.CreatePooled("Moving", 0xE9, 0);
            movingPrefab.gameObject.AddComponent<NetworkTransform>();
            movingPrefab.gameObject.AddComponent<NetworkAnimator>();
            server.Prefabs.Register(movingPrefab);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = server.Prefabs.Take(movingPrefab, Vector3.zero, Quaternion.identity);
            var reusedTransform = instance.GetComponent<NetworkTransform>();
            var reusedAnimator = instance.GetComponent<NetworkAnimator>();
            reusedTransform.RecordDrawnCorrection(new TransformCorrection(1, Vector3.zero, Vector3.one, Quaternion.identity, Quaternion.identity), 0f);
            reusedAnimator.State.Speed = 2f;
            reusedAnimator.State.Floats.Add(0.5f);
            reusedAnimator.State.Triggers.Add(3);
            reusedAnimator.State.LayerStates.Add(77);
            server.Prefabs.Return(instance);

            Assert.AreSame(instance, server.Prefabs.Take(movingPrefab, Vector3.zero, Quaternion.identity));

            Assert.AreEqual(0, reusedTransform.DrawnCorrectionCount);
            Assert.IsNull(reusedTransform.LastCorrection);
            Assert.AreEqual(0f, reusedAnimator.State.Speed);
            Assert.AreEqual(new[] { 0f }, reusedAnimator.State.Floats);
            Assert.AreEqual(new byte[] { 0 }, reusedAnimator.State.Triggers);
            Assert.AreEqual(new[] { 0 }, reusedAnimator.State.LayerStates);
        }

        private static Transform PoolRootOf(NetworkManager manager) => manager.transform.Find("Fomoxa Pool");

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
