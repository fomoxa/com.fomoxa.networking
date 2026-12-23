using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Simulation;
using NUnit.Framework;

namespace Fomoxa.Networking.Standalone.Tests
{
    public sealed class ServerApiTest
    {
        private const uint PlayerPrefabId = 0x0000_0601;
        private const uint PlayerFingerprint = 0x0000_F601;
        private const uint CratePrefabId = 0x0000_0602;
        private const uint CrateFingerprint = 0x0000_F602;
        private const uint ArenaSceneId = 0x00A1_E7A1;
        private const ulong LeverId = ((ulong)ArenaSceneId << 32) | 21;
        private const uint LeverFingerprint = 0x0000_D021;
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
            clientPrefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new StandaloneEntity(PlayerPrefabId, new EntityBehaviour[] { new Plain(), new Plain() }));
            clientPrefabs.Register(CratePrefabId, CrateFingerprint, () => new StandaloneEntity(CratePrefabId, new EntityBehaviour[] { new Plain() }));
            client = null;
        }

        [TearDown]
        public void TearDown()
        {
            Assert.IsEmpty(logged);
        }

        [Test]
        public void ATakenObjectIsStillOffAndSpawningItPutsTheNetworkObjectInSpawnedAndOnTheClient()
        {
            CreateServer();
            RegisterPlayer();
            Connect();

            NetworkObject player = manager.Prefabs.Take(PlayerPrefabId, new Vector3(1, 2, 3), Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.5f));

            Assert.IsFalse(player.IsSpawned);
            Assert.IsFalse(player.Active);
            Assert.IsNull(player.NetworkManager);
            Assert.AreEqual(0u, player.ObjectId);
            Assert.AreEqual(PlayerPrefabId, player.PrefabId);

            manager.ServerManager.Spawn(player);
            Run(5);

            Assert.IsTrue(player.IsSpawned);
            Assert.IsTrue(player.Active);
            Assert.AreSame(manager, player.NetworkManager);
            Assert.AreSame(player, manager.ServerManager.Spawned[player.ObjectId]);
            Assert.AreEqual(0ul, player.OwnerId);
            Assert.IsFalse(player.IsOwner);
            var onClient = (StandaloneEntity)client.ClientManager.Spawned[player.ObjectId];
            Assert.AreEqual(new Vector3(1, 2, 3), onClient.Position);
            Assert.AreEqual(player.Rotation, onClient.Rotation);
            Assert.AreSame(player, player.Behaviours[0].NetworkObject);
            Assert.AreSame(manager, player.Behaviours[1].NetworkManager);
            Assert.AreEqual(1, player.Behaviours[1].BehaviourIndex);
        }

        [Test]
        public void BehavioursAreFoundByClassOrInterfaceInIndexOrderAndAcrossSpawnedObjectsInObjectIdOrder()
        {
            CreateServer();
            RegisterPlayer();
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[] { new Health() });
            manager.ServerManager.StartConnection(7777);
            NetworkObject first = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject second = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            manager.ServerManager.Spawn(first);
            manager.ServerManager.Spawn(crate);
            manager.ServerManager.Spawn(second);

            Assert.AreSame(first.Behaviours[0], first.GetBehaviour<Mover>());
            Assert.AreSame(first.Behaviours[1], first.GetBehaviour<IDamageable>());
            Assert.AreSame(first.Behaviours[1], first.Behaviours[0].GetBehaviour<Health>());
            Assert.IsNull(crate.GetBehaviour<Mover>());
            Assert.IsTrue(crate.TryGetBehaviour(out IDamageable damageable));
            Assert.AreSame(crate.Behaviours[0], damageable);
            Assert.IsFalse(crate.Behaviours[0].TryGetBehaviour(out Mover _));
            var found = new List<NetworkBehaviour> { new Mover() };
            first.GetBehaviours(found);
            CollectionAssert.AreEqual(first.Behaviours, found);
            var damageables = new List<IDamageable> { new Health() };
            manager.FindBehaviours(damageables);
            CollectionAssert.AreEqual(new object[] { first.Behaviours[1], crate.Behaviours[0], second.Behaviours[1] }, damageables);
            manager.ServerManager.Despawn(crate);
            manager.FindBehaviours(damageables);
            CollectionAssert.AreEqual(new object[] { first.Behaviours[1], second.Behaviours[1] }, damageables);
        }

        [Test]
        public void ThePoseTheParentTheActiveFlagsAndTheSceneAreThoseOfTheEntity()
        {
            CreateServer();
            RegisterPlayer();
            manager.ServerManager.StartConnection(7777);
            NetworkObject parent = manager.Prefabs.Take(PlayerPrefabId, new Vector3(10, 0, 0), Quaternion.Identity);
            NetworkObject child = manager.Prefabs.Take(PlayerPrefabId, new Vector3(12, 0, 0), Quaternion.Identity);

            Assert.Throws<InvalidOperationException>(() => child.SetParent(parent));

            manager.ServerManager.Spawn(parent);

            Assert.Throws<InvalidOperationException>(() => child.SetParent(parent));

            manager.ServerManager.Spawn(child);

            Assert.IsNull(child.Parent);
            Assert.AreEqual(child.Position, child.LocalPosition);
            child.SetParent(parent);
            Assert.AreSame(parent, child.Parent);
            Assert.AreEqual(new Vector3(2, 0, 0), child.LocalPosition);
            child.SetLocalPose(new Vector3(0, 1, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.25f));
            Assert.AreEqual(new Vector3(10, 1, 0), child.Position);
            Assert.AreEqual(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 0.25f), child.LocalRotation);
            parent.LocalScale = new Vector3(2, 2, 2);
            Assert.AreEqual(new Vector3(2, 2, 2), parent.LocalScale);
            Assert.AreEqual(Vector3.One, child.LocalScale);
            Assert.IsTrue(child.ActiveInTree);
            parent.Active = false;
            Assert.IsTrue(child.Active);
            Assert.IsFalse(child.ActiveInTree);
            parent.Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f);
            Assert.AreEqual(Quaternion.CreateFromAxisAngle(Vector3.UnitY, 1f), parent.Rotation);
            Assert.AreEqual(default(NetworkScene), child.Scene);
            Assert.IsNull(child.PhysicsWorld);
            Assert.IsNull(child.PhysicsWorld2D);
            Assert.IsFalse(child.PhysicsBody.IsValid);
            Assert.IsFalse(child.PhysicsBody2D.IsValid);
            Assert.IsEmpty(child.PhysicsBodies);
            Assert.IsEmpty(child.PhysicsBodies2D);
            Assert.Throws<ArgumentException>(() => parent.SetParent(child));
            Vector3 world = child.Position;
            child.SetParent(null);
            Assert.IsNull(child.Parent);
            Assert.AreEqual(world, child.Position);
            Assert.AreEqual(world, child.LocalPosition);
        }

        [Test]
        public void TheManagerAndItsLogAreReachableFromABehaviourOnlyWhileItsObjectIsSpawned()
        {
            CreateServer();
            RegisterPlayer();
            manager.ServerManager.StartConnection(7777);
            NetworkObject player = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkBehaviour mover = player.Behaviours[0];

            Assert.IsNull(mover.NetworkManager);
            Assert.IsNull(mover.Log);

            manager.ServerManager.Spawn(player);

            Assert.AreSame(manager.Log, mover.Log);
            Assert.AreSame(manager.TimeManager, mover.NetworkManager.TimeManager);

            manager.ServerManager.Despawn(player);

            Assert.IsNull(mover.NetworkManager);
            Assert.IsNull(mover.Log);
        }

        [Test]
        public void APooledPrefabIsWarmedWhenTheServerStartsReusedAfterDespawnAndDroppedWhenTheServerStops()
        {
            CreateServer();
            int created = 0;
            manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () =>
            {
                created++;
                return new NetworkBehaviour[] { new Mover(), new Health() };
            }, new PrefabOptions { Pooled = true, WarmupCount = 2 });
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[] { new Health() });

            Assert.AreEqual(0, created);

            manager.ServerManager.StartConnection(7777);

            Assert.AreEqual(2, created);
            Assert.AreEqual(2, manager.Prefabs.PooledCountOf(PlayerPrefabId));

            NetworkObject player = manager.Prefabs.Take(PlayerPrefabId, new Vector3(1, 0, 0), Quaternion.Identity);
            manager.ServerManager.Spawn(player);
            player.LocalScale = new Vector3(3, 3, 3);
            manager.ServerManager.Despawn(player);

            Assert.AreEqual(2, created);
            Assert.AreEqual(2, manager.Prefabs.PooledCountOf(PlayerPrefabId));

            NetworkObject again = manager.Prefabs.Take(PlayerPrefabId, new Vector3(0, 4, 0), Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f));

            Assert.AreSame(player, again);
            Assert.IsFalse(again.Active);
            Assert.IsFalse(again.IsSpawned);
            Assert.AreEqual(new Vector3(0, 4, 0), again.Position);
            Assert.AreEqual(Quaternion.CreateFromAxisAngle(Vector3.UnitX, 0.5f), again.Rotation);
            Assert.AreEqual(Vector3.One, again.LocalScale);
            Assert.AreEqual(1, manager.Prefabs.PooledCountOf(PlayerPrefabId));

            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);
            manager.ServerManager.Spawn(crate);
            manager.ServerManager.Despawn(crate);
            Assert.AreNotSame(crate, manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity));
            Assert.AreEqual(0, manager.Prefabs.PooledCountOf(CratePrefabId));

            manager.ServerManager.StopConnection();

            Assert.AreEqual(0, manager.Prefabs.PooledCountOf(PlayerPrefabId));
        }

        [Test]
        public void PrefabOptionsGiveTheFlagsAndTheBodyOfEachInstance()
        {
            CreateServer();
            var body = new BodyDesc(BodyKind.Dynamic, BodyShape.Sphere(0.5f), Vector3.Zero, Quaternion.Identity, 2f);
            var options = new PrefabOptions { Bodies = new PrefabBodies(body: body), DespawnWithOwner = false, Visibility = NetworkVisibility.OwnerOnly, LagCompensated = true };
            manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[] { new Mover(), new Health() }, options);
            options.LagCompensated = false;

            NetworkObject player = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            NetworkObject plain = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            plain.DespawnWithOwner = true;

            Assert.IsFalse(player.DespawnWithOwner);
            Assert.AreEqual(NetworkVisibility.OwnerOnly, player.Visibility);
            Assert.IsTrue(player.LagCompensated);
            Assert.AreEqual(2f, player.Entity.Described.Body.Value.Mass);
            Assert.IsNull(player.Entity.Described.Body2D);
            Assert.IsTrue(plain.DespawnWithOwner);
            Assert.IsFalse(player.DespawnWithOwner);

            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[] { new Health() });
            NetworkObject crate = manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity);

            Assert.IsTrue(crate.DespawnWithOwner);
            Assert.AreEqual(NetworkVisibility.Rule, crate.Visibility);
            Assert.IsFalse(crate.LagCompensated);
            Assert.IsNull(crate.Entity.Described.Body);
        }

        [Test]
        public void ObserverRulesOfThePrefabDecideWhoSeesTheObjectAndSettingThemRebuildsAtOnce()
        {
            CreateServer();
            var hidden = new FixedRule(false);
            var shown = new FixedRule(true);
            var rules = new IObserverRule[] { hidden };
            manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[] { new Mover(), new Health() }, new PrefabOptions { ObserverRules = rules });
            rules[0] = shown;
            Connect();
            ulong peerId = manager.ServerManager.StartedPeers.Single();
            NetworkObject player = manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            CollectionAssert.AreEqual(new IObserverRule[] { hidden }, player.ObserverRules);

            manager.ServerManager.Spawn(player);
            Run(5);

            Assert.IsFalse(manager.ServerManager.IsObserver(player, peerId));
            Assert.IsFalse(client.ClientManager.Spawned.ContainsKey(player.ObjectId));

            player.ObserverRules = new IObserverRule[] { shown };

            Assert.IsTrue(manager.ServerManager.IsObserver(player, peerId));
            Run(5);
            Assert.IsTrue(client.ClientManager.Spawned.ContainsKey(player.ObjectId));

            player.ObserverRules = null;

            Assert.AreEqual(0, player.ObserverRules.Count);
            Assert.IsTrue(manager.ServerManager.IsObserver(player, peerId));

            player.ObserverRules = new IObserverRule[] { shown, new ThrowingRule() };

            Assert.IsFalse(manager.ServerManager.IsObserver(player, peerId));
            Assert.AreEqual("rule failed", logged.Last().Message);
            logged.Clear();
        }

        [Test]
        public void ASceneObjectGetsTheBehavioursRegisteredForItsTypesAndIsANetworkObject()
        {
            var lever = new SceneFileObject
            {
                SceneObjectId = LeverId,
                Fingerprint = LeverFingerprint,
                Pose = new SceneFilePose { PositionX = 4, RotationW = 1, ScaleX = 1, ScaleY = 1, ScaleZ = 1 },
            };
            lever.BehaviourTypes.Add(typeof(Health).FullName);
            lever.BehaviourTypes.Add(typeof(Mover).FullName);
            lever.BehaviourBodies.Add(-1);
            lever.BehaviourBodies.Add(-1);
            lever.BehaviourBodies2D.Add(-1);
            lever.BehaviourBodies2D.Add(-1);
            files.Add(ArenaSceneId, lever);
            CreateServer(ArenaSceneId);
            int movers = 0;
            manager.Prefabs.RegisterSceneBehaviour(() => new Health());
            manager.Prefabs.RegisterSceneBehaviour(() =>
            {
                movers++;
                return new Mover();
            });

            manager.ServerManager.StartConnection(7777);

            var spawned = (NetworkObject)manager.ServerManager.Spawned.Values.Single();
            Assert.AreEqual(LeverId, spawned.SceneObjectId);
            Assert.AreEqual(new Vector3(4, 0, 0), spawned.Position);
            Assert.IsInstanceOf<Health>(spawned.Behaviours[0]);
            Assert.IsInstanceOf<Mover>(spawned.Behaviours[1]);
            Assert.AreSame(spawned, spawned.Behaviours[1].NetworkObject);
            Assert.AreEqual(1, movers);
            Assert.Throws<ArgumentException>(() => manager.Prefabs.RegisterSceneBehaviour(() => new Health()));
        }

        [Test]
        public void ASceneBehaviourPlacedByOnBodyIsRefusedBecauseTheSceneFilePlacesIt()
        {
            var lever = new SceneFileObject
            {
                SceneObjectId = LeverId,
                Fingerprint = LeverFingerprint,
                Pose = new SceneFilePose { RotationW = 1, ScaleX = 1, ScaleY = 1, ScaleZ = 1 },
            };
            lever.BehaviourTypes.Add(typeof(Health).FullName);
            lever.BehaviourBodies.Add(-1);
            lever.BehaviourBodies2D.Add(-1);
            files.Add(ArenaSceneId, lever);
            CreateServer(ArenaSceneId);
            manager.Prefabs.RegisterSceneBehaviour(() => new Health().OnBody(ChildBody.Of(0)));

            InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => manager.ServerManager.StartConnection(7777));
            StringAssert.Contains("takes its place from the scene file", refused.Message);
        }

        [Test]
        public void RegistrationAndTakeRefuseWhatTheyCannotUse()
        {
            CreateServer();
            var shared = new Mover();

            Assert.Throws<ArgumentNullException>(() => manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, null));
            Assert.Throws<ArgumentNullException>(() => manager.Prefabs.RegisterSceneBehaviour<Mover>(null));
            Assert.Throws<ArgumentOutOfRangeException>(() => manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[0], new PrefabOptions { WarmupCount = -1 }));
            Assert.Throws<ArgumentOutOfRangeException>(() => manager.Prefabs.Register(0, PlayerFingerprint, () => new NetworkBehaviour[0]));
            manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[] { shared });
            Assert.Throws<ArgumentException>(() => manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[0]));
            manager.Prefabs.Register(CratePrefabId, CrateFingerprint, () => new NetworkBehaviour[] { null });
            Assert.Throws<ArgumentException>(() => manager.Prefabs.Take(0x0BAD, Vector3.Zero, Quaternion.Identity));
            Assert.Throws<InvalidOperationException>(() => manager.Prefabs.Take(CratePrefabId, Vector3.Zero, Quaternion.Identity));
            manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity);
            Assert.Throws<InvalidOperationException>(() => manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity));
            manager.ServerManager.StartConnection(7777);
            Assert.Throws<ArgumentException>(() => manager.Prefabs.Take(PlayerPrefabId, Vector3.Zero, Quaternion.Identity, new NetworkScene(9)));
            Assert.Throws<ArgumentNullException>(() => manager.FindBehaviours<Mover>(null));
        }

        private void CreateServer(params uint[] bootScenes)
        {
            manager = new NetworkManager(registry, new NetworkSettings(), loopback, files, () => now, new NetworkLog(logged.Add, _ => { }), bootScenes: bootScenes);
        }

        private void RegisterPlayer() =>
            manager.Prefabs.Register(PlayerPrefabId, PlayerFingerprint, () => new NetworkBehaviour[] { new Mover(), new Health() });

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

        private sealed class FixedRule : IObserverRule
        {
            private readonly bool observes;

            public FixedRule(bool observes)
            {
                this.observes = observes;
            }

            public bool RebuildsOnFirstAnchor => false;

            public bool RebuildsPeriodically => false;

            public bool Observes(ObserverContext context, INetworkEntity entity, ulong peerId) => observes;
        }

        private sealed class ThrowingRule : IObserverRule
        {
            public bool RebuildsOnFirstAnchor => false;

            public bool RebuildsPeriodically => false;

            public bool Observes(ObserverContext context, INetworkEntity entity, ulong peerId) => throw new InvalidOperationException("rule failed");
        }

        private interface IDamageable
        {
        }

        private sealed class Mover : NetworkBehaviour
        {
        }

        private sealed class Health : NetworkBehaviour, IDamageable
        {
        }

        private sealed class Plain : EntityBehaviour
        {
        }
    }
}
