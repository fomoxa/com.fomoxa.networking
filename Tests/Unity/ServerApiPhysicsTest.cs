using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BundleFixture;
using Fomoxa.Networking;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Fomoxa.Unity.Tests
{
    public sealed class ServerApiPhysicsTest
    {
        private const uint BallPrefabId = 0xD1;
        private const uint SensorPrefabId = 0xD2;
        private const uint BumperPrefabId = 0xD3;
        private const uint Ball3DPrefabId = 0xD4;
        private const uint Sensor3DPrefabId = 0xD5;
        private const uint Bumper3DPrefabId = 0xD6;
        private const uint LedgePrefabId = 0xD7;
        private const double FrameSeconds = 1.0 / 60;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<MonoBehaviour> enabled = new List<MonoBehaviour>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private readonly List<NetworkObject> prefabs = new List<NetworkObject>();
        private readonly List<string> events = new List<string>();
        private InMemoryNetworkTransport network;
        private Scene serverScene;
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
        }

        [TearDown]
        public void DestroyManagers()
        {
            foreach (MonoBehaviour behaviour in enabled)
            {
                if (behaviour != null)
                {
                    Call(behaviour, "OnDisable");
                }
            }

            foreach (NetworkManager manager in managers)
            {
                manager.ClientManager.StopConnection();
                manager.ServerManager.StopConnection();
                manager.ReleasePhysicsSimulation();
            }

            foreach (GameObject gameObject in created)
            {
                if (gameObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(gameObject);
                }
            }

            enabled.Clear();
            managers.Clear();
            created.Clear();
            prefabs.Clear();
            events.Clear();
            TestPrefabs.DestroyAllInScene();
            EditorSceneManager.ClosePreviewScene(serverScene);
            Assert.AreEqual(modeBefore, Physics.simulationMode);
            Assert.AreEqual(mode2DBefore, Physics2D.simulationMode);
            Assert.AreEqual(0, PhysicsStepOwners.Count);
            Assert.AreEqual(0, ContactTrackers.Count);
        }

        [Test]
        public void PhysicsMembersComeFromTheBackendOnceTheObjectIsSpawned()
        {
            NetworkObject ballPrefab = Ball2DPrefab();
            NetworkObject cratePrefab = Ball3DPrefab();
            NetworkManager server = StartServer();
            NetworkObject ball = Instance(ballPrefab, new Vector3(0f, 0f, 0f));
            NetworkObject crate = Instance(cratePrefab, new Vector3(0f, 5f, 0f));

            Assert.IsFalse(ball.PhysicsBody2D.IsValid);
            Assert.IsEmpty(ball.PhysicsBodies2D);
            Assert.IsNull(ball.PhysicsWorld2D);
            Assert.IsNull(ball.PhysicsWorld);

            server.ServerManager.Spawn(ball);
            server.ServerManager.Spawn(crate);
            NetworkPhysics physics = server.Physics;

            Assert.IsTrue(ball.PhysicsBody2D.IsValid);
            Assert.AreEqual(1, ball.PhysicsBodies2D.Count);
            Assert.AreEqual(ball.PhysicsBody2D.Handle, ball.PhysicsBodies2D[0].Handle);
            Assert.AreSame(physics.WorldOf2D(serverScene), ball.PhysicsWorld2D);
            Assert.AreSame(ball.PhysicsWorld2D, ball.PhysicsBody2D.World);
            Assert.IsFalse(ball.PhysicsBody.IsValid);
            Assert.IsEmpty(ball.PhysicsBodies);
            Assert.AreSame(physics.WorldOf(serverScene), ball.PhysicsWorld);
            Assert.IsTrue(crate.PhysicsBody.IsValid);
            Assert.AreEqual(crate.PhysicsBody.Handle, crate.PhysicsBodies.Single().Handle);
            Assert.AreSame(crate.PhysicsWorld, crate.PhysicsBody.World);

            PhysicsBody2D ballBody2D = ball.PhysicsBody2D;

            ballBody2D.Position = new System.Numerics.Vector2(2f, 1f);

            Assert.AreEqual(new Vector2(2f, 1f), ball.GetComponent<Rigidbody2D>().position);
        }

        [Test]
        public void TryGetObjectFindsTheSpawnedOwnerOfABodyOnlyInItsOwnWorld()
        {
            NetworkObject ballPrefab = Ball2DPrefab();
            NetworkObject cratePrefab = Ball3DPrefab();
            NetworkManager server = StartServer();
            NetworkObject ball = Spawned(server, ballPrefab, new Vector3(0f, 0f, 0f));
            NetworkObject crate = Spawned(server, cratePrefab, new Vector3(0f, 5f, 0f));
            NetworkObject unspawned = Instance(ballPrefab, new Vector3(0f, -5f, 0f));
            Rigidbody2D loose = LooseBody2D(new Vector2(5f, 0f));
            IPhysicsWorld2D world = ball.PhysicsWorld2D;
            BodyHandle looseBody = server.Physics.Body2DOf(loose.transform).Handle;
            BodyHandle unspawnedBody = server.Physics.Body2DOf(unspawned.transform).Handle;
            Scene otherScene = EditorSceneManager.NewPreviewScene();
            RunFrames(1);

            try
            {
                Assert.IsTrue(server.TryGetObject(world, ball.PhysicsBody2D.Handle, out NetworkObject found));
                Assert.AreSame(ball, found);
                Assert.IsTrue(world.Raycast(new System.Numerics.Vector2(-5f, 0f), System.Numerics.Vector2.UnitX, 10f, QueryFilter.All, out RayHit2D hit));
                Assert.IsTrue(server.TryGetObject(world, hit.Body, out found));
                Assert.AreSame(ball, found);
                Assert.IsTrue(server.TryGetObject(crate.PhysicsWorld, crate.PhysicsBody.Handle, out found));
                Assert.AreSame(crate, found);

                Assert.IsTrue(looseBody.IsValid);
                Assert.IsFalse(server.TryGetObject(world, looseBody, out found));
                Assert.IsNull(found);
                Assert.IsTrue(unspawnedBody.IsValid);
                Assert.IsFalse(server.TryGetObject(world, unspawnedBody, out found));
                Assert.IsFalse(server.TryGetObject(world, default, out found));
                Assert.IsFalse(server.TryGetObject((IPhysicsWorld2D)null, ball.PhysicsBody2D.Handle, out found));
                Assert.IsFalse(server.TryGetObject(server.Physics.WorldOf2D(otherScene), ball.PhysicsBody2D.Handle, out found));
                Assert.IsFalse(server.TryGetObject(new UnityPhysicsWorld2D(serverScene), ball.PhysicsBody2D.Handle, out found));

                BodyHandle ballBody = ball.PhysicsBody2D.Handle;
                server.ServerManager.Despawn(ball);

                Assert.IsFalse(server.TryGetObject(world, ballBody, out found));
                Assert.IsNull(found);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(otherScene);
            }
        }

        [Test]
        public void ATrigger2DReportsOneContactPerBodyWithItsObject()
        {
            NetworkObject ballPrefab = Ball2DPrefab();
            var nose = new GameObject("Nose");
            nose.transform.SetParent(ballPrefab.transform, false);
            nose.transform.localPosition = new Vector3(0.6f, 0f, 0f);
            nose.AddComponent<CircleCollider2D>().radius = 0.3f;
            NetworkObject sensorPrefab = Sensor2DPrefab();
            NetworkManager server = StartServer();
            NetworkTrigger2D sensor = Spawned(server, sensorPrefab, new Vector3(0f, 0f, 0f)).GetComponent<NetworkTrigger2D>();
            Listen(sensor);
            NetworkTrigger2D plain = PlainTrigger2D(new Vector2(3.5f, 0f));
            int plainEnters = 0;
            int plainContacts = 0;
            plain.OnEnter += other => plainEnters++;
            plain.OnContactEnter += contact => plainContacts++;
            NetworkObject ball = Spawned(server, ballPrefab, new Vector3(-4f, 0f, 0f));
            PhysicsBody2D ballBody2D = ball.PhysicsBody2D;
            ballBody2D.Velocity = new System.Numerics.Vector2(6f, 0f);

            RunFrames(120);

            string name = ball.name;
            Assert.AreEqual(2, events.Count(line => line.StartsWith("enter ")));
            Assert.AreEqual(2, events.Count(line => line.StartsWith("exit ")));
            CollectionAssert.AreEqual(new[] { $"contact enter {name} {ball.PhysicsBody2D.Handle.Value}", $"contact exit {name} {ball.PhysicsBody2D.Handle.Value}" }, events.Where(line => line.StartsWith("contact")));
            Assert.Less(events.FindIndex(line => line.StartsWith("enter ")), events.FindIndex(line => line.StartsWith("contact enter")));
            Assert.Greater(events.FindIndex(line => line.StartsWith("contact exit")), events.FindLastIndex(line => line.StartsWith("exit ")));
            Assert.AreEqual(2, plainEnters);
            Assert.AreEqual(0, plainContacts);
        }

        [Test]
        public void DisablingATrigger2DClearsItsBodiesWithoutAContactExit()
        {
            NetworkObject ballPrefab = Ball2DPrefab();
            NetworkObject sensorPrefab = Sensor2DPrefab();
            NetworkManager server = StartServer();
            NetworkTrigger2D sensor = Spawned(server, sensorPrefab, new Vector3(0f, 0f, 0f)).GetComponent<NetworkTrigger2D>();
            Listen(sensor);
            NetworkObject ball = Spawned(server, ballPrefab, new Vector3(-1.4f, 0f, 0f));
            PhysicsBody2D ballBody2D = ball.PhysicsBody2D;
            ballBody2D.Velocity = new System.Numerics.Vector2(0.5f, 0f);
            RunFrames(20);

            Call(sensor, "OnDisable");
            RunFrames(20);
            Call(sensor, "OnEnable");
            RunFrames(20);

            string body = ball.PhysicsBody2D.Handle.Value.ToString();
            CollectionAssert.AreEqual(new[] { $"contact enter {ball.name} {body}", $"contact enter {ball.name} {body}" }, events.Where(line => line.StartsWith("contact")));
        }

        [Test]
        public void ACollision2DGivesStaticAndLooseBodyContactsWithoutAnObjectAndTheirPoints()
        {
            NetworkObject bumperPrefab = Bumper2DPrefab();
            NetworkObject ledgePrefab = TestPrefabs.Create("Ledge2D", LedgePrefabId);
            ledgePrefab.gameObject.AddComponent<BoxCollider2D>().size = new Vector2(1f, 4f);
            prefabs.Add(ledgePrefab);
            NetworkManager server = StartServer();
            NetworkObject ledge = Spawned(server, ledgePrefab, new Vector3(0f, 20f, 0f));
            var wall = new GameObject("Wall");
            created.Add(wall);
            SceneManager.MoveGameObjectToScene(wall, serverScene);
            wall.transform.position = new Vector3(0f, 0f, 0f);
            wall.AddComponent<BoxCollider2D>().size = new Vector2(1f, 4f);
            Rigidbody2D loose = LooseBody2D(new Vector2(0f, 10f));
            BodyHandle looseBody = server.Physics.Body2DOf(loose.transform).Handle;
            NetworkObject first = Spawned(server, bumperPrefab, new Vector3(-2f, 0f, 0f));
            NetworkObject second = Spawned(server, bumperPrefab, new Vector3(-2f, 10f, 0f));
            NetworkObject third = Spawned(server, bumperPrefab, new Vector3(-2f, 20f, 0f));
            var contacts = new List<(NetworkObject Bumper, NetworkContact Contact)>();
            var pointCounts = new List<int>();
            var points = new List<ContactPointInfo2D>();
            foreach (NetworkObject bumper in new[] { first, second, third })
            {
                var collision = bumper.GetComponent<NetworkCollision2D>();
                Call(collision, "OnEnable");
                enabled.Add(collision);
                collision.OnContactEnter += contact =>
                {
                    contacts.Add((bumper, contact));
                    pointCounts.Add(collision.GetContactPoints(contact, points));
                };
                PhysicsBody2D bumperBody2D = bumper.PhysicsBody2D;
                bumperBody2D.Velocity = new System.Numerics.Vector2(6f, 0f);
            }

            RunFrames(30);

            Assert.IsFalse(ledge.PhysicsBody2D.IsValid);
            foreach (NetworkObject bumper in new[] { first, second, third })
            {
                Assert.IsTrue(contacts.Any(entry => entry.Bumper == bumper));
            }

            Assert.That(contacts.Where(entry => entry.Bumper != second).Select(entry => entry.Contact.Body.IsValid), Is.All.False);
            Assert.That(contacts.Where(entry => entry.Bumper == second).Select(entry => entry.Contact.Body), Is.All.EqualTo(looseBody));
            Assert.That(contacts.Select(entry => entry.Contact.Object), Is.All.Null);
            Assert.That(pointCounts, Is.All.GreaterThan(0));
        }

        [Test]
        public void ACollision2DWithoutABackendGivesNoPointsAndRejectsANullList()
        {
            var gameObject = new GameObject("Plain");
            created.Add(gameObject);
            gameObject.AddComponent<BoxCollider2D>();
            gameObject.AddComponent<Rigidbody2D>();
            var collision = gameObject.AddComponent<NetworkCollision2D>();
            var points = new List<ContactPointInfo2D> { new ContactPointInfo2D(System.Numerics.Vector2.One, System.Numerics.Vector2.UnitY, 1f) };

            Assert.AreEqual(0, collision.GetContactPoints(default, points));
            Assert.IsEmpty(points);
            Assert.Throws<ArgumentNullException>(() => collision.GetContactPoints(default, null));
        }

        [Test]
        public void ATriggerReportsOneContactPerBodyAndACollisionAsksTheRigidbodyWorldForPoints()
        {
            NetworkObject ballPrefab = Ball3DPrefab();
            NetworkObject sensorPrefab = Sensor3DPrefab();
            NetworkObject bumperPrefab = Bumper3DPrefab();
            NetworkManager server = StartServer();
            NetworkTrigger sensor = Spawned(server, sensorPrefab, new Vector3(0f, 0f, 0f)).GetComponent<NetworkTrigger>();
            Listen(sensor);
            NetworkObject ball = Spawned(server, ballPrefab, new Vector3(-4f, 0f, 0f));
            PhysicsBody ballBody = ball.PhysicsBody;
            ballBody.Velocity = new System.Numerics.Vector3(6f, 0f, 0f);
            var wall = new GameObject("Wall");
            created.Add(wall);
            SceneManager.MoveGameObjectToScene(wall, serverScene);
            wall.transform.position = new Vector3(0f, 10f, 0f);
            wall.AddComponent<BoxCollider>().size = new Vector3(1f, 4f, 4f);
            NetworkObject bumper = Spawned(server, bumperPrefab, new Vector3(-2f, 10f, 0f));
            var collision = bumper.GetComponent<NetworkCollision>();
            Call(collision, "OnEnable");
            enabled.Add(collision);
            var staticPoints = new List<int>();
            var points = new List<ContactPointInfo>();
            collision.OnContactEnter += contact =>
            {
                Assert.IsFalse(contact.Body.IsValid);
                Assert.IsNull(contact.Object);
                staticPoints.Add(collision.GetContactPoints(contact, points));
            };
            PhysicsBody bumperBody = bumper.PhysicsBody;
            bumperBody.Velocity = new System.Numerics.Vector3(6f, 0f, 0f);

            RunFrames(90);

            string body = ball.PhysicsBody.Handle.Value.ToString();
            CollectionAssert.AreEqual(new[] { $"contact enter {ball.name} {body}", $"contact exit {ball.name} {body}" }, events.Where(line => line.StartsWith("contact")));
            Assert.IsNotEmpty(staticPoints);
            Assert.That(staticPoints, Is.All.EqualTo(0));
        }

        [Test]
        public void CompareFindsNothingWhenTheDescriptionMatchesThePrefab()
        {
            GameObject prefab = DescribedPrefab2D();
            Assert.IsTrue(BodyDescriptions.TryDescribe2D(prefab, out BodyDesc2D described));
            ColliderDesc2D box = described.Colliders[0];
            var written = new BodyDesc2D(
                BodyKind.Dynamic,
                new[] { new ColliderDesc2D(BodyShape2D.Box(new System.Numerics.Vector2(0.5f, 1f)), new System.Numerics.Vector2(0.5f, 0f), 0f, box.Material, 0, false) },
                new System.Numerics.Vector2(10f, -3f),
                1f,
                2f,
                new BodyMotion2D(BodyLocks2D.None, 0f, 0f, 0.05f));

            CollectionAssert.IsEmpty(BodyDescriptions.Compare(prefab, new PrefabBodies(described)));
            CollectionAssert.IsEmpty(BodyDescriptions.Compare(prefab, new PrefabBodies(written)));
            CollectionAssert.IsEmpty(BodyDescriptions.Compare(prefab, new PrefabBodies(With2D(written, BodyShape2D.Box(new System.Numerics.Vector2(0.5f * (1f + 1e-6f), 1f)), 2f))));
        }

        [Test]
        public void CompareListsEachMismatchWithBothValues()
        {
            GameObject prefab = DescribedPrefab2D();
            Assert.IsTrue(BodyDescriptions.TryDescribe2D(prefab, out BodyDesc2D described));
            BodyDesc2D wrongShape = With2D(described, BodyShape2D.Box(new System.Numerics.Vector2(0.5f, 1.5f)), 3f);
            var twoColliders = new BodyDesc2D(described.Kind, new[] { described.Colliders[0], described.Colliders[0] }, described.Position, described.Rotation, described.Mass, described.Motion);
            var circle = With2D(described, BodyShape2D.Circle(1f), 2f);

            CollectionAssert.AreEqual(
                new[] { "Body2D.Mass: prefab 2, description 3", "Body2D.Colliders[0].Shape.HalfExtents: prefab <0.5, 1>, description <0.5, 1.5>" },
                BodyDescriptions.Compare(prefab, new PrefabBodies(wrongShape)));
            CollectionAssert.AreEqual(new[] { "Body2D.Colliders.Count: prefab 1, description 2" }, BodyDescriptions.Compare(prefab, new PrefabBodies(twoColliders)));
            CollectionAssert.AreEqual(new[] { "Body2D.Colliders[0].Shape.Kind: prefab Box, description Circle" }, BodyDescriptions.Compare(prefab, new PrefabBodies(circle)));
            CollectionAssert.AreEqual(
                new[] { "Body2D: prefab body, description none", "Body: prefab none, description body" },
                BodyDescriptions.Compare(prefab, new PrefabBodies(body: new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(1f), System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, 1f))));
        }

        [Test]
        public void CompareChecksA3DBodyAndReportsAnUnsupportedColliderAsALine()
        {
            var prefab = new GameObject("Crate");
            created.Add(prefab);
            prefab.AddComponent<BoxCollider>().size = new Vector3(2f, 2f, 2f);
            prefab.AddComponent<Rigidbody>();
            Assert.IsTrue(BodyDescriptions.TryDescribe(prefab, out BodyDesc described));
            ColliderDesc box = described.Colliders[0];
            var turned = new BodyDesc(described.Kind, new[] { new ColliderDesc(box.Shape, box.Position, System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, 0.5f), box.Material, box.Layer, box.IsTrigger) }, described.Position, described.Rotation, described.Mass, described.Motion);

            CollectionAssert.IsEmpty(BodyDescriptions.Compare(prefab, new PrefabBodies(body: described)));
            Assert.AreEqual(1, BodyDescriptions.Compare(prefab, new PrefabBodies(body: turned)).Count);
            StringAssert.StartsWith("Body.Colliders[0].Rotation: prefab <0, 0, 0, 1>, description <", BodyDescriptions.Compare(prefab, new PrefabBodies(body: turned))[0]);

            prefab.GetComponent<BoxCollider>().includeLayers = 1 << 3;
            IReadOnlyList<string> unsupported = BodyDescriptions.Compare(prefab, new PrefabBodies(body: described));

            Assert.AreEqual(1, unsupported.Count);
            StringAssert.StartsWith("Body: BoxCollider on Crate: includeLayers", unsupported[0]);
            Assert.Throws<ArgumentNullException>(() => BodyDescriptions.Compare(null, new PrefabBodies()));
            Assert.Throws<ArgumentNullException>(() => BodyDescriptions.Compare(prefab, null));
        }

        [Test]
        public void CompareChecksTheChildBodiesInHierarchyOrderWithTheirLocalPose()
        {
            GameObject prefab = DescribedPrefab2D();
            prefab.transform.SetPositionAndRotation(new Vector3(5f, 1f, 0f), Quaternion.Euler(0f, 0f, 90f));
            prefab.AddComponent<NetworkObject>();
            GameObject wheel = Child2D(prefab, "Wheel", new Vector3(5f, 3f, 0f));
            GameObject hidden = Child2D(prefab, "Hidden", new Vector3(5f, 4f, 0f));
            hidden.SetActive(false);
            GameObject nested = Child2D(prefab, "Nested", new Vector3(5f, 5f, 0f));
            nested.AddComponent<NetworkObject>();
            var arm = new GameObject("Arm");
            arm.transform.SetParent(prefab.transform, false);
            arm.transform.localPosition = new Vector3(0f, 0f, 2f);
            arm.AddComponent<SphereCollider>().radius = 0.5f;
            arm.AddComponent<Rigidbody>();
            Assert.IsTrue(BodyDescriptions.TryDescribe2D(prefab, out BodyDesc2D root));
            Assert.IsTrue(BodyDescriptions.TryDescribe2D(wheel, out BodyDesc2D wheelBody));
            Assert.IsTrue(BodyDescriptions.TryDescribe(arm, out BodyDesc armBody));
            var wheelLocal = new BodyDesc2D(wheelBody.Kind, wheelBody.Colliders, new System.Numerics.Vector2(2f, 0f), -MathF.PI / 2f, wheelBody.Mass, wheelBody.Motion);
            var armLocal = new BodyDesc(armBody.Kind, armBody.Colliders, new System.Numerics.Vector3(0f, 0f, 2f), System.Numerics.Quaternion.Identity, armBody.Mass, armBody.Motion);

            CollectionAssert.IsEmpty(BodyDescriptions.Compare(prefab, new PrefabBodies(root, childBodies2D: new[] { wheelLocal }, childBodies: new[] { armLocal })));
            CollectionAssert.AreEqual(
                new[] { "ChildBodies2D.Count: prefab 1, description 0", "ChildBodies.Count: prefab 1, description 0" },
                BodyDescriptions.Compare(prefab, new PrefabBodies(root)));
            var moved = new BodyDesc2D(wheelLocal.Kind, wheelLocal.Colliders, new System.Numerics.Vector2(2f, 1f), wheelLocal.Rotation, 3f, wheelLocal.Motion);
            IReadOnlyList<string> lines = BodyDescriptions.Compare(prefab, new PrefabBodies(root, childBodies2D: new[] { moved }, childBodies: new[] { armLocal }));
            Assert.AreEqual(2, lines.Count, string.Join("\n", lines));
            StringAssert.StartsWith("ChildBodies2D[0] (Wheel).Position: prefab <2", lines[0]);
            StringAssert.EndsWith(", description <2, 1>", lines[0]);
            Assert.AreEqual("ChildBodies2D[0] (Wheel).Mass: prefab 1, description 3", lines[1]);
        }

        private GameObject Child2D(GameObject parent, string name, Vector3 position)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, true);
            child.transform.position = position;
            child.AddComponent<CircleCollider2D>().radius = 0.25f;
            child.AddComponent<Rigidbody2D>();
            return child;
        }

        private static BodyDesc2D With2D(in BodyDesc2D source, BodyShape2D shape, float mass)
        {
            ColliderDesc2D first = source.Colliders[0];
            var collider = new ColliderDesc2D(shape, first.Position, first.Rotation, first.Material, first.Layer, first.IsTrigger);
            return new BodyDesc2D(source.Kind, new[] { collider }, source.Position, source.Rotation, mass, source.Motion);
        }

        private GameObject DescribedPrefab2D()
        {
            var prefab = new GameObject("Paddle");
            created.Add(prefab);
            var box = prefab.AddComponent<BoxCollider2D>();
            box.size = new Vector2(1f, 2f);
            box.offset = new Vector2(0.5f, 0f);
            var rigidbody = prefab.AddComponent<Rigidbody2D>();
            rigidbody.mass = 2f;
            rigidbody.gravityScale = 0f;
            rigidbody.linearDamping = 0f;
            rigidbody.angularDamping = 0.05f;
            return prefab;
        }

        private void Listen(NetworkTrigger2D trigger)
        {
            Call(trigger, "OnEnable");
            enabled.Add(trigger);
            trigger.OnEnter += other => events.Add("enter " + other.name);
            trigger.OnExit += other => events.Add("exit " + other.name);
            trigger.OnContactEnter += contact => events.Add($"contact enter {contact.Object?.name} {contact.Body.Value}");
            trigger.OnContactExit += contact => events.Add($"contact exit {contact.Object?.name} {contact.Body.Value}");
        }

        private void Listen(NetworkTrigger trigger)
        {
            Call(trigger, "OnEnable");
            enabled.Add(trigger);
            trigger.OnEnter += other => events.Add("enter " + other.name);
            trigger.OnExit += other => events.Add("exit " + other.name);
            trigger.OnContactEnter += contact => events.Add($"contact enter {contact.Object?.name} {contact.Body.Value}");
            trigger.OnContactExit += contact => events.Add($"contact exit {contact.Object?.name} {contact.Body.Value}");
        }

        private NetworkTrigger2D PlainTrigger2D(Vector2 position)
        {
            var zone = new GameObject("Plain");
            created.Add(zone);
            SceneManager.MoveGameObjectToScene(zone, serverScene);
            zone.transform.position = position;
            var box = zone.AddComponent<BoxCollider2D>();
            box.size = new Vector2(2f, 2f);
            box.isTrigger = true;
            var trigger = zone.AddComponent<NetworkTrigger2D>();
            Call(trigger, "OnEnable");
            enabled.Add(trigger);
            return trigger;
        }

        private Rigidbody2D LooseBody2D(Vector2 position)
        {
            var gameObject = new GameObject("Loose");
            created.Add(gameObject);
            SceneManager.MoveGameObjectToScene(gameObject, serverScene);
            gameObject.transform.position = position;
            gameObject.AddComponent<BoxCollider2D>().size = new Vector2(1f, 4f);
            var rigidbody = gameObject.AddComponent<Rigidbody2D>();
            rigidbody.gravityScale = 0f;
            rigidbody.mass = 100f;
            rigidbody.position = position;
            return rigidbody;
        }

        private NetworkObject Ball2DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Ball2D", BallPrefabId);
            made.gameObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0f;
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Sensor2DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Sensor2D", SensorPrefabId);
            var box = made.gameObject.AddComponent<BoxCollider2D>();
            box.size = new Vector2(2f, 2f);
            box.isTrigger = true;
            made.gameObject.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            made.gameObject.AddComponent<NetworkTrigger2D>();
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Bumper2DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Bumper2D", BumperPrefabId);
            made.gameObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0f;
            made.gameObject.AddComponent<NetworkCollision2D>();
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Ball3DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Ball3D", Ball3DPrefabId);
            made.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody>().useGravity = false;
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Sensor3DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Sensor3D", Sensor3DPrefabId);
            var box = made.gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(2f, 2f, 2f);
            box.isTrigger = true;
            made.gameObject.AddComponent<Rigidbody>().isKinematic = true;
            made.gameObject.AddComponent<NetworkTrigger>();
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Bumper3DPrefab()
        {
            NetworkObject made = TestPrefabs.Create("Bumper3D", Bumper3DPrefabId);
            made.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            made.gameObject.AddComponent<Rigidbody>().useGravity = false;
            made.gameObject.AddComponent<NetworkCollision>();
            prefabs.Add(made);
            return made;
        }

        private NetworkObject Instance(NetworkObject prefab, Vector3 position)
        {
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab, position, Quaternion.identity);
            SceneManager.MoveGameObjectToScene(instance.gameObject, serverScene);
            created.Add(instance.gameObject);
            return instance;
        }

        private NetworkObject Spawned(NetworkManager server, NetworkObject prefab, Vector3 position)
        {
            NetworkObject instance = Instance(prefab, position);
            server.ServerManager.Spawn(instance);
            return instance;
        }

        private NetworkManager StartServer()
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
            manager.ServerManager.StartConnection(1);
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

        private static void Call(MonoBehaviour behaviour, string method) =>
            behaviour.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(behaviour, null);
    }
}
