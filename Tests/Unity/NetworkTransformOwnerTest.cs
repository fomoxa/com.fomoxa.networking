using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Fomoxa.Unity.Tests
{
    public sealed class NetworkTransformOwnerTest
    {
        private const uint GliderPrefabId = 0xE11;
        private const uint CratePrefabId = 0xE12;
        private const uint SledPrefabId = 0xE13;
        private const uint MoverPrefabId = 0xE14;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private readonly List<NetworkObject> prefabs = new List<NetworkObject>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkObject gliderPrefab;
        private NetworkObject cratePrefab;
        private NetworkObject sledPrefab;
        private NetworkObject moverPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreatePrefabs()
        {
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            gliderPrefab = TestPrefabs.Create("Glider", GliderPrefabId);
            LetTheOwnerDecide(gliderPrefab.gameObject.AddComponent<NetworkTransform>());
            cratePrefab = TestPrefabs.Create("Crate", CratePrefabId);
            cratePrefab.gameObject.AddComponent<Rigidbody>().useGravity = false;
            LetTheOwnerDecide(cratePrefab.gameObject.AddComponent<NetworkTransform>());
            var wheel = new GameObject("Wheel");
            wheel.transform.SetParent(cratePrefab.transform, false);
            wheel.AddComponent<Rigidbody>().useGravity = false;
            LetTheOwnerDecide(wheel.AddComponent<NetworkTransform>());
            sledPrefab = TestPrefabs.Create("Sled", SledPrefabId);
            sledPrefab.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0;
            LetTheOwnerDecide(sledPrefab.gameObject.AddComponent<NetworkTransform>());
            moverPrefab = TestPrefabs.Create("Mover", MoverPrefabId);
            moverPrefab.gameObject.AddComponent<FieldMoverBehaviour>();
            LetTheOwnerDecide(moverPrefab.gameObject.AddComponent<NetworkTransform>());
            prefabs.AddRange(new[] { gliderPrefab, cratePrefab, sledPrefab, moverPrefab });
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (NetworkManager manager in managers)
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
                manager.ReleasePhysicsSimulation();
            }

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            managers.Clear();
            created.Clear();
            prefabs.Clear();
            TestPrefabs.DestroyAllInScene();
            Assert.AreEqual(0, PhysicsSimulationOwner.Owners);
        }

        [Test]
        public void TheOwnerMovesItsTransformAndTheServerAndTheOtherClientFollow()
        {
            StartServer(null);
            (NetworkManager owner, ulong ownerId) = Connect();
            (NetworkManager other, ulong _) = Connect();
            NetworkTransform onServer = Spawn(gliderPrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            NetworkTransform onOther = Remote(other, onServer);

            for (int step = 1; step <= 3; step++)
            {
                onOwner.transform.localPosition = new Vector3(step, 0, 0);
                RunFrames(1);
            }

            RunFrames(8);
            onOwner.Advance(1);
            onOther.Advance(1);

            Assert.IsTrue(onServer.OwnerAuthority);
            Assert.IsTrue(onOwner.IsOwnerSending);
            Assert.IsFalse(onOther.IsOwnerSending);
            Assert.IsFalse(onServer.IsOwnerSending);
            Assert.AreEqual(new Vector3(3, 0, 0), onOwner.transform.localPosition);
            Assert.AreEqual(new Vector3(3, 0, 0), onServer.transform.localPosition);
            Assert.AreEqual(new Vector3(3, 0, 0), onOther.transform.localPosition);
        }

        [Test]
        public void TheFilterSeesUnityTypesAndCanDropASample()
        {
            StartServer(null);
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkTransform onServer = Spawn(gliderPrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            var seen = new List<Vector3>();
            onServer.OwnerSampleFilter = (in NetworkTransformSample accepted, in NetworkTransformSample incoming, uint ticks) =>
            {
                seen.Add(incoming.LocalPosition);
                return incoming.LocalPosition.x <= 5;
            };

            onOwner.transform.localPosition = new Vector3(3, 0, 0);
            RunFrames(8);
            onOwner.transform.localPosition = new Vector3(10, 0, 0);
            RunFrames(8);

            Assert.Contains(new Vector3(3, 0, 0), seen);
            Assert.Contains(new Vector3(10, 0, 0), seen);
            Assert.AreEqual(new Vector3(3, 0, 0), onServer.transform.localPosition);

            onServer.OwnerSampleFilter = null;
            onOwner.transform.localPosition = new Vector3(11, 0, 0);
            RunFrames(8);

            Assert.AreEqual(new Vector3(11, 0, 0), onServer.transform.localPosition);
        }

        [Test]
        public void TeleportOnTheServerCorrectsTheOwnerWhichKeepsSending()
        {
            StartServer(null);
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkTransform onServer = Spawn(gliderPrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            onOwner.transform.localPosition = new Vector3(2, 0, 0);
            RunFrames(8);

            onServer.transform.localPosition = new Vector3(50, 0, 0);
            onServer.Teleport();
            RunFrames(4);
            onOwner.Advance(1);

            Assert.AreEqual(new Vector3(50, 0, 0), onOwner.transform.localPosition);
            Assert.IsTrue(onOwner.IsOwnerSending);

            onOwner.transform.localPosition = new Vector3(51, 0, 0);
            RunFrames(8);

            Assert.AreEqual(new Vector3(51, 0, 0), onServer.transform.localPosition);
        }

        [Test]
        public void TurningOwnerAuthorityOffGivesTheTransformBackToTheServer()
        {
            StartServer(null);
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkTransform onServer = Spawn(gliderPrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            onOwner.transform.localPosition = new Vector3(2, 0, 0);
            RunFrames(8);

            onServer.OwnerAuthority = false;
            RunFrames(4);
            onOwner.transform.localPosition = new Vector3(7, 0, 0);
            RunFrames(8);
            onOwner.Advance(1);

            Assert.IsFalse(onOwner.IsOwnerSending);
            Assert.AreEqual(new Vector3(2, 0, 0), onServer.transform.localPosition);
            Assert.AreEqual(new Vector3(2, 0, 0), onOwner.transform.localPosition);
            Assert.Throws<InvalidOperationException>(() => onOwner.OwnerAuthority = false);
            Assert.Throws<InvalidOperationException>(() => onOwner.OwnerAuthority = true);
        }

        [Test]
        public void TheServerHoldsRigidbodiesKinematicWhileTheOwnerDecidesAndMovesThem()
        {
            var physicsOwner = new GameObject("Physics");
            created.Add(physicsOwner);
            StartServer(TestPhysics.Rigidbody(physicsOwner, true));
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkTransform onServer = Spawn(cratePrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            NetworkTransform wheelOnServer = onServer.transform.Find("Wheel").GetComponent<NetworkTransform>();
            NetworkTransform wheelOnOwner = onOwner.transform.Find("Wheel").GetComponent<NetworkTransform>();
            Rigidbody crate = onServer.GetComponent<Rigidbody>();
            Rigidbody wheel = wheelOnServer.GetComponent<Rigidbody>();

            Assert.IsTrue(crate.isKinematic);
            Assert.IsTrue(wheel.isKinematic);

            onOwner.transform.localPosition = new Vector3(4, 0, 0);
            wheelOnOwner.transform.localPosition = new Vector3(0, 1, 0);
            RunFrames(8);

            Assert.AreEqual(new Vector3(4, 0, 0), crate.position);
            Assert.AreEqual(new Vector3(4, 1, 0), wheel.position);

            onServer.OwnerAuthority = false;
            wheelOnServer.OwnerAuthority = false;
            RunFrames(2);

            Assert.IsFalse(crate.isKinematic);
            Assert.IsFalse(wheel.isKinematic);
        }

        [Test]
        public void TheServerHoldsARigidbody2DKinematicWhileTheOwnerDecides()
        {
            var physicsOwner = new GameObject("Physics");
            created.Add(physicsOwner);
            StartServer(TestPhysics.Rigidbody(physicsOwner, true));
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkTransform onServer = Spawn(sledPrefab, ownerId);
            NetworkTransform onOwner = Remote(owner, onServer);
            Rigidbody2D sled = onServer.GetComponent<Rigidbody2D>();

            Assert.AreEqual(RigidbodyType2D.Kinematic, sled.bodyType);

            onOwner.transform.localPosition = new Vector3(3, 2, 0);
            RunFrames(8);

            Assert.AreEqual(new Vector2(3, 2), sled.position);

            onServer.OwnerAuthority = false;
            RunFrames(2);

            Assert.AreEqual(RigidbodyType2D.Dynamic, sled.bodyType);
        }

        [Test]
        public void BodyOfAPartIsTheBodyOfThatGameObjectOnly()
        {
            var physicsOwner = new GameObject("Physics");
            created.Add(physicsOwner);
            RigidbodyPhysics physics = TestPhysics.Rigidbody(physicsOwner, false);
            StartServer(physics);
            NetworkTransform crate = Spawn(cratePrefab, 0);
            NetworkTransform sled = Spawn(sledPrefab, 0);
            var bare = new GameObject("Bare");
            bare.transform.SetParent(crate.transform, false);

            PhysicsBody wheel = physics.BodyOf(crate.transform.Find("Wheel"));
            wheel.Position = new System.Numerics.Vector3(0, 9, 0);

            Assert.AreEqual(new Vector3(0, 9, 0), crate.transform.Find("Wheel").GetComponent<Rigidbody>().position);
            Assert.IsTrue(physics.BodyOf(crate.transform).IsValid);
            Assert.IsFalse(physics.BodyOf(bare.transform).IsValid);
            Assert.IsFalse(physics.Body2DOf(crate.transform).IsValid);
            Assert.IsTrue(physics.Body2DOf(sled.transform).IsValid);
            Assert.IsFalse(physics.BodyOf(sled.transform).IsValid);
            Assert.IsFalse(physics.BodyOf((Transform)null).IsValid);
        }

        [Test]
        public void OwnerAuthorityOnAnObjectThatPredictsThrowsAtSpawn()
        {
            StartServer(null);
            (NetworkManager _, ulong ownerId) = Connect();
            NetworkObject instance = UnityEngine.Object.Instantiate(moverPrefab);

            Assert.Throws<InvalidOperationException>(() => server.ServerManager.Spawn(instance, ownerId));
        }

        [Test]
        public void ASampleKeepsTheValuesOfItsCoreSampleInUnityTypes()
        {
            var core = new TransformSample(7, 3, new System.Numerics.Vector3(1, 2, 3), new System.Numerics.Quaternion(0, 0, 0, 1), new System.Numerics.Vector3(2, 2, 2), true, 4);

            var sample = new NetworkTransformSample(core);

            Assert.AreEqual(7u, sample.Tick);
            Assert.AreEqual(3, sample.Mask);
            Assert.AreEqual(new Vector3(1, 2, 3), sample.LocalPosition);
            Assert.AreEqual(Quaternion.identity, sample.LocalRotation);
            Assert.AreEqual(new Vector3(2, 2, 2), sample.LocalScale);
            Assert.IsTrue(sample.Settle);
            Assert.AreEqual(4, sample.Generation);
            Assert.AreEqual(core.LocalPosition, sample.Core.LocalPosition);
        }

        private static void LetTheOwnerDecide(NetworkTransform networkTransform)
        {
            var serialized = new SerializedObject(networkTransform);
            serialized.FindProperty("ownerAuthority").boolValue = true;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private void StartServer(NetworkPhysics physics)
        {
            server = CreateManager(network, physics);
            server.ServerManager.StartConnection(1);
        }

        private (NetworkManager Manager, ulong PeerId) Connect()
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            server.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager(network, null);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            server.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private NetworkTransform Spawn(NetworkObject prefab, ulong ownerId)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            server.ServerManager.Spawn(instance, ownerId);
            RunFrames(3);
            return instance.GetComponent<NetworkTransform>();
        }

        private static NetworkTransform Remote(NetworkManager client, NetworkTransform onServer) =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<NetworkTransform>();

        private NetworkManager CreateManager(NetworkTransport transport, NetworkPhysics physics)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.FindProperty("physics").objectReferenceValue = physics;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            foreach (NetworkObject prefab in prefabs)
            {
                manager.Prefabs.Register(prefab);
            }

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
    }
}
