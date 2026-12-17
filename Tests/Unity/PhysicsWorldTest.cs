using System;
using System.Collections.Generic;
using BundleFixture;
using Fomoxa.Networking;
using Fomoxa.Networking.Simulation;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Vector3 = UnityEngine.Vector3;

namespace Fomoxa.Unity.Tests
{
    public sealed class PhysicsWorldTest
    {
        private const uint PrefabId = 0xBD;
        private const string SharedScenePath = "Assets/FomoxaSharedPhysicsTest.unity";
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private Scene scene;
        private UnityPhysicsWorld world;
        private SimulationMode modeBefore;

        [SetUp]
        public void CreateWorld()
        {
            modeBefore = Physics.simulationMode;
            PhysicsSimulationOwner.Acquire();
            scene = EditorSceneManager.NewPreviewScene();
            world = new UnityPhysicsWorld(scene);
        }

        [TearDown]
        public void DestroyWorld()
        {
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

            managers.Clear();
            created.Clear();
            TestPrefabs.DestroyAllInScene();
            EditorSceneManager.ClosePreviewScene(scene);
            PhysicsSimulationOwner.Release();
            Assert.AreEqual(modeBefore, Physics.simulationMode);
            Assert.AreEqual(0, PhysicsStepOwners.Count);
        }

        [Test]
        public void AForceLastsOneStepAndAnImpulseChangesTheVelocityAtOnce()
        {
            PhysicsBody body = Body(new Vector3(0f, 0f, 0f), 2f);

            body.AddImpulse(new System.Numerics.Vector3(4f, 0f, 0f));

            Assert.AreEqual(2f, body.Velocity.X, 1e-5f);

            body.AddForce(new System.Numerics.Vector3(10f, 0f, 0f));
            world.Step(0.1f);

            Assert.AreEqual(2.5f, body.Velocity.X, 1e-4f);

            world.Step(0.1f);

            Assert.AreEqual(2.5f, body.Velocity.X, 1e-4f);
            Assert.AreEqual(2f, body.Mass);
            Assert.IsFalse(body.IsKinematic);
        }

        [Test]
        public void AnImpulseIsKeptByTheNextStep()
        {
            PhysicsBody body = Body(new Vector3(0f, 0f, 0f), 2f);

            body.AddImpulse(new System.Numerics.Vector3(4f, 0f, 0f));
            world.Step(0.5f);

            Assert.AreEqual(2f, body.Velocity.X, 1e-4f);
            Assert.AreEqual(1f, body.Position.X, 1e-3f);
        }

        [Test]
        public void ASnapshotHoldsEachDynamicBodyOnceAcrossRootsAndChildren()
        {
            Rigid(new Vector3(0f, 0f, 0f), 1f);
            Rigid(new Vector3(5f, 0f, 0f), 1f);
            Rigidbody parent = Rigid(new Vector3(10f, 0f, 0f), 1f);
            Rigidbody child = Rigid(new Vector3(10f, 5f, 0f), 1f);
            child.transform.SetParent(parent.transform, true);
            Rigidbody kinematic = Rigid(new Vector3(15f, 0f, 0f), 1f);
            kinematic.isKinematic = true;
            world.SetRewindable(world.Register(Rigid(new Vector3(20f, 0f, 0f), 1f)), false);
            PhysicsSnapshot snapshot = world.CreateSnapshot();

            world.Save(snapshot);

            Assert.AreEqual(4, UnityPhysicsWorld.EntryCount(snapshot));

            world.Save(snapshot);

            Assert.AreEqual(4, UnityPhysicsWorld.EntryCount(snapshot));
        }

        [Test]
        public void LoadRestoresEveryDynamicBodyButNotPinnedNewOrDestroyedOnes()
        {
            PhysicsBody registered = Body(new Vector3(0f, 0f, 0f), 1f);
            Rigidbody cosmetic = Rigid(new Vector3(5f, 0f, 0f), 1f);
            Rigidbody pinnedRigidbody = Rigid(new Vector3(10f, 0f, 0f), 1f);
            BodyHandle pinnedHandle = world.Register(pinnedRigidbody);
            var pinned = new PhysicsBody(world, pinnedHandle);
            Rigidbody destroyed = Rigid(new Vector3(15f, 0f, 0f), 1f);
            world.SetRewindable(pinnedHandle, false);
            PhysicsSnapshot snapshot = world.CreateSnapshot();
            world.Save(snapshot);

            registered.Position = new System.Numerics.Vector3(1f, 0f, 0f);
            cosmetic.position = new Vector3(6f, 0f, 0f);
            pinned.Position = new System.Numerics.Vector3(11f, 0f, 0f);
            UnityEngine.Object.DestroyImmediate(destroyed.gameObject);
            PhysicsBody later = Body(new Vector3(20f, 0f, 0f), 1f);
            later.Position = new System.Numerics.Vector3(21f, 0f, 0f);
            world.Load(snapshot);

            Assert.AreEqual(0f, registered.Position.X, 1e-5f);
            Assert.AreEqual(5f, cosmetic.position.x, 1e-5f);
            Assert.AreEqual(11f, pinned.Position.X, 1e-5f);
            Assert.AreEqual(21f, later.Position.X, 1e-5f);
        }

        [Test]
        public void SettingTheStateTeleportsAndWakesTheBodyAndLoadKeepsSleep()
        {
            Rigidbody rigidbody = Rigid(new Vector3(0f, 0f, 0f), 1f);
            var body = new PhysicsBody(world, world.Register(rigidbody));
            rigidbody.Sleep();
            PhysicsSnapshot snapshot = world.CreateSnapshot();
            world.Save(snapshot);

            body.State = new BodyState { Position = new System.Numerics.Vector3(3f, 0f, 0f), Rotation = System.Numerics.Quaternion.Identity, Velocity = new System.Numerics.Vector3(1f, 0f, 0f) };

            Assert.IsFalse(rigidbody.IsSleeping());
            Assert.AreEqual(3f, rigidbody.transform.position.x, 1e-5f);
            Assert.AreEqual(1f, body.Velocity.X, 1e-5f);

            world.Load(snapshot);

            Assert.IsTrue(rigidbody.IsSleeping());
            Assert.AreEqual(0f, body.Position.X, 1e-5f);
        }

        [Test]
        public void AQueryPoseMovesTheBodyForQueriesAndClearingItRestoresThePoseAndTheSleep()
        {
            Rigidbody rigidbody = Rigid(new Vector3(0f, 0f, 5f), 1f);
            BodyHandle handle = world.Register(rigidbody);
            world.Step(0f);
            rigidbody.Sleep();

            world.SetQueryPose(handle, new System.Numerics.Vector3(0f, 0f, 10f), System.Numerics.Quaternion.Identity);
            AssertRay(QueryFilter.All, handle, 9.5f);
            world.SetQueryPose(handle, new System.Numerics.Vector3(0f, 0f, 7f), System.Numerics.Quaternion.Identity);
            AssertRay(QueryFilter.All, handle, 6.5f);
            world.ClearQueryPose(handle);

            AssertRay(QueryFilter.All, handle, 4.5f);
            Assert.AreEqual(new Vector3(0f, 0f, 5f), rigidbody.position);
            Assert.IsTrue(rigidbody.IsSleeping());
            world.ClearQueryPose(handle);
            Assert.AreEqual(new Vector3(0f, 0f, 5f), rigidbody.position);
        }

        [Test]
        public void QueriesFindRegisteredBodies()
        {
            BodyHandle handle = world.Register(Rigid(new Vector3(0f, 0f, 5f), 1f));
            Rigid(new Vector3(0f, 5f, 5f), 1f);
            world.Step(0f);

            Assert.IsTrue(world.Raycast(System.Numerics.Vector3.Zero, new System.Numerics.Vector3(0f, 0f, 1f), 100f, out RayHit hit));
            Assert.AreEqual(handle, hit.Body);
            Assert.AreEqual(4.5f, hit.Distance, 1e-3f);
            var results = new BodyHandle[4];
            Assert.AreEqual(1, world.Overlap(new System.Numerics.Vector3(0f, 0f, 5f), 1f, results));
            Assert.AreEqual(handle, results[0]);
            Assert.IsTrue(world.Raycast(new System.Numerics.Vector3(0f, 5f, 0f), new System.Numerics.Vector3(0f, 0f, 1f), 100f, out RayHit unregistered));
            Assert.IsFalse(unregistered.Body.IsValid);
            Assert.AreEqual(-1, unregistered.ColliderIndex);
            Assert.IsFalse(world.Raycast(System.Numerics.Vector3.Zero, new System.Numerics.Vector3(0f, 1f, 0f), 100f, out _));
        }

        [Test]
        public void AHitGivesTheIndexOfTheColliderInTheDescriptionOfTheBody()
        {
            Rigidbody character = Rigid(new Vector3(0f, 0f, 5f), 1f);
            var head = new GameObject("Head");
            head.transform.SetParent(character.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            Collider headCollider = head.AddComponent<SphereCollider>();
            ((SphereCollider)headCollider).radius = 0.25f;
            BodyHandle handle = world.Register(character);
            var wall = new GameObject("Wall");
            created.Add(wall);
            SceneManager.MoveGameObjectToScene(wall, scene);
            wall.transform.position = new Vector3(0f, -3f, 5f);
            wall.AddComponent<BoxCollider>();
            world.Step(0f);
            var sources = new List<Collider>();
            Assert.IsTrue(BodyDescriptions.TryDescribe(character.gameObject, out _, sources));

            Assert.IsTrue(world.Raycast(new System.Numerics.Vector3(0f, 1.5f, 0f), System.Numerics.Vector3.UnitZ, 100f, out RayHit headHit));
            Assert.IsTrue(world.Raycast(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ, 100f, out RayHit bodyHit));
            Assert.IsTrue(world.ShapeCast(BodyShape.Sphere(0.1f), new System.Numerics.Vector3(0f, 1.5f, 0f), System.Numerics.Quaternion.Identity, System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out RayHit cast));
            Assert.IsTrue(world.Raycast(new System.Numerics.Vector3(0f, 1.5f, 5f), System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out RayHit inside));
            Assert.IsTrue(world.Raycast(new System.Numerics.Vector3(0f, -3f, 0f), System.Numerics.Vector3.UnitZ, 100f, out RayHit wallHit));

            Assert.AreEqual(1, sources.IndexOf(headCollider));
            Assert.AreEqual((handle, 1), (headHit.Body, headHit.ColliderIndex));
            Assert.AreEqual((handle, 0), (bodyHit.Body, bodyHit.ColliderIndex));
            Assert.AreEqual((handle, 1), (cast.Body, cast.ColliderIndex));
            Assert.AreEqual((handle, 1, 0f), (inside.Body, inside.ColliderIndex, inside.Distance));
            Assert.IsFalse(wallHit.Body.IsValid);
            Assert.AreEqual(-1, wallHit.ColliderIndex);
        }

        [Test]
        public void FiltersChooseLayersAndTriggersAndSkipABody()
        {
            BodyHandle trigger = Cube(new Vector3(0f, 0f, 2f), 0, true);
            BodyHandle near = Cube(new Vector3(0f, 0f, 5f), 0, false);
            BodyHandle far = Cube(new Vector3(0f, 0f, 8f), 3, false);
            world.Step(0f);
            var solid = new QueryFilter(-1, default, false);
            var results = new BodyHandle[4];

            AssertRay(QueryFilter.All, trigger, 1.5f);
            AssertRay(solid, near, 4.5f);
            AssertRay(new QueryFilter(-1, near, false), far, 7.5f);
            AssertRay(new QueryFilter(1 << 3, default, true), far, 7.5f);
            Assert.IsFalse(world.Raycast(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ, 100f, new QueryFilter(1 << 4, default, true), out _));
            BodyShape column = BodyShape.Box(new System.Numerics.Vector3(1f, 1f, 5f));
            var middle = new System.Numerics.Vector3(0f, 0f, 5f);
            Assert.AreEqual(3, world.Overlap(column, middle, System.Numerics.Quaternion.Identity, QueryFilter.All, results));
            Assert.AreEqual(2, world.Overlap(column, middle, System.Numerics.Quaternion.Identity, solid, results));
            Assert.AreEqual(1, world.Overlap(column, middle, System.Numerics.Quaternion.Identity, new QueryFilter(1, near, true), results));
            Assert.AreEqual(trigger, results[0]);
            Assert.AreEqual(3, world.Overlap(System.Numerics.Vector3.Zero, 10f, results));
        }

        [Test]
        public void ShapeCastsAndOverlapsTakeABoxASphereAndACapsule()
        {
            BodyHandle target = Cube(new Vector3(0f, 0f, 5f), 0, false);
            world.Step(0f);
            System.Numerics.Quaternion lying = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, MathF.PI / 2f);
            var shapes = new[]
            {
                (BodyShape.Box(new System.Numerics.Vector3(0.5f, 0.5f, 0.5f)), System.Numerics.Quaternion.Identity, 4f),
                (BodyShape.Sphere(0.5f), System.Numerics.Quaternion.Identity, 4f),
                (BodyShape.Capsule(0.5f, 0.5f), lying, 3.5f),
            };
            var results = new BodyHandle[4];

            foreach ((BodyShape shape, System.Numerics.Quaternion rotation, float distance) in shapes)
            {
                Assert.IsTrue(world.ShapeCast(shape, System.Numerics.Vector3.Zero, rotation, System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out RayHit hit), shape.Kind.ToString());
                Assert.AreEqual(target, hit.Body);
                Assert.AreEqual(distance, hit.Distance, 1e-2f, shape.Kind.ToString());
                Assert.AreEqual(-1f, hit.Normal.Z, 1e-3f);
                Assert.AreEqual(1, world.Overlap(shape, new System.Numerics.Vector3(0f, 0f, 4.2f), rotation, QueryFilter.All, results), shape.Kind.ToString());
                Assert.AreEqual(0, world.Overlap(shape, new System.Numerics.Vector3(0f, 2f, 4.2f), rotation, QueryFilter.All, results), shape.Kind.ToString());
            }

            BodyShape hull = BodyShape.ConvexHull(new[] { System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitX, System.Numerics.Vector3.UnitY, System.Numerics.Vector3.UnitZ });
            Assert.Throws<ArgumentException>(() => world.Overlap(hull, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, QueryFilter.All, results));
            Assert.Throws<ArgumentException>(() => world.ShapeCast(hull, System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.UnitZ, 1f, QueryFilter.All, out _));
        }

        [Test]
        public void AQueryStartingInsideAColliderHitsItAtDistanceZero()
        {
            BodyHandle inside = Cube(new Vector3(0f, 0f, 0f), 0, false);
            BodyHandle beyond = Cube(new Vector3(0f, 0f, 5f), 0, false);
            world.Step(0f);
            var origin = new System.Numerics.Vector3(0f, 0f, 0.1f);

            Assert.IsTrue(world.Raycast(origin, System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out RayHit ray));
            Assert.IsTrue(world.ShapeCast(BodyShape.Sphere(0.2f), origin, System.Numerics.Quaternion.Identity, System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out RayHit cast));
            Assert.IsTrue(world.Raycast(origin, System.Numerics.Vector3.UnitZ, 100f, new QueryFilter(-1, inside, true), out RayHit skipped));

            Assert.AreEqual((inside, 0f), (ray.Body, ray.Distance));
            Assert.AreEqual((inside, 0f), (cast.Body, cast.Distance));
            Assert.AreEqual(beyond, skipped.Body);
            Assert.AreEqual(4.4f, skipped.Distance, 1e-3f);
        }

        [Test]
        public void QueriesSeeABodySetThisTickAndAfterLoad()
        {
            BodyHandle body = world.CreateBody(new BodyDesc(BodyKind.Dynamic, new[] { CubeCollider(0, false) }, new System.Numerics.Vector3(0f, 0f, 5f), System.Numerics.Quaternion.Identity, 1f, new Fomoxa.Networking.Simulation.BodyMotion(BodyLocks.None, false, 0f, 0f)));
            world.Step(0f);
            PhysicsSnapshot snapshot = world.CreateSnapshot();
            world.Save(snapshot);

            world.SetBody(body, new BodyState { Position = new System.Numerics.Vector3(0f, 0f, 10f), Rotation = System.Numerics.Quaternion.Identity });
            AssertRay(QueryFilter.All, body, 9.5f);
            world.Load(snapshot);
            AssertRay(QueryFilter.All, body, 4.5f);
        }

        [Test]
        public void ImpulsesChangeTheVelocityAtOnceAndForcesAndTorquesActAtTheNextStep()
        {
            BodyHandle spun = Ball(BodyKind.Dynamic, false, 0f);
            BodyHandle struck = Ball(BodyKind.Dynamic, false, 10f);
            BodyHandle twisted = Ball(BodyKind.Dynamic, false, 20f);
            BodyHandle pushed = Ball(BodyKind.Dynamic, false, 30f);
            BodyHandle carried = Ball(BodyKind.Kinematic, false, 40f);
            world.Step(0f);
            float inertia = world.ObjectOf(spun).GetComponent<Rigidbody>().inertiaTensor.z;

            world.AddTorqueImpulse(spun, new System.Numerics.Vector3(0f, 0f, 0.5f));
            world.AddImpulseAtPoint(struck, new System.Numerics.Vector3(0f, 0f, 1f), world.GetBody(struck).Position + System.Numerics.Vector3.UnitX);
            world.AddTorque(twisted, new System.Numerics.Vector3(0f, 0f, 1f));
            world.AddForceAtPoint(pushed, new System.Numerics.Vector3(0f, 0f, 1f), world.GetBody(pushed).Position + System.Numerics.Vector3.UnitX);
            world.AddTorqueImpulse(carried, new System.Numerics.Vector3(0f, 0f, 0.5f));

            Assert.AreEqual(0.5f / inertia, world.GetBody(spun).AngularVelocity.Z, 1e-4f);
            Assert.AreEqual(0.5f, world.GetBody(struck).Velocity.Z, 1e-5f);
            Assert.AreEqual(-1f / inertia, world.GetBody(struck).AngularVelocity.Y, 1e-4f);
            Assert.AreEqual(System.Numerics.Vector3.Zero, world.GetBody(twisted).AngularVelocity);
            Assert.AreEqual(System.Numerics.Vector3.Zero, world.GetBody(pushed).Velocity);
            Assert.AreEqual(System.Numerics.Vector3.Zero, world.GetBody(carried).AngularVelocity);

            world.Step(0.5f);

            Assert.AreEqual(0.5f / inertia, world.GetBody(twisted).AngularVelocity.Z, 1e-3f);
            Assert.AreEqual(0.25f, world.GetBody(pushed).Velocity.Z, 1e-4f);
            Assert.AreEqual(-0.5f / inertia, world.GetBody(pushed).AngularVelocity.Y, 1e-3f);
        }

        [Test]
        public void ContinuousCollisionChoosesTheDetectionModeOfACreatedBody()
        {
            Assert.AreEqual(CollisionDetectionMode.ContinuousDynamic, world.ObjectOf(Ball(BodyKind.Dynamic, true, 0f)).GetComponent<Rigidbody>().collisionDetectionMode);
            Assert.AreEqual(CollisionDetectionMode.ContinuousSpeculative, world.ObjectOf(Ball(BodyKind.Kinematic, true, 10f)).GetComponent<Rigidbody>().collisionDetectionMode);
            Assert.AreEqual(CollisionDetectionMode.Discrete, world.ObjectOf(Ball(BodyKind.Dynamic, false, 20f)).GetComponent<Rigidbody>().collisionDetectionMode);
        }

        [Test]
        public void ANetworkBodyReadsAndWritesTheBodyInUnityTypes()
        {
            Rigidbody rigidbody = Rigid(new Vector3(1f, 0f, 0f), 2f);
            BodyHandle handle = world.Register(rigidbody);
            var body = new NetworkBody(new PhysicsBody(world, handle));

            body.Position = new Vector3(3f, 4f, 5f);
            body.Rotation = Quaternion.Euler(0f, 90f, 0f);
            body.Velocity = new Vector3(-1f, 0f, 0f);
            body.AngularVelocity = new Vector3(0f, 1f, 0f);

            Assert.IsTrue(body.IsValid);
            Assert.AreEqual(handle, body.Handle);
            Assert.AreEqual(handle, body.Core.Handle);
            Assert.AreEqual(2f, body.Mass);
            Assert.IsFalse(body.IsKinematic);
            Assert.Less(Vector3.Distance(new Vector3(3f, 4f, 5f), rigidbody.transform.position), 1e-4f);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 90f, 0f), body.Rotation), 0.01f);
            Assert.AreEqual(new System.Numerics.Vector3(-1f, 0f, 0f), body.Core.Velocity);
            Assert.AreEqual(1f, body.AngularVelocity.y, 1e-5f);
            NetworkBodyState state = body.State;
            Assert.AreEqual(body.Position, state.Position);
            Assert.AreEqual(body.Velocity, state.Velocity);
            state.Position = new Vector3(6f, 0f, 0f);
            body.State = state;
            Assert.AreEqual(6f, body.Core.Position.X, 1e-5f);
            body.AddImpulse(new Vector3(2f, 0f, 0f));
            Assert.AreEqual(0f, body.Velocity.x, 1e-4f);
            Assert.IsFalse(default(NetworkBody).IsValid);
        }

        [Test]
        public void UnityTypedQueriesThroughTheInterfaceMatchTheCoreQueries()
        {
            BodyHandle handle = world.Register(Rigid(new Vector3(0f, 0f, 5f), 1f));
            world.Step(0f);
            IPhysicsWorld queried = world;
            var results = new BodyHandle[4];
            BodyShape box = NetworkShapes.Box(new Vector3(0.25f, 0.25f, 0.25f));

            Assert.AreEqual(new System.Numerics.Vector3(0.25f, 0.25f, 0.25f), box.HalfExtents);
            Assert.IsTrue(queried.Raycast(Vector3.zero, Vector3.forward, 100f, out NetworkRayHit hit));
            Assert.AreEqual(handle, hit.Body);
            Assert.AreEqual(0, hit.ColliderIndex);
            Assert.AreEqual(4.5f, hit.Distance, 1e-3f);
            Assert.AreEqual(4.5f, hit.Point.z, 1e-3f);
            Assert.AreEqual(-1f, hit.Normal.z, 1e-3f);
            Assert.IsTrue(queried.Raycast(Vector3.zero, Vector3.forward, 100f, new QueryFilter(-1, default, false), out NetworkRayHit filtered));
            Assert.AreEqual(handle, filtered.Body);
            Assert.IsTrue(queried.ShapeCast(box, Vector3.zero, Quaternion.identity, Vector3.forward, 100f, QueryFilter.All, out NetworkRayHit cast));
            Assert.AreEqual(handle, cast.Body);
            Assert.AreEqual(4.25f, cast.Distance, 1e-2f);
            Assert.AreEqual(1, queried.Overlap(new Vector3(0f, 0f, 5f), 1f, results));
            Assert.AreEqual(handle, results[0]);
            Assert.AreEqual(1, queried.Overlap(box, new Vector3(0f, 0f, 5f), Quaternion.identity, QueryFilter.All, results));
            Assert.IsFalse(queried.Raycast(Vector3.zero, Vector3.up, 100f, out NetworkRayHit missed));
            Assert.IsFalse(missed.Body.IsValid);
        }

        [Test]
        public void NetworkBodyContactPointsClearTheListAndRejectNull()
        {
            var body = new NetworkBody(new PhysicsBody(world, world.Register(Rigid(Vector3.zero, 1f))));
            var points = new List<NetworkContactPoint> { default };

            Assert.AreEqual(0, body.GetContactPoints(default, points));
            Assert.AreEqual(0, points.Count);
            Assert.AreEqual(0, body.GetContactPoints(default, QueryFilter.All, points));
            Assert.Throws<ArgumentNullException>(() => body.GetContactPoints(default, null));
        }

        [Test]
        public void ContactPointsAreNotGivenByThisBackendAndTheListIsCleared()
        {
            BodyHandle body = Ball(BodyKind.Dynamic, false, 0f);
            var points = new List<ContactPointInfo> { default };

            Assert.AreEqual(0, world.GetContactPoints(body, default, QueryFilter.All, points));
            Assert.AreEqual(0, points.Count);
            Assert.Throws<ArgumentNullException>(() => world.GetContactPoints(body, default, QueryFilter.All, null));
        }

        [Test]
        public void CreatedBodiesAreRemovedAndUnknownHandlesThrow()
        {
            BodyHandle handle = world.CreateBody(new BodyDesc(BodyKind.Kinematic, BodyShape.Box(System.Numerics.Vector3.One), new System.Numerics.Vector3(1f, 2f, 3f), System.Numerics.Quaternion.Identity, 3f));

            Assert.IsTrue(world.Contains(handle));
            Assert.AreEqual(BodyKind.Kinematic, world.GetKind(handle));
            Assert.AreEqual(2f, world.GetBody(handle).Position.Y, 1e-5f);
            Assert.IsTrue(world.RemoveBody(handle));
            Assert.IsFalse(world.Contains(handle));
            Assert.IsFalse(world.RemoveBody(handle));
            Assert.Throws<ArgumentException>(() => world.GetBody(handle));
            Assert.IsFalse(new PhysicsBody(world, handle).IsValid);
        }

        [Test]
        public void TheSimulationModeIsOwnedByCountAndAnApplicationChangeIsKept()
        {
            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode);

            PhysicsSimulationOwner.Acquire();
            PhysicsSimulationOwner.Release();

            Assert.AreEqual(SimulationMode.Script, Physics.simulationMode);

            PhysicsSimulationOwner.Acquire();
            Physics.simulationMode = SimulationMode.Update;
            PhysicsSimulationOwner.Release();

            Assert.AreEqual(SimulationMode.Update, Physics.simulationMode);
            Physics.simulationMode = SimulationMode.Script;
        }

        [Test]
        public void ANetworkManagerThatSimulatesPhysicsStepsTheSceneOfItsObjectsEachTick()
        {
            NetworkObject prefab = TestPrefabs.Create("Physical", PrefabId);
            var prefabBody = prefab.gameObject.AddComponent<Rigidbody>();
            prefabBody.useGravity = false;
            NetworkManager server = CreateManager(prefab, true);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            server.ServerManager.Spawn(instance);
            NetworkBody body = instance.Body;

            Assert.IsTrue(body.IsValid);
            Assert.AreEqual(1, instance.Bodies.Count);
            Assert.AreEqual(body.Handle, instance.Bodies[0].Handle);
            Assert.AreSame(instance.Bodies, instance.Bodies);
            Assert.AreEqual(0, instance.Bodies2D.Count);
            body.Velocity = new Vector3(3f, 0f, 0f);
            RunFrames(30);

            Assert.AreEqual(3f, body.Position.x, 0.2f);
            Assert.AreEqual(3f, body.Core.Position.X, 0.2f);
            Assert.AreEqual(2, PhysicsSimulationOwner.Owners);
        }

        [Test]
        public void ScenesThatShareAPhysicsSceneAreOneWorldSteppedOnceAndSavedTogether()
        {
            Scene first = SceneManager.GetActiveScene();
            System.IO.File.WriteAllText(SharedScenePath, "%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            AssetDatabase.ImportAsset(SharedScenePath);
            Scene second = EditorSceneManager.OpenScene(SharedScenePath, OpenSceneMode.Additive);
            var worlds = new PhysicsWorlds();
            try
            {
                Rigidbody inFirst = RigidIn(first, new Vector3(100f, 0f, 0f));
                Rigidbody inSecond = RigidIn(second, new Vector3(200f, 0f, 0f));
                inSecond.linearVelocity = new Vector3(1f, 0f, 0f);
                UnityPhysicsWorld shared = worlds.Of(first);

                Assert.AreSame(shared, worlds.Of(second));
                Assert.AreEqual(2, shared.Scenes.Count);
                PhysicsSteps.Step(worlds, 0.5f);

                Assert.AreEqual(200.5f, inSecond.position.x, 1e-3f);
                PhysicsSnapshot snapshot = shared.CreateSnapshot();
                shared.Save(snapshot);
                inFirst.position = new Vector3(101f, 0f, 0f);
                inSecond.position = new Vector3(201f, 0f, 0f);
                shared.Load(snapshot);
                Assert.AreEqual(100f, inFirst.position.x, 1e-5f);
                Assert.AreEqual(200.5f, inSecond.position.x, 1e-3f);
                Assert.AreNotSame(shared, worlds.Of(scene));
            }
            finally
            {
                worlds.ReleaseStepping();
                EditorSceneManager.CloseScene(second, true);
                AssetDatabase.DeleteAsset(SharedScenePath);
            }
        }

        [Test]
        public void AWorldIsSteppedByOneOwnerAtATimeAndPassesOnWhenReleased()
        {
            var first = new PhysicsWorlds();
            var second = new PhysicsWorlds();
            Rigidbody moving = Rigid(new Vector3(0f, 0f, 0f), 1f);
            moving.linearVelocity = new Vector3(1f, 0f, 0f);
            first.Of(scene);
            second.Of(scene);
            try
            {
                PhysicsSteps.Step(first, 0.5f);
                PhysicsSteps.Step(second, 0.5f);

                Assert.AreEqual(0.5f, moving.position.x, 1e-3f);

                first.ReleaseStepping();
                PhysicsSteps.Step(second, 0.5f);
                PhysicsSteps.Step(first, 0.5f);

                Assert.AreEqual(1f, moving.position.x, 1e-3f);
            }
            finally
            {
                first.ReleaseStepping();
                second.ReleaseStepping();
            }
        }

        [Test]
        public void AProxyIsKinematicFollowsItsTransformIsLeftOutOfTheSnapshotAndEnds()
        {
            NetworkObject networkObject = TestPrefabs.Create("Proxy", PrefabId);
            created.Add(networkObject.gameObject);
            SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
            networkObject.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            var rigidbody = networkObject.gameObject.AddComponent<Rigidbody>();
            rigidbody.useGravity = false;
            var worlds = new PhysicsWorlds();
            networkObject.transform.position = new Vector3(3f, 0f, 0f);

            worlds.PlaceProxy(networkObject);

            Assert.IsTrue(rigidbody.isKinematic);
            Assert.AreEqual(3f, rigidbody.position.x, 1e-5f);
            PhysicsSnapshot snapshot = worlds.Of(scene).CreateSnapshot();
            worlds.Of(scene).Save(snapshot);
            Assert.AreEqual(0, UnityPhysicsWorld.EntryCount(snapshot));

            worlds.EndProxy(networkObject);

            Assert.IsFalse(rigidbody.isKinematic);
            worlds.Of(scene).Save(snapshot);
            Assert.AreEqual(1, UnityPhysicsWorld.EntryCount(snapshot));
        }

        [Test]
        public void EveryActiveRigidbodyOfTheTreeIsABodyInTreeOrderFixedWhileTheObjectIsBound()
        {
            NetworkObject networkObject = TestPrefabs.Create("Ragdoll", PrefabId);
            created.Add(networkObject.gameObject);
            SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
            networkObject.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            networkObject.gameObject.AddComponent<Rigidbody>();
            Rigidbody arm = Limb(networkObject.transform, "Arm");
            Rigidbody hand = Limb(arm.transform, "Hand");
            Rigidbody hidden = Limb(networkObject.transform, "Hidden");
            hidden.gameObject.SetActive(false);
            var tail = new GameObject("Tail");
            tail.transform.SetParent(networkObject.transform, false);
            tail.AddComponent<CircleCollider2D>().radius = 0.25f;
            tail.AddComponent<Rigidbody2D>();
            networkObject.gameObject.SetActive(false);
            var worlds = new PhysicsWorlds();

            IReadOnlyList<PhysicsBody> bodies = worlds.BodiesOf(networkObject);
            networkObject.gameObject.SetActive(true);
            hidden.gameObject.SetActive(true);
            Limb(networkObject.transform, "Late");

            Assert.AreEqual(3, bodies.Count);
            Assert.AreEqual(worlds.BodyOf(networkObject).Handle, bodies[0].Handle);
            Assert.AreEqual(worlds.Of(scene).Register(arm), bodies[1].Handle);
            Assert.AreEqual(worlds.Of(scene).Register(hand), bodies[2].Handle);
            Assert.AreSame(bodies, worlds.BodiesOf(networkObject));
            Assert.AreEqual(1, worlds.Bodies2DOf(networkObject).Count);
            Assert.AreEqual(0, worlds.BodiesOf(null).Count);

            var stepping = new List<IPhysicsSimulation>();
            worlds.WorldsToStep(stepping);
            worlds.ReleaseStepping();

            Assert.AreEqual(5, worlds.BodiesOf(networkObject).Count);
        }

        [Test]
        public void AProxyMakesTheRootAndTheChildBodiesWithANetworkTransformKinematic()
        {
            NetworkObject networkObject = TestPrefabs.Create("ProxyRagdoll", PrefabId);
            created.Add(networkObject.gameObject);
            SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
            networkObject.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            var root = networkObject.gameObject.AddComponent<Rigidbody>();
            Rigidbody synced = Limb(networkObject.transform, "Synced");
            synced.gameObject.AddComponent<NetworkTransform>();
            synced.transform.localPosition = new Vector3(0f, 2f, 0f);
            Rigidbody free = Limb(networkObject.transform, "Free");
            free.transform.localPosition = new Vector3(0f, -2f, 0f);
            networkObject.transform.position = new Vector3(3f, 0f, 0f);
            var worlds = new PhysicsWorlds();

            worlds.PlaceProxy(networkObject);

            Assert.IsTrue(root.isKinematic);
            Assert.IsTrue(synced.isKinematic);
            Assert.IsFalse(free.isKinematic);
            Assert.AreEqual(3f, synced.position.x, 1e-5f);
            Assert.AreEqual(2f, synced.position.y, 1e-5f);
            PhysicsSnapshot snapshot = worlds.Of(scene).CreateSnapshot();
            worlds.Of(scene).Save(snapshot);
            Assert.AreEqual(1, UnityPhysicsWorld.EntryCount(snapshot));

            worlds.EndProxy(networkObject);

            Assert.IsFalse(root.isKinematic);
            Assert.IsFalse(synced.isKinematic);
            worlds.Of(scene).Save(snapshot);
            Assert.AreEqual(3, UnityPhysicsWorld.EntryCount(snapshot));
        }

        [Test]
        public void ANetworkTransformOnAChildBodyIsFollowedLikeTheRootOne()
        {
            NetworkObject networkObject = TestPrefabs.Create("Followed", PrefabId);
            created.Add(networkObject.gameObject);
            var rootTransform = networkObject.gameObject.AddComponent<NetworkTransform>();
            Rigidbody limb = Limb(networkObject.transform, "Limb");
            var limbTransform = limb.gameObject.AddComponent<NetworkTransform>();
            var tail = new GameObject("Tail");
            tail.transform.SetParent(networkObject.transform, false);
            tail.AddComponent<Rigidbody2D>();
            var tailTransform = tail.AddComponent<NetworkTransform>();
            var plain = new GameObject("Plain");
            plain.transform.SetParent(networkObject.transform, false);
            var plainTransform = plain.AddComponent<NetworkTransform>();

            networkObject.CollectBehaviours();

            Assert.AreEqual(Fomoxa.Networking.TransformTarget.BodyRoot, rootTransform.Core.TransformSlot.Target);
            Assert.AreEqual(Fomoxa.Networking.TransformTarget.BodyRoot, limbTransform.Core.TransformSlot.Target);
            Assert.AreEqual(Fomoxa.Networking.TransformTarget.BodyRoot, tailTransform.Core.TransformSlot.Target);
            Assert.AreEqual(Fomoxa.Networking.TransformTarget.Source, plainTransform.Core.TransformSlot.Target);
        }

        [Test]
        public void ARigidbody2DThatIsNotSimulatedWhenTheObjectIsBoundIsNotABody()
        {
            NetworkObject runner = TestPrefabs.Create("Runner", PrefabId);
            created.Add(runner.gameObject);
            SceneManager.MoveGameObjectToScene(runner.gameObject, scene);
            runner.gameObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            runner.gameObject.AddComponent<Rigidbody2D>();
            Rigidbody2D bone = Bone2D(runner.transform, "Bone", false);
            Rigidbody2D tail = Bone2D(runner.transform, "Tail", true);
            NetworkObject ghost = TestPrefabs.Create("Ghost", PrefabId);
            created.Add(ghost.gameObject);
            SceneManager.MoveGameObjectToScene(ghost.gameObject, scene);
            ghost.gameObject.AddComponent<CircleCollider2D>().radius = 0.5f;
            ghost.gameObject.AddComponent<Rigidbody2D>().simulated = false;
            var worlds = new PhysicsWorlds();

            IReadOnlyList<PhysicsBody2D> bodies = worlds.Bodies2DOf(runner);
            bone.simulated = true;

            Assert.AreEqual(2, bodies.Count);
            Assert.AreEqual(worlds.Body2DOf(runner).Handle, bodies[0].Handle);
            Assert.AreEqual(worlds.Of2D(scene).Register(tail), bodies[1].Handle);
            Assert.AreSame(bodies, worlds.Bodies2DOf(runner));
            Assert.AreEqual(0, worlds.Bodies2DOf(ghost).Count);
            Assert.IsFalse(worlds.Body2DOf(ghost).IsValid);
        }

        [Test]
        public void ANetworkTransformOnARigidbody2DThatIsNotSimulatedFollowsItsSource()
        {
            NetworkObject runner = TestPrefabs.Create("Runner", PrefabId);
            created.Add(runner.gameObject);
            Rigidbody2D bone = Bone2D(runner.transform, "Bone", false);
            var boneTransform = bone.gameObject.AddComponent<NetworkTransform>();

            runner.CollectBehaviours();

            Assert.AreEqual(Fomoxa.Networking.TransformTarget.Source, boneTransform.Core.TransformSlot.Target);
        }

        [Test]
        public void AnObjectWithoutARigidbodyHasNoBody()
        {
            NetworkObject prefab = TestPrefabs.Create("Plain", PrefabId);
            NetworkManager server = CreateManager(prefab, false);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = UnityEngine.Object.Instantiate(prefab);
            server.ServerManager.Spawn(instance);

            Assert.IsFalse(instance.Body.IsValid);
            Assert.IsFalse(UnityEngine.Object.Instantiate(prefab).Body.IsValid);
            Assert.AreEqual(1, PhysicsSimulationOwner.Owners);
        }

        [Test]
        public void ADisabledBodyStaysStillIsNotHitDropsForcesAndKeepsItsVelocityAndItsKind()
        {
            PhysicsBody body = Body(new Vector3(0f, 0f, 5f), 1f);
            Rigidbody rigidbody = (Rigidbody)world.ObjectOf(body.Handle).GetComponent(typeof(Rigidbody));
            body.Velocity = new System.Numerics.Vector3(0f, 0f, 2f);
            world.Step(0f);
            Assert.IsTrue(body.Enabled);
            Assert.IsTrue(world.IsEnabled(Ball(BodyKind.Dynamic, false, 0f)));

            body.Enabled = false;
            world.Step(0.5f);

            Assert.IsFalse(body.Enabled);
            Assert.IsTrue(rigidbody.isKinematic);
            Assert.IsFalse(rigidbody.detectCollisions);
            Assert.IsFalse(body.IsKinematic);
            Assert.AreEqual(5f, body.Position.Z, 1e-4f);
            Assert.AreEqual(2f, body.Velocity.Z, 1e-5f);
            Assert.IsFalse(world.Raycast(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ, 100f, QueryFilter.All, out _));
            Assert.AreEqual(0, world.Overlap(BodyShape.Sphere(1f), new System.Numerics.Vector3(0f, 0f, 5f), System.Numerics.Quaternion.Identity, QueryFilter.All, new BodyHandle[4]));

            body.AddImpulse(new System.Numerics.Vector3(0f, 0f, 10f));
            body.AddForce(new System.Numerics.Vector3(0f, 0f, 10f));
            body.AddImpulseAtPoint(new System.Numerics.Vector3(0f, 10f, 0f), new System.Numerics.Vector3(1f, 0f, 5f));
            body.AddTorqueImpulse(new System.Numerics.Vector3(3f, 0f, 0f));
            body.Position = new System.Numerics.Vector3(0f, 0f, 7f);
            body.Kind = BodyKind.Kinematic;

            Assert.IsFalse(body.Enabled);
            Assert.IsTrue(body.IsKinematic);
            Assert.AreEqual(7f, body.Position.Z, 1e-5f);
            Assert.AreEqual(2f, body.Velocity.Z, 1e-5f);
            Assert.AreEqual(System.Numerics.Vector3.Zero, body.AngularVelocity);

            body.Kind = BodyKind.Dynamic;
            body.Enabled = true;
            world.Step(0.5f);

            Assert.IsTrue(body.Enabled);
            Assert.IsFalse(rigidbody.isKinematic);
            Assert.IsTrue(rigidbody.detectCollisions);
            Assert.AreEqual(8f, body.Position.Z, 1e-3f);
            Assert.AreEqual(2f, body.Velocity.Z, 1e-4f);
            AssertRay(QueryFilter.All, body.Handle, 7.5f);

            BodyHandle cube = Cube(new Vector3(0f, 3f, 0f), 0, false);
            world.SetEnabled(cube, false);
            world.SetEnabled(cube, true);

            Assert.AreEqual(BodyKind.Kinematic, world.GetKind(cube));
        }

        [Test]
        public void TheSnapshotCarriesWhetherABodyIsEnabled()
        {
            Rigidbody rigidbody = Rigid(Vector3.zero, 1f);
            var body = new PhysicsBody(world, world.Register(rigidbody));
            body.Velocity = new System.Numerics.Vector3(1f, 0f, 0f);
            PhysicsSnapshot enabled = world.CreateSnapshot();
            world.Save(enabled);
            body.Enabled = false;
            PhysicsSnapshot disabled = world.CreateSnapshot();
            world.Save(disabled);

            Assert.AreEqual(1, UnityPhysicsWorld.EntryCount(disabled));

            body.Enabled = true;
            body.State = new BodyState { Position = new System.Numerics.Vector3(3f, 0f, 0f), Rotation = System.Numerics.Quaternion.Identity };
            world.Load(disabled);

            Assert.IsFalse(body.Enabled);
            Assert.IsTrue(rigidbody.isKinematic);
            Assert.IsFalse(rigidbody.detectCollisions);
            Assert.AreEqual(0f, body.Position.X, 1e-5f);
            Assert.AreEqual(1f, body.Velocity.X, 1e-5f);

            world.Load(enabled);

            Assert.IsTrue(body.Enabled);
            Assert.IsFalse(rigidbody.isKinematic);
            Assert.IsTrue(rigidbody.detectCollisions);
            Assert.AreEqual(1f, body.Velocity.X, 1e-5f);
        }

        [Test]
        public void TwoBodiesThatIgnoreEachOtherPassThroughAndRemovingOneForgetsThePair()
        {
            Rigidbody near = Rigid(Vector3.zero, 1f);
            Rigidbody far = Rigid(new Vector3(0f, 0f, 3f), 1f);
            var first = new PhysicsBody(world, world.Register(near));
            var second = new PhysicsBody(world, world.Register(far));
            first.Velocity = new System.Numerics.Vector3(0f, 0f, 5f);
            second.Velocity = new System.Numerics.Vector3(0f, 0f, -5f);
            first.Enabled = false;

            world.SetCollisionIgnored(first.Handle, second.Handle, true);
            first.Enabled = true;
            for (int step = 0; step < 10; step++)
            {
                world.Step(0.1f);
            }

            Assert.AreEqual(5f, first.Position.Z, 1e-2f);
            Assert.AreEqual(-2f, second.Position.Z, 1e-2f);
            Assert.IsTrue(Physics.GetIgnoreCollision(near.GetComponent<Collider>(), far.GetComponent<Collider>()));

            world.RemoveBody(first.Handle);

            Assert.IsFalse(Physics.GetIgnoreCollision(near.GetComponent<Collider>(), far.GetComponent<Collider>()));
            Assert.Throws<ArgumentException>(() => world.SetCollisionIgnored(second.Handle, second.Handle, true));
            Assert.Throws<ArgumentException>(() => world.SetCollisionIgnored(second.Handle, first.Handle, true));
        }

        [Test]
        public void BoundsCoverEveryColliderAtThePoseSetAndADisabledOrEmptyBodyIsAPoint()
        {
            Rigidbody rigidbody = Rigid(Vector3.zero, 1f);
            var part = new GameObject("Trigger");
            part.transform.SetParent(rigidbody.transform, false);
            part.transform.localPosition = new Vector3(3f, 0f, 0f);
            var trigger = part.AddComponent<BoxCollider>();
            trigger.size = new Vector3(2f, 1f, 1f);
            trigger.isTrigger = true;
            var body = new PhysicsBody(world, world.Register(rigidbody));
            world.Step(0f);

            AssertBounds(world.GetBounds(body.Handle), new Vector3(-0.5f, -0.5f, -0.5f), new Vector3(4f, 0.5f, 0.5f));

            body.Position = new System.Numerics.Vector3(10f, 0f, 0f);

            AssertBounds(world.GetBounds(body.Handle), new Vector3(9.5f, -0.5f, -0.5f), new Vector3(14f, 0.5f, 0.5f));

            world.SetQueryPose(body.Handle, new System.Numerics.Vector3(20f, 0f, 0f), System.Numerics.Quaternion.Identity);

            AssertBounds(world.GetBounds(body.Handle), new Vector3(9.5f, -0.5f, -0.5f), new Vector3(14f, 0.5f, 0.5f));

            world.ClearQueryPose(body.Handle);
            body.Enabled = false;

            AssertBounds(world.GetBounds(body.Handle), new Vector3(10f, 0f, 0f), new Vector3(10f, 0f, 0f));

            var empty = new GameObject("Empty");
            created.Add(empty);
            SceneManager.MoveGameObjectToScene(empty, scene);
            empty.transform.position = new Vector3(-4f, 2f, 1f);
            var bare = empty.AddComponent<Rigidbody>();
            bare.position = new Vector3(-4f, 2f, 1f);

            AssertBounds(world.GetBounds(world.Register(bare)), new Vector3(-4f, 2f, 1f), new Vector3(-4f, 2f, 1f));
        }

        [Test]
        public void AMovedObjectKeepsItsDisabledBodyAndItsVelocity()
        {
            NetworkObject networkObject = TestPrefabs.Create("Moved", PrefabId);
            created.Add(networkObject.gameObject);
            SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
            networkObject.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            var rigidbody = networkObject.gameObject.AddComponent<Rigidbody>();
            rigidbody.useGravity = false;
            var worlds = new PhysicsWorlds();
            PhysicsBody body = worlds.BodiesOf(networkObject)[0];
            body.Velocity = new System.Numerics.Vector3(3f, 0f, 0f);
            body.Enabled = false;
            Scene other = EditorSceneManager.NewPreviewScene();
            try
            {
                SceneManager.MoveGameObjectToScene(networkObject.gameObject, other);
                worlds.MoveBodies(networkObject);

                Assert.AreEqual(1, worlds.BodiesOf(networkObject).Count);
                PhysicsBody moved = worlds.BodiesOf(networkObject)[0];
                Assert.IsFalse(moved.Enabled);
                Assert.IsFalse(moved.IsKinematic);
                Assert.IsFalse(rigidbody.detectCollisions);
                Assert.IsFalse(worlds.Of(scene).Contains(body.Handle));

                moved.Enabled = true;

                Assert.IsFalse(rigidbody.isKinematic);
                Assert.IsTrue(rigidbody.detectCollisions);
                Assert.AreEqual(3f, moved.Velocity.X, 1e-5f);
            }
            finally
            {
                SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
                EditorSceneManager.ClosePreviewScene(other);
            }
        }

        [Test]
        public void AProxyOfADisabledBodyKeepsItDisabledAndGivesBackItsKind()
        {
            NetworkObject networkObject = TestPrefabs.Create("DisabledProxy", PrefabId);
            created.Add(networkObject.gameObject);
            SceneManager.MoveGameObjectToScene(networkObject.gameObject, scene);
            networkObject.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            var rigidbody = networkObject.gameObject.AddComponent<Rigidbody>();
            rigidbody.useGravity = false;
            var worlds = new PhysicsWorlds();
            PhysicsBody body = worlds.BodiesOf(networkObject)[0];

            worlds.PlaceProxy(networkObject);
            body.Enabled = false;
            worlds.EndProxy(networkObject);

            Assert.IsFalse(body.Enabled);
            Assert.IsFalse(body.IsKinematic);
            Assert.IsTrue(rigidbody.isKinematic);
            Assert.IsFalse(rigidbody.detectCollisions);

            worlds.PlaceProxy(networkObject);
            body.Enabled = true;

            Assert.IsTrue(rigidbody.isKinematic);
            Assert.IsTrue(rigidbody.detectCollisions);

            worlds.EndProxy(networkObject);

            Assert.IsFalse(rigidbody.isKinematic);
        }

        [Test]
        public void AChildWithADisabledDynamicBodyIsStillRefusedAParent()
        {
            NetworkObject prefab = TestPrefabs.Create("Child", PrefabId);
            prefab.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            prefab.gameObject.AddComponent<Rigidbody>().useGravity = false;
            NetworkManager server = CreateManager(prefab, false);
            server.ServerManager.StartConnection(1);
            NetworkObject parent = UnityEngine.Object.Instantiate(prefab);
            NetworkObject child = UnityEngine.Object.Instantiate(prefab);
            server.ServerManager.Spawn(parent);
            server.ServerManager.Spawn(child);
            PhysicsBody body = child.Body.Core;

            body.Enabled = false;

            Assert.IsTrue(child.GetComponent<Rigidbody>().isKinematic);
            Assert.Throws<InvalidOperationException>(() => server.ServerManager.SetParent(child, parent));

            body.Kind = BodyKind.Kinematic;

            Assert.IsTrue(server.ServerManager.SetParent(child, parent));
        }

        [Test]
        public void AReusedPooledInstanceHasItsBodyEnabledAndNoIgnoredPairs()
        {
            NetworkObject prefab = TestPrefabs.CreatePooled("PooledBody", PrefabId, 0);
            prefab.gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            prefab.gameObject.AddComponent<Rigidbody>().useGravity = false;
            NetworkManager server = CreateManager(prefab, false);
            server.ServerManager.StartConnection(1);
            NetworkObject instance = server.Prefabs.Take(prefab, Vector3.zero, Quaternion.identity);
            NetworkObject other = server.Prefabs.Take(prefab, new Vector3(3f, 0f, 0f), Quaternion.identity);
            server.ServerManager.Spawn(instance);
            server.ServerManager.Spawn(other);
            PhysicsBody body = instance.Body.Core;
            var worlds = ((RigidbodyPhysics)instance.PhysicsWorlds).Worlds;
            UnityPhysicsWorld world = worlds.Of(instance.gameObject.scene);
            world.SetCollisionIgnored(body.Handle, other.Body.Core.Handle, true);
            body.Velocity = new System.Numerics.Vector3(4f, 0f, 0f);
            body.Enabled = false;
            var rigidbody = instance.GetComponent<Rigidbody>();
            var collider = instance.GetComponent<Collider>();

            server.ServerManager.Despawn(instance);

            Assert.IsFalse(rigidbody.isKinematic);
            Assert.IsTrue(rigidbody.detectCollisions);
            Assert.IsFalse(world.Contains(body.Handle));
            Assert.IsFalse(Physics.GetIgnoreCollision(collider, other.GetComponent<Collider>()));

            NetworkObject reused = server.Prefabs.Take(prefab, new Vector3(0f, 5f, 0f), Quaternion.identity);
            server.ServerManager.Spawn(reused);

            Assert.AreSame(instance, reused);
            Assert.IsTrue(reused.Body.Core.Enabled);
            Assert.AreEqual(Vector3.zero, rigidbody.linearVelocity);
        }

        private PhysicsBody Body(Vector3 position, float mass)
        {
            Rigidbody rigidbody = Rigid(position, mass);
            return new PhysicsBody(world, world.Register(rigidbody));
        }

        private BodyHandle Ball(BodyKind kind, bool continuous, float x)
        {
            var collider = new ColliderDesc(BodyShape.Sphere(0.5f), System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, ColliderMaterial.Default, 0, false);
            var motion = new Fomoxa.Networking.Simulation.BodyMotion(BodyLocks.None, false, 0f, 0f, continuous);
            return world.CreateBody(new BodyDesc(kind, new[] { collider }, new System.Numerics.Vector3(x, 50f, 0f), System.Numerics.Quaternion.Identity, 2f, motion));
        }

        private BodyHandle Cube(Vector3 position, int layer, bool trigger) =>
            world.CreateBody(new BodyDesc(BodyKind.Kinematic, new[] { CubeCollider(layer, trigger) }, position.ToNumerics(), System.Numerics.Quaternion.Identity, 1f));

        private static ColliderDesc CubeCollider(int layer, bool trigger) =>
            new ColliderDesc(BodyShape.Box(new System.Numerics.Vector3(0.5f, 0.5f, 0.5f)), System.Numerics.Vector3.Zero, System.Numerics.Quaternion.Identity, ColliderMaterial.Default, layer, trigger);

        private void AssertRay(in QueryFilter filter, BodyHandle body, float distance)
        {
            Assert.IsTrue(world.Raycast(System.Numerics.Vector3.Zero, System.Numerics.Vector3.UnitZ, 100f, filter, out RayHit hit));
            Assert.AreEqual(body, hit.Body);
            Assert.AreEqual(distance, hit.Distance, 1e-2f);
        }

        private static void AssertBounds(BoundingBox bounds, Vector3 min, Vector3 max)
        {
            Assert.AreEqual(min.x, bounds.Min.X, 0.02f);
            Assert.AreEqual(min.y, bounds.Min.Y, 0.02f);
            Assert.AreEqual(min.z, bounds.Min.Z, 0.02f);
            Assert.AreEqual(max.x, bounds.Max.X, 0.02f);
            Assert.AreEqual(max.y, bounds.Max.Y, 0.02f);
            Assert.AreEqual(max.z, bounds.Max.Z, 0.02f);
        }

        private Rigidbody Rigid(Vector3 position, float mass) => RigidIn(scene, position, mass);

        private static Rigidbody2D Bone2D(Transform parent, string name, bool simulated)
        {
            var bone = new GameObject(name);
            bone.transform.SetParent(parent, false);
            bone.AddComponent<CircleCollider2D>().radius = 0.25f;
            var rigidbody = bone.AddComponent<Rigidbody2D>();
            rigidbody.simulated = simulated;
            return rigidbody;
        }

        private static Rigidbody Limb(Transform parent, string name)
        {
            var limb = new GameObject(name);
            limb.transform.SetParent(parent, false);
            limb.AddComponent<SphereCollider>().radius = 0.25f;
            return limb.AddComponent<Rigidbody>();
        }

        private Rigidbody RigidIn(Scene target, Vector3 position, float mass = 1f)
        {
            var gameObject = new GameObject("Body");
            created.Add(gameObject);
            SceneManager.MoveGameObjectToScene(gameObject, target);
            gameObject.transform.position = position;
            gameObject.AddComponent<SphereCollider>().radius = 0.5f;
            var rigidbody = gameObject.AddComponent<Rigidbody>();
            rigidbody.useGravity = false;
            rigidbody.mass = mass;
            rigidbody.position = position;
            return rigidbody;
        }

        private NetworkManager CreateManager(NetworkObject prefab, bool simulate)
        {
            var transport = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(transport.gameObject);
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.FindProperty("physics").objectReferenceValue = TestPhysics.Rigidbody(manager.gameObject, simulate);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(prefab);
            created.Add(manager.gameObject);
            managers.Add(manager);
            return manager;
        }

        private void RunFrames(int count)
        {
            var now = TimeSpan.FromSeconds(1);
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
