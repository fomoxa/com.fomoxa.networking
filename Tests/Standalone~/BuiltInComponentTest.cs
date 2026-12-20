using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Simulation;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class BuiltInComponentTest
    {
        private const uint MoverPrefabId = 0x0000_0701;
        private const uint MoverFingerprint = 0x0000_F701;
        private const uint DancerPrefabId = 0x0000_0702;
        private const uint DancerFingerprint = 0x0000_F702;
        private const uint SensorPrefabId = 0x0000_0703;
        private const uint SensorFingerprint = 0x0000_F703;
        private const uint CratePrefabId = 0x0000_0704;
        private const uint CrateFingerprint = 0x0000_F704;
        private const uint GatePrefabId = 0x0000_0705;
        private const uint GatePrefabFingerprint = 0x0000_F705;
        private const uint YardSceneId = 0x00B1_7A2D;
        private const ulong GateId = ((ulong)YardSceneId << 32) | 5;
        private const uint GateFingerprint = 0x0000_D105;
        private const double FrameSeconds = 1.0 / 30;

        private FomoxaRegistry registry;
        private StandaloneBackendTest.MemorySceneFiles files;
        private StandaloneBackendTest.LoopbackFactory loopback;
        private TimeSpan now;
        private NetworkManager manager;
        private NetworkRuntime client;
        private StandalonePrefabs clientPrefabs;
        private List<Exception> logged;

        [SetUp]
        public void SetUp()
        {
            registry = TestObjects.Registry();
            files = new StandaloneBackendTest.MemorySceneFiles();
            loopback = new StandaloneBackendTest.LoopbackFactory();
            logged = new List<Exception>();
            clientPrefabs = new StandalonePrefabs();
            client = null;
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
        }

        [Test]
        public void ANetworkTransformSendsThePoseOfItsObjectAndTakesItsSettingsFromTheConstructor()
        {
            CreateServer();
            manager.Prefabs.Register(MoverPrefabId, MoverFingerprint, () => new NetworkBehaviour[] { new NetworkTransform() });
            var follower = new PoseFollower();
            clientPrefabs.Register(MoverPrefabId, MoverFingerprint, () => new StandaloneEntity(MoverPrefabId, new EntityBehaviour[] { follower }));
            Connect();

            NetworkObject mover = manager.Prefabs.Take(MoverPrefabId, Vector3.Zero, Quaternion.Identity);
            var transform = mover.GetBehaviour<NetworkTransform>();
            Assert.IsTrue(transform.SyncPosition);
            Assert.IsTrue(transform.SyncRotation);
            Assert.IsFalse(transform.SyncScale);
            Assert.IsFalse(transform.OwnerAuthority);
            Assert.AreEqual(TransformTarget.EntityPose, transform.Core.TransformSlot.Target);
            manager.ServerManager.Spawn(mover);
            Run(5);
            mover.Position = new Vector3(3, 0, 0);
            Run(10);

            Assert.AreEqual(new Vector3(3, 0, 0), follower.Received.Last().LocalPosition);

            var configured = new NetworkTransform(syncPosition: false, syncRotation: false, syncScale: true, ownerAuthority: true);
            Assert.IsFalse(configured.SyncPosition);
            Assert.IsFalse(configured.SyncRotation);
            Assert.IsTrue(configured.SyncScale);
            Assert.IsTrue(configured.OwnerAuthority);
            configured.OwnerAuthority = false;
            Assert.IsFalse(configured.OwnerAuthority);
            configured.Teleport();
        }

        [Test]
        public void ANetworkAnimatorSendsItsParameterStoreUnderTheFomoxaLayoutWithZeroLayerStates()
        {
            CreateServer();
            var layout = new AnimatorLayout { LayerCount = 2 };
            layout.AddFloat("Speed");
            layout.AddInteger("Count");
            layout.AddBool("Running");
            layout.AddTrigger("Jump");
            manager.Prefabs.Register(DancerPrefabId, DancerFingerprint, () => new NetworkBehaviour[] { new NetworkAnimator(layout, 0.5f) });
            var watcher = new AnimatorWatcher();
            clientPrefabs.Register(DancerPrefabId, DancerFingerprint, () => new StandaloneEntity(DancerPrefabId, new EntityBehaviour[] { watcher }));
            Connect();

            NetworkObject dancer = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            var animator = dancer.GetBehaviour<NetworkAnimator>();
            manager.ServerManager.Spawn(dancer);
            animator.SetFloat("Speed", 1.2f);
            animator.SetInteger("Count", 7);
            animator.SetBool("Running", true);
            animator.SetTrigger("Jump");
            animator.SetTrigger("Jump");
            animator.ResetTrigger("Jump");
            animator.SetLayerWeight(1, 0.25f);
            animator.SetLayerWeight(0, 0.75f);
            animator.Speed = 2f;
            Run(10);

            AnimatorState received = watcher.State;
            Assert.AreEqual(Fnv1a.Of("Speed:1;Count:2;Running:3;Jump:4;2"), received.Layout);
            Assert.AreEqual(2f, received.Speed);
            CollectionAssert.AreEqual(new[] { 1f }, received.Floats);
            CollectionAssert.AreEqual(new[] { 7 }, received.Ints);
            CollectionAssert.AreEqual(new[] { true }, received.Bools);
            CollectionAssert.AreEqual(new byte[] { 2 }, received.Triggers);
            CollectionAssert.AreEqual(new[] { 0.25f }, received.LayerWeights);
            CollectionAssert.AreEqual(new[] { 0, 0 }, received.LayerStates);
            Assert.AreEqual(1.2f, animator.GetFloat("Speed"));
            Assert.AreEqual(7, animator.GetInteger("Count"));
            Assert.IsTrue(animator.GetBool("Running"));
            Assert.AreEqual(0.5f, animator.FloatStep);
            Assert.IsFalse(animator.OwnerAuthority);
        }

        [Test]
        public void AnimatorParametersAreCheckedByNameAndKind()
        {
            var layout = new AnimatorLayout();
            layout.AddFloat("Speed");
            layout.AddTrigger("Jump");
            var animator = new NetworkAnimator(layout, ownerAuthority: true);

            Assert.IsTrue(animator.OwnerAuthority);
            Assert.AreEqual(0.01f, animator.FloatStep);
            Assert.AreEqual(1f, animator.Speed);
            Assert.Throws<ArgumentException>(() => animator.SetFloat("Missing", 1f));
            Assert.Throws<ArgumentException>(() => animator.SetBool("Speed", true));
            Assert.Throws<ArgumentException>(() => animator.ResetTrigger("Speed"));
            Assert.Throws<ArgumentException>(() => animator.GetInteger("Jump"));
            Assert.Throws<ArgumentNullException>(() => animator.SetTrigger(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => animator.SetLayerWeight(1, 1f));
            Assert.Throws<ArgumentException>(() => layout.AddBool("Speed"));
            Assert.Throws<ArgumentException>(() => layout.AddInteger(""));
            Assert.Throws<ArgumentOutOfRangeException>(() => layout.LayerCount = 0);
            Assert.Throws<ArgumentNullException>(() => new NetworkAnimator(null));
        }

        [Test]
        public void ATimelineRunsItsStatesPerTickOnTheServerAndSendsTheirHashesAndStarts()
        {
            CreateServer();
            AnimatorTimeline timeline = FighterTimeline();
            var layout = new AnimatorLayout { LayerCount = 3 };
            manager.Prefabs.Register(DancerPrefabId, DancerFingerprint, () => new NetworkBehaviour[] { new NetworkAnimator(layout), new TimelineListener(timeline) });
            var watcher = new AnimatorWatcher();
            clientPrefabs.Register(DancerPrefabId, DancerFingerprint, () => new StandaloneEntity(DancerPrefabId, new EntityBehaviour[] { watcher, new Placeholder() }));
            Connect();

            NetworkObject fighter = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            var animator = fighter.GetBehaviour<NetworkAnimator>();
            var listener = fighter.GetBehaviour<TimelineListener>();
            manager.ServerManager.Spawn(fighter);
            Assert.AreSame(timeline, animator.Timeline);
            Assert.IsNull(animator.GetCurrentState());
            Run(10);

            animator.Play("Base Layer.Attack");
            animator.Play("Upper.Wave");
            uint playedAt = manager.TimeManager.Tick;
            Run(30);

            double step = (float)manager.TimeManager.TickDelta;
            Assert.AreEqual(new[] { "Swing@1", "Hit@" + TicksUntil(0.25, step), "End@" + TicksUntil(0.5, step) }, listener.Fired(0, playedAt));
            int waves = listener.Fired(1, playedAt).Length;
            Assert.AreEqual(WavesWithin(manager.TimeManager.Tick - playedAt, step, 0.2), waves);
            Assert.AreEqual("Base Layer.Attack", animator.GetCurrentState());
            Assert.AreEqual("Upper.Wave", animator.GetCurrentState(1));
            Assert.IsNull(animator.GetCurrentState(2));
            Assert.IsTrue(animator.IsFinished());
            Assert.IsFalse(animator.IsFinished(1));
            Assert.AreEqual(1f, animator.GetNormalizedTime());
            Assert.That(animator.GetNormalizedTime(1), Is.GreaterThanOrEqualTo(0f).And.LessThan(1f));
            CollectionAssert.AreEqual(new[] { unchecked((int)Fnv1a.Of("Base Layer.Attack")), unchecked((int)Fnv1a.Of("Upper.Wave")), 0 }, watcher.State.LayerStates);
            CollectionAssert.AreEqual(new byte[] { 1, 1, 0 }, watcher.State.LayerStarts);

            listener.Clear();
            animator.Play("Base Layer.Attack");
            playedAt = manager.TimeManager.Tick;
            Run(1);

            Assert.AreEqual(new[] { "Swing@1" }, listener.Fired(0, playedAt));
            Assert.IsFalse(animator.IsFinished());
            CollectionAssert.AreEqual(new byte[] { 2, 1, 0 }, watcher.State.LayerStarts);
        }

        [Test]
        public void AnEventThatRestartsItsStateEndsTheOldRunWithinTheTick()
        {
            CreateServer();
            AnimatorTimeline timeline = FighterTimeline();
            manager.Prefabs.Register(DancerPrefabId, DancerFingerprint, () => new NetworkBehaviour[] { new NetworkAnimator(new AnimatorLayout { LayerCount = 2 }), new Restarter(timeline) });
            Connect();
            NetworkObject fighter = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            var animator = fighter.GetBehaviour<NetworkAnimator>();
            var restarter = fighter.GetBehaviour<Restarter>();
            manager.ServerManager.Spawn(fighter);
            animator.Speed = 30f;

            animator.Play("Base Layer.Attack");
            Run(1);
            CollectionAssert.AreEqual(new[] { "Swing", "Hit" }, restarter.Fired);
            Assert.AreEqual(0f, animator.GetNormalizedTime());
            Run(1);
            CollectionAssert.AreEqual(new[] { "Swing", "Hit", "Swing", "Hit", "End" }, restarter.Fired);
            Assert.IsTrue(animator.IsFinished());

            restarter.Fired.Clear();
            animator.Play("Upper.Wave");
            Run(1);
            CollectionAssert.AreEqual(new[] { "Wave" }, restarter.Fired);
            Assert.AreEqual(0f, animator.GetNormalizedTime(1));
        }

        [Test]
        public void TimelineTimeFollowsTheAnimatorSpeedAndStopsAtZero()
        {
            CreateServer();
            AnimatorTimeline timeline = FighterTimeline();
            manager.Prefabs.Register(DancerPrefabId, DancerFingerprint, () => new NetworkBehaviour[] { new NetworkAnimator(new AnimatorLayout { LayerCount = 2 }), new TimelineListener(timeline) });
            Connect();
            NetworkObject fighter = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            var animator = fighter.GetBehaviour<NetworkAnimator>();
            manager.ServerManager.Spawn(fighter);

            animator.Speed = 0f;
            animator.Play("Base Layer.Idle");
            Run(10);
            Assert.AreEqual(0f, animator.GetNormalizedTime());

            animator.Speed = 2f;
            uint from = manager.TimeManager.Tick;
            Run(3);
            double step = (float)manager.TimeManager.TickDelta;
            double expected = ((manager.TimeManager.Tick - from) * step * 2.0) % 1.0;
            Assert.AreEqual(expected, animator.GetNormalizedTime(), 1e-5);
        }

        [Test]
        public void TimelineCallsAreCheckedAndExcludeOwnerAuthority()
        {
            AnimatorTimeline timeline = FighterTimeline();
            var singleLayer = new NetworkAnimator(new AnimatorLayout());
            Assert.Throws<InvalidOperationException>(() => singleLayer.Timeline = timeline);
            Assert.IsNull(singleLayer.Timeline);
            var animator = new NetworkAnimator(new AnimatorLayout { LayerCount = 2 });
            Assert.Throws<InvalidOperationException>(() => animator.Play("Base Layer.Idle"));
            animator.Timeline = timeline;
            Assert.Throws<InvalidOperationException>(() => animator.Play("Base Layer.Idle"));
            Assert.Throws<ArgumentException>(() => animator.Play("Base Layer.Missing"));
            Assert.Throws<ArgumentNullException>(() => animator.Play(null));
            Assert.Throws<InvalidOperationException>(() => animator.OwnerAuthority = true);
            Assert.IsFalse(animator.OwnerAuthority);
            animator.Timeline = null;
            animator.OwnerAuthority = true;
            Assert.Throws<InvalidOperationException>(() => animator.Timeline = timeline);
            Assert.IsNull(animator.Timeline);
            Assert.AreEqual(0f, animator.GetNormalizedTime(5));
            Assert.IsFalse(animator.IsFinished(-1));
        }

        [Test]
        public void TheTimelineCannotChangeWhilePlayingAndResetsWhenThePooledObjectReturns()
        {
            CreateServer();
            AnimatorTimeline timeline = FighterTimeline();
            manager.Prefabs.Register(DancerPrefabId, DancerFingerprint, () => new NetworkBehaviour[] { new NetworkAnimator(new AnimatorLayout { LayerCount = 2 }), new TimelineListener(timeline) }, new PrefabOptions { Pooled = true });
            Connect();
            NetworkObject fighter = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            var animator = fighter.GetBehaviour<NetworkAnimator>();
            var listener = fighter.GetBehaviour<TimelineListener>();
            manager.ServerManager.Spawn(fighter);
            animator.Play("Base Layer.Idle");
            Assert.Throws<InvalidOperationException>(() => animator.Timeline = FighterTimeline());
            manager.ServerManager.Despawn(fighter);
            listener.Clear();
            Run(5);
            Assert.IsEmpty(listener.Fired(0, 0));

            NetworkObject reused = manager.Prefabs.Take(DancerPrefabId, Vector3.Zero, Quaternion.Identity);
            Assert.AreSame(fighter, reused);
            Assert.IsNull(animator.GetCurrentState());
            manager.ServerManager.Spawn(reused);
            animator.Play("Base Layer.Attack");
            uint playedAt = manager.TimeManager.Tick;
            Run(1);
            Assert.AreEqual(new[] { "Swing@1" }, listener.Fired(0, playedAt));
        }

        [Test]
        public void ContactComponentsReportWhatTouchesTheirColliderKindOnTheRootBody()
        {
            var physics = new StandalonePhysicsTest.FakePhysicsScenes();
            CreateServer(physics);
            manager.Prefabs.Register(SensorPrefabId, SensorFingerprint, () => new NetworkBehaviour[] { new NetworkTrigger2D(), new NetworkCollision2D() }, new PrefabOptions { Bodies = new PrefabBodies(Body(true, false)) });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Bodies = new PrefabBodies(Body(false)) });
            manager.ServerManager.StartConnection(7777);
            NetworkObject sensor = manager.Prefabs.Take(SensorPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.UnitX, Quaternion.Identity);
            manager.ServerManager.Spawn(sensor);
            manager.ServerManager.Spawn(crate);
            var trigger = sensor.GetBehaviour<NetworkTrigger2D>();
            var collision = sensor.GetBehaviour<NetworkCollision2D>();
            var events = new List<string>();
            trigger.OnContactEnter += contact => events.Add($"trigger enter {Describe(contact, crate)}");
            trigger.OnContactExit += contact => events.Add($"trigger exit {Describe(contact, crate)}");
            collision.OnContactEnter += contact => events.Add($"collision enter {Describe(contact, crate)}");
            collision.OnContactExit += contact => events.Add($"collision exit {Describe(contact, crate)}");
            BodyHandle own = sensor.PhysicsBody2D.Handle;

            physics.Touching[(physics.World2D, own, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            physics.Touching[(physics.World2D, own, 1)] = new List<BodyHandle> { default, default };
            Run(2);

            CollectionAssert.AreEquivalent(new[] { "trigger enter crate", "collision enter static" }, events);
            var points = new List<ContactPointInfo2D> { default };
            Assert.AreEqual(0, collision.GetContactPoints(new NetworkContact(default, null), points));
            Assert.IsEmpty(points);
            Assert.Throws<ArgumentNullException>(() => collision.GetContactPoints(default, null));

            events.Clear();
            physics.Touching.Clear();
            Run(2);
            CollectionAssert.AreEquivalent(new[] { "trigger exit crate", "collision exit static" }, events);

            events.Clear();
            physics.Touching[(physics.World2D, own, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            manager.ServerManager.Despawn(sensor);
            Run(2);
            Assert.IsEmpty(events);
        }

        [Test]
        public void AContactComponentOnASceneObjectWatchesTheBodyOfItsSite()
        {
            var physics = new StandalonePhysicsTest.FakePhysicsScenes();
            var gate = new SceneFileObject
            {
                SceneObjectId = GateId,
                Fingerprint = GateFingerprint,
                Pose = new SceneFilePose { RotationW = 1, ScaleX = 1, ScaleY = 1, ScaleZ = 1 },
                Body2D = SceneFileGeometry.ToFile(Body(false)),
            };
            gate.ChildBodies2D.Add(new SceneFileChildBody2D { PositionY = 1f, Body = SceneFileGeometry.ToFile(Body(true)) });
            gate.BehaviourTypes.Add(typeof(NetworkTrigger2D).FullName);
            gate.BehaviourTypes.Add(typeof(NetworkTransform).FullName);
            gate.BehaviourBodies.Add(-1);
            gate.BehaviourBodies.Add(-1);
            gate.BehaviourBodies2D.Add(0);
            gate.BehaviourBodies2D.Add(0);
            files.Add(YardSceneId, gate);
            CreateServer(physics, YardSceneId);
            manager.Prefabs.RegisterSceneBehaviour(() => new NetworkTrigger2D());
            manager.Prefabs.RegisterSceneBehaviour(() => new NetworkTransform());
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Bodies = new PrefabBodies(Body(false)) });
            manager.ServerManager.StartConnection(7777);
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.UnitX, Quaternion.Identity);
            manager.ServerManager.Spawn(crate);
            var spawned = (NetworkObject)manager.ServerManager.Spawned.Values.First(entity => entity is NetworkObject networkObject && networkObject.SceneObjectId == GateId);
            var entered = new List<NetworkContact>();
            spawned.GetBehaviour<NetworkTrigger2D>().OnContactEnter += entered.Add;

            physics.Touching[(physics.World2D, spawned.PhysicsBody2D.Handle, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            Run(2);
            Assert.IsEmpty(entered);

            physics.Touching[(physics.World2D, spawned.PhysicsBodies2D[1].Handle, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            Run(2);
            Assert.AreEqual(1, entered.Count);
            Assert.AreSame(crate, entered[0].Object);
            Assert.AreEqual(TransformTarget.BodyRoot, spawned.GetBehaviour<NetworkTransform>().Core.TransformSlot.Target);
        }

        [Test]
        public void APrefabGetsItsChildBodiesAndABehaviourPlacedOnOneWatchesIt()
        {
            var physics = new StandalonePhysicsTest.FakePhysicsScenes();
            CreateServer(physics);
            BodyDesc2D leaf = Body(true);
            var bodies = new PrefabBodies(
                Body(false),
                childBodies2D: new[] { new BodyDesc2D(leaf.Kind, leaf.Colliders, new Vector2(0f, 1f), 0.5f, leaf.Mass) },
                childBodies: new[] { new BodyDesc(BodyKind.Kinematic, BodyShape.Sphere(0.5f), new Vector3(2f, 0f, 0f), Quaternion.Identity, 1f) });
            manager.Prefabs.Register(
                GatePrefabId,
                GatePrefabFingerprint,
                () => new NetworkBehaviour[] { new NetworkTrigger2D().OnBody(ChildBody.Of2D(0)), new NetworkTransform(syncScale: false).OnBody(ChildBody.Of(0)) },
                new PrefabOptions { Bodies = bodies });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { Bodies = new PrefabBodies(Body(false)) });
            manager.ServerManager.StartConnection(7777);
            Quaternion quarterTurn = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f);
            NetworkObject gate = manager.Prefabs.Take(GatePrefabId, new Vector3(3f, 0f, 0f), quarterTurn);
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.UnitX, Quaternion.Identity);
            manager.ServerManager.Spawn(gate);
            manager.ServerManager.Spawn(crate);

            Assert.AreEqual(2, gate.PhysicsBodies2D.Count);
            Assert.AreEqual(1, gate.PhysicsBodies.Count);
            Assert.AreEqual(2f, gate.PhysicsBodies2D[1].Position.X, 1e-5f);
            Assert.AreEqual(0f, gate.PhysicsBodies2D[1].Position.Y, 1e-5f);
            Assert.AreEqual((MathF.PI / 2f) + 0.5f, gate.PhysicsBodies2D[1].Rotation, 1e-5f);
            Assert.AreEqual(3f, gate.PhysicsBodies[0].Position.X, 1e-5f);
            Assert.AreEqual(2f, gate.PhysicsBodies[0].Position.Y, 1e-5f);
            Assert.AreEqual(1, physics.Attached.Count(entry => entry.Entity == gate));
            Assert.AreEqual(new Vector3(3f, 0f, 0f), physics.Attached.First(entry => entry.Entity == gate).Position);
            Assert.AreEqual(TransformTarget.BodyRoot, gate.GetBehaviour<NetworkTransform>().Core.TransformSlot.Target);

            var entered = new List<NetworkContact>();
            gate.GetBehaviour<NetworkTrigger2D>().OnContactEnter += entered.Add;
            physics.Touching[(physics.World2D, gate.PhysicsBody2D.Handle, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            Run(2);
            Assert.IsEmpty(entered);

            physics.Touching[(physics.World2D, gate.PhysicsBodies2D[1].Handle, 0)] = new List<BodyHandle> { crate.PhysicsBody2D.Handle };
            Run(2);
            Assert.AreEqual(1, entered.Count);
            Assert.AreSame(crate, entered[0].Object);
        }

        [Test]
        public void ABehaviourIsPlacedOnlyBeforeItBelongsToAnObjectAndOnlyOnAChildBodyOfItsPrefab()
        {
            CreateServer();
            manager.Prefabs.Register(GatePrefabId, GatePrefabFingerprint, () => new NetworkBehaviour[] { new NetworkTrigger2D(), new NetworkTransform(syncScale: false).OnBody(ChildBody.Of2D(1)) }, new PrefabOptions { Bodies = new PrefabBodies(Body(false), childBodies2D: new[] { Body(true) }) });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[] { new NetworkTrigger2D() });

            InvalidOperationException missing = Assert.Throws<InvalidOperationException>(() => manager.Prefabs.Take(GatePrefabId, Vector3.Zero, Quaternion.Identity));
            StringAssert.Contains("behaviour 1 of prefab 0x00000705", missing.Message);
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);
            Assert.Throws<InvalidOperationException>(() => crate.Behaviours[0].OnBody(ChildBody.Of2D(0)));
            Assert.Throws<ArgumentNullException>(() => BehaviourPlacement.OnBody<NetworkTransform>(null, ChildBody.Of(0)));
        }

        [Test]
        public void ObserverRangeGivesTheRadiusThatDistanceObserverRuleUsesForItsObject()
        {
            CreateServer();
            manager.Prefabs.Register(MoverPrefabId, MoverFingerprint, () => new NetworkBehaviour[] { new ObserverRange(5f) });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[0]);
            var rule = new ExposedDistanceRule(50f);

            NetworkObject near = manager.Prefabs.Take(MoverPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject plain = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);

            Assert.AreEqual(5f, rule.RadiusFor(near));
            Assert.AreEqual(50f, rule.RadiusFor(plain));
            near.GetBehaviour<ObserverRange>().Radius = -3f;
            Assert.AreEqual(0f, rule.RadiusFor(near));
            Assert.AreEqual(50f, new ObserverRange().Radius);
        }

        [Test]
        public void ANetworkMessageBehaviourHandlesServerMessagesWhileItHasAManager()
        {
            CreateServer();
            Connect();
            var chat = new Chat();
            int handlers = manager.ServerManager.Dispatcher.HandlerCount;
            var heardOnClient = new List<short>();
            client.ClientManager.Dispatcher.Register(I16ValueNetAdapter.Instance, (ulong peerId, I16Value value) => heardOnClient.Add(value.Value));

            Assert.Throws<InvalidOperationException>(() => chat.ToAll(1));
            chat.NetworkManager = manager;
            Assert.AreEqual(handlers + 1, manager.ServerManager.Dispatcher.HandlerCount);
            client.ClientManager.Send(I16ValueNetAdapter.Instance.MessageId, I16ValueNetAdapter.Instance.Encode(new I16Value { Value = 5 }).Span);
            Run(3);
            Assert.AreEqual(1, chat.ToAll(9));
            Run(3);

            CollectionAssert.AreEqual(new short[] { 5 }, chat.Heard);
            CollectionAssert.AreEqual(new short[] { 9 }, heardOnClient);
            Assert.AreEqual(SendResult.NotConnected, chat.ToServer(2));
            chat.NetworkManager = null;
            Assert.AreEqual(handlers, manager.ServerManager.Dispatcher.HandlerCount);
            Assert.IsNull(chat.NetworkManager);
        }

        [Test]
        public void ANetworkAuthenticatorIsAttachedThroughTheServerManager()
        {
            CreateServer();
            var gate = new Gate();

            manager.ServerManager.Authenticator = gate;

            Assert.AreSame(gate, manager.ServerManager.Authenticator);
            Assert.AreEqual(1, gate.Registrations);
        }

        private static BodyDesc2D Body(params bool[] triggers)
        {
            var colliders = new ColliderDesc2D[triggers.Length];
            for (int index = 0; index < triggers.Length; index++)
            {
                colliders[index] = new ColliderDesc2D(BodyShape2D.Circle(0.5f), Vector2.Zero, 0f, ColliderMaterial.Default, 0, triggers[index]);
            }

            return new BodyDesc2D(BodyKind.Kinematic, colliders, Vector2.Zero, 0f, 1f);
        }

        private static string Describe(NetworkContact contact, NetworkObject crate) =>
            contact.Object == crate && contact.Body.Equals(crate.PhysicsBody2D.Handle) ? "crate" : contact.Object == null && !contact.Body.IsValid ? "static" : "other";

        private void CreateServer(IPhysicsScenes physics = null, params uint[] bootScenes)
        {
            manager = new NetworkManager(registry, new NetworkSettings { PhysicsBackend = physics != null ? physics.Backend : PhysicsBackend.Rigidbody }, loopback, files, () => now, new NetworkLog(logged.Add, _ => { }), physics, bootScenes);
        }

        private void Connect()
        {
            client = StandaloneRuntime.Create(registry, new NetworkSettings(), loopback, clientPrefabs, new StandaloneBehaviours(), files, () => now, new NetworkLog(logged.Add, _ => { }));
            manager.ServerManager.StartConnection(7777);
            client.ClientManager.StartConnection("127.0.0.1", 7777);
            Run(10);
        }

        private void Run(int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                now += TimeSpan.FromSeconds(FrameSeconds);
                manager.Runtime.BeginFrame(now, FrameSeconds);
                client?.BeginFrame(now, FrameSeconds);
                manager.Runtime.EndFrame();
                client?.EndFrame();
            }
        }

        private sealed class PoseFollower : EntityBehaviour, ITransformReceiver
        {
            public PoseFollower()
            {
                SyncTransform(new TransformSync(new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f)), this);
            }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public void ResetReceive()
            {
            }

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }

        private static AnimatorTimeline FighterTimeline()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base Layer.Idle", 1f, loop: true);
            timeline.AddState("Base Layer.Attack", 0.5f, loop: false, fade: 0.1f);
            timeline.AddEvent("Base Layer.Attack", 1f, "End");
            timeline.AddEvent("Base Layer.Attack", 0f, "Swing");
            timeline.AddEvent("Base Layer.Attack", 0.5f, "Hit");
            timeline.AddState("Upper.Wave", 0.2f, loop: true, layer: 1);
            timeline.AddEvent("Upper.Wave", 0f, "Wave");
            return timeline;
        }

        private static int TicksUntil(double seconds, double step)
        {
            double elapsed = 0;
            int ticks = 0;
            while (elapsed < seconds)
            {
                elapsed += step;
                ticks++;
            }

            return ticks;
        }

        private static int WavesWithin(uint ticks, double step, double length)
        {
            double elapsed = ticks * step;
            return (int)Math.Floor(elapsed / length) + 1;
        }

        private sealed class TimelineListener : NetworkBehaviour
        {
            private readonly AnimatorTimeline timeline;
            private readonly List<(string Name, int Layer, uint Tick)> fired = new List<(string Name, int Layer, uint Tick)>();

            public TimelineListener(AnimatorTimeline timeline)
            {
                this.timeline = timeline;
            }

            public override void OnStartServer() => GetBehaviour<NetworkAnimator>().Timeline = timeline;

            public string[] Fired(int layer, uint playedAt) => fired.Where(entry => entry.Layer == layer).Select(entry => entry.Name + "@" + (entry.Tick - playedAt)).ToArray();

            public void Clear() => fired.Clear();

            protected override void OnAnimatorEvent(string name, int layer) => fired.Add((name, layer, NetworkManager.TimeManager.Tick));
        }

        private sealed class Restarter : NetworkBehaviour
        {
            private readonly AnimatorTimeline timeline;
            private readonly HashSet<string> restarted = new HashSet<string>();

            public Restarter(AnimatorTimeline timeline)
            {
                this.timeline = timeline;
            }

            public List<string> Fired { get; } = new List<string>();

            public override void OnStartServer() => GetBehaviour<NetworkAnimator>().Timeline = timeline;

            protected override void OnAnimatorEvent(string name, int layer)
            {
                Fired.Add(name);
                if ((name == "Hit" || name == "Wave") && restarted.Add(name))
                {
                    GetBehaviour<NetworkAnimator>().Play(layer == 0 ? "Base Layer.Attack" : "Upper.Wave");
                }
            }
        }

        private sealed class Placeholder : EntityBehaviour
        {
        }

        private sealed class AnimatorWatcher : EntityBehaviour
        {
            public AnimatorState State { get; } = new AnimatorState();

            protected override void OnRegisterState(NetworkState state) => state.Use(state.Protocol.AnimatorCodec, State);
        }

        private sealed class ExposedDistanceRule : DistanceObserverRule
        {
            public ExposedDistanceRule(float radius)
                : base(radius)
            {
            }

            public float RadiusFor(INetworkEntity entity) => RadiusOf(entity);
        }

        private sealed class Chat : NetworkMessageBehaviour
        {
            public List<short> Heard { get; } = new List<short>();

            public SendResult ToServer(short value) => SendServerMessage("Ping", value);

            public int ToAll(short value) => BroadcastClientMessage("Ping", value);

            protected override void OnRegisterGeneratedMessages(NetworkMessages messages)
            {
                messages.OnServer(I16ValueNetAdapter.Instance, (peerId, value) => Heard.Add(value.Value));
                messages.Pack<short, I16Value>("Ping", I16ValueNetAdapter.Instance, (value, model) => model.Value = value);
            }
        }

        private sealed class Gate : NetworkAuthenticator
        {
            public int Registrations { get; private set; }

            public override void RegisterServer(ServerAuthentication server) => Registrations++;
        }
    }
}
