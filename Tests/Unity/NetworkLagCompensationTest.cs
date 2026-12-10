using Fomoxa.Networking;
using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Tests
{
    public sealed class NetworkLagCompensationTest
    {
        private const uint CratePrefabId = 0xC1;
        private const uint Crate2DPrefabId = 0xC2;
        private const uint DummyPrefabId = 0xC3;
        private const double FrameSeconds = 1.0 / 60;
        private const float Speed = 120f;
        private const float Precision = 0.01f;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private readonly List<NetworkObject> prefabs = new List<NetworkObject>();
        private InMemoryNetworkTransport network;
        private Scene serverScene;
        private Scene clientScene;
        private SimulationMode modeBefore;
        private SimulationMode2D mode2DBefore;
        private TimeSpan now;

        [SetUp]
        public void CreateNetwork()
        {
            now = TimeSpan.FromSeconds(1);
            modeBefore = Physics.simulationMode;
            mode2DBefore = Physics2D.simulationMode;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            serverScene = EditorSceneManager.NewPreviewScene();
            clientScene = EditorSceneManager.NewPreviewScene();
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
            EditorSceneManager.ClosePreviewScene(serverScene);
            EditorSceneManager.ClosePreviewScene(clientScene);
            Assert.AreEqual(modeBefore, Physics.simulationMode);
            Assert.AreEqual(mode2DBefore, Physics2D.simulationMode);
        }

        [Test]
        public void ARewindPutsTheRigidbodyWhereTheClientDrewItForRaycastsAndBringsItBack()
        {
            NetworkObject prefab = Crate();
            NetworkManager server = StartServer();
            (NetworkManager client, ulong clientId) = Connect(server);
            NetworkTransform onServer = Spawn<NetworkTransform>(server, client, prefab);
            NetworkBody crate = onServer.NetworkObject.Body;
            crate.Velocity = new Vector3(Speed, 0f, 0f);
            NetworkTransform onClient = Remote<NetworkTransform>(client, onServer);
            Rigidbody body = onServer.GetComponent<Rigidbody>();
            Advance(onClient, 30);

            double viewTick = client.TimeManager.ViewTick;
            float drawn = onClient.transform.position.x;
            float current = body.position.x;
            float rewound = float.NaN;
            bool hitRewound = false;
            bool hitCurrent = true;
            server.ServerManager.Rewind(clientId, viewTick, () =>
            {
                rewound = body.position.x;
                hitRewound = RaysDown(serverScene, drawn);
                hitCurrent = RaysDown(serverScene, current);
            });

            Assert.Greater(current - drawn, 1f);
            Assert.AreEqual(drawn, rewound, Precision);
            Assert.IsTrue(hitRewound);
            Assert.IsFalse(hitCurrent);
            Assert.AreEqual(current, body.position.x);
            Assert.IsTrue(RaysDown(serverScene, current));
            Assert.IsFalse(RaysDown(serverScene, drawn));
        }

        [Test]
        public void ARewindOfA2DBodyTurnsItBackForRaycasts()
        {
            NetworkObject prefab = Crate2D();
            NetworkManager server = StartServer();
            (NetworkManager client, ulong clientId) = Connect(server);
            NetworkTransform onServer = Spawn<NetworkTransform>(server, client, prefab);
            NetworkBody2D crate = onServer.NetworkObject.Body2D;
            crate.Velocity = new Vector2(Speed, 0f);
            NetworkTransform onClient = Remote<NetworkTransform>(client, onServer);
            Rigidbody2D body = onServer.GetComponent<Rigidbody2D>();
            Advance(onClient, 30);

            float drawn = onClient.transform.position.x;
            float current = body.position.x;
            float rewound = float.NaN;
            bool hitRewound = false;
            bool hitCurrent = true;
            server.ServerManager.Rewind(clientId, client.TimeManager.ViewTick, () =>
            {
                rewound = body.position.x;
                hitRewound = RaysDown2D(serverScene, drawn);
                hitCurrent = RaysDown2D(serverScene, current);
            });

            Assert.Greater(current - drawn, 1f);
            Assert.AreEqual(drawn, rewound, Precision);
            Assert.IsTrue(hitRewound);
            Assert.IsFalse(hitCurrent);
            Assert.AreEqual(current, body.position.x);
            Assert.IsTrue(RaysDown2D(serverScene, current));
        }

        [Test]
        public void HitboxesAreRewoundOnlyWhileTheObjectIsLagCompensated()
        {
            NetworkObject prefab = Dummy(out Transform head);
            NetworkManager server = StartServer();
            (NetworkManager client, ulong clientId) = Connect(server);
            NetworkTransform onServer = Spawn<NetworkTransform>(server, client, prefab);
            NetworkTransform onClient = Remote<NetworkTransform>(client, onServer);
            Transform serverHead = onServer.transform.Find(head.name);
            for (int frame = 0; frame < 30; frame++)
            {
                onServer.transform.position += new Vector3(Speed / 60f, 0f, 0f);
                Advance(onClient, 1);
            }

            float drawn = serverHead.position.x - (onServer.transform.position.x - onClient.transform.position.x);
            float current = serverHead.position.x;
            float rewound = float.NaN;
            bool hitRewound = false;
            server.ServerManager.Rewind(clientId, client.TimeManager.ViewTick, () =>
            {
                rewound = serverHead.position.x;
                hitRewound = RaysDown(serverScene, rewound);
            });

            Assert.AreEqual(drawn, rewound, Precision);
            Assert.IsTrue(hitRewound);
            Assert.AreEqual(current, serverHead.position.x);
            Assert.IsTrue(RaysDown(serverScene, current));

            onServer.NetworkObject.LagCompensated = false;
            Advance(onClient, 1);
            current = serverHead.position.x;
            server.ServerManager.Rewind(clientId, client.TimeManager.ViewTick, () => rewound = serverHead.position.x);
            Assert.AreEqual(current, rewound);
        }

        [Test]
        public void TheHostIsNotRewoundAndAClientCannotRewind()
        {
            NetworkObject prefab = Crate();
            NetworkManager host = StartServer();
            host.ClientManager.StartConnection("unused.invalid", 1);
            (NetworkManager client, ulong _) = Connect(host);
            NetworkTransform onServer = Spawn<NetworkTransform>(host, client, prefab);
            NetworkBody crate = onServer.NetworkObject.Body;
            crate.Velocity = new Vector3(Speed, 0f, 0f);
            Rigidbody body = onServer.GetComponent<Rigidbody>();
            RunFrames(30);

            float current = body.position.x;
            float seen = float.NaN;
            host.ServerManager.Rewind(host.ClientManager.Objects.LocalPeerId, host.TimeManager.Tick - 10, () => seen = body.position.x);

            Assert.AreEqual(current, seen);
            Assert.Throws<InvalidOperationException>(() => client.ServerManager.Rewind(1, client.TimeManager.ViewTick, () => { }));
        }

        private static bool RaysDown(Scene scene, float x) =>
            scene.GetPhysicsScene().Raycast(new Vector3(x, 10f, 0f), Vector3.down, out RaycastHit _, 20f);

        private static bool RaysDown2D(Scene scene, float x) =>
            scene.GetPhysicsScene2D().Raycast(new Vector2(x, 10f), Vector2.down, 20f).collider != null;

        private NetworkObject Crate()
        {
            NetworkObject made = Prefab("Crate", CratePrefabId);
            made.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody>().useGravity = false;
            made.gameObject.AddComponent<NetworkTransform>();
            return made;
        }

        private NetworkObject Crate2D()
        {
            NetworkObject made = Prefab("Crate2D", Crate2DPrefabId);
            made.gameObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0f;
            made.gameObject.AddComponent<NetworkTransform>();
            return made;
        }

        private NetworkObject Dummy(out Transform head)
        {
            NetworkObject made = Prefab("Dummy", DummyPrefabId);
            made.gameObject.AddComponent<NetworkTransform>();
            head = new GameObject("Head").transform;
            head.SetParent(made.transform, false);
            head.localPosition = new Vector3(0.25f, 0f, 0f);
            head.gameObject.AddComponent<BoxCollider>().size = new Vector3(0.5f, 0.5f, 0.5f);
            made.gameObject.AddComponent<NetworkHitboxes>().Hitboxes = new[] { head };
            return made;
        }

        private NetworkObject Prefab(string name, uint prefabId)
        {
            NetworkObject made = TestPrefabs.Create(name, prefabId);
            made.LagCompensated = true;
            prefabs.Add(made);
            return made;
        }

        private NetworkManager StartServer()
        {
            NetworkManager server = CreateManager();
            server.ServerManager.StartConnection(1);
            return server;
        }

        private (NetworkManager Manager, ulong PeerId) Connect(NetworkManager server)
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            server.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager();
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(30);
            server.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private T Spawn<T>(NetworkManager server, NetworkManager client, NetworkObject source)
            where T : NetworkBehaviour
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(source);
            SceneManager.MoveGameObjectToScene(instance.gameObject, serverScene);
            server.ServerManager.Spawn(instance, 0);
            for (int frame = 0; frame < 10 && !client.ClientManager.Spawned.ContainsKey(instance.ObjectId); frame++)
            {
                RunFrames(1);
            }

            SceneManager.MoveGameObjectToScene(((NetworkObject)client.ClientManager.Spawned[instance.ObjectId]).gameObject, clientScene);
            return instance.GetComponent<T>();
        }

        private static T Remote<T>(NetworkManager client, NetworkBehaviour onServer)
            where T : NetworkBehaviour =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<T>();

        private NetworkManager CreateManager()
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = network;
            serialized.FindProperty("tickRate").intValue = 60;
            serialized.FindProperty("physics").objectReferenceValue = TestPhysics.Rigidbody(manager.gameObject, true);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            foreach (NetworkObject registered in prefabs)
            {
                manager.Prefabs.Register(registered);
            }

            created.Add(manager.gameObject);
            managers.Add(manager);
            return manager;
        }

        private void Advance(NetworkTransform onClient, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                RunFrames(1);
                onClient.Advance(FrameSeconds);
            }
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
