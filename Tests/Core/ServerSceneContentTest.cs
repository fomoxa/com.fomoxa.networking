using System;
using System.Collections.Generic;
using System.Numerics;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Prediction;
using Fomoxa.Networking.Sessions;
using Fomoxa.Networking.Timing;
using Fomoxa.Networking.Transports;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class ServerSceneContentTest
    {
        private const uint SceneId = 5;
        private const uint OtherSceneId = 6;

        [Test]
        public void LoadedContentSpawnsItsSceneObjectsThenReportsTheScene()
        {
            var rig = new Rig();
            NetworkScene scene = rig.Scenes.LoadGlobal(new[] { SceneId })[0];

            Assert.IsTrue(rig.Content.IsLoading(scene));
            Assert.AreEqual((scene, SceneId, ScenePhysics.Shared), (rig.Host.Loads[0].Scene, rig.Host.Loads[0].SceneId, rig.Host.Loads[0].Physics));
            SceneEntity door = rig.Host.Complete(0)[0];

            Assert.IsTrue(rig.Content.IsLoaded(scene));
            Assert.IsNotNull(door.Record);
            Assert.AreEqual(scene, rig.Objects.TryGet(door.Record.ObjectId, out ObjectRow row) ? row.Scene : default);
            CollectionAssert.AreEqual(new[] { $"loaded {scene}" }, rig.Events);
        }

        [Test]
        public void AFailedLoadIsReportedWithItsExceptionAndSpawnsNothing()
        {
            var rig = new Rig();
            NetworkScene scene = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            var failure = new InvalidOperationException("missing");

            rig.Host.Fail(0, failure);

            Assert.IsFalse(rig.Content.IsLoading(scene));
            Assert.IsFalse(rig.Content.IsLoaded(scene));
            CollectionAssert.AreEqual(new[] { $"failed {scene} missing" }, rig.Events);
            CollectionAssert.AreEqual(new[] { failure }, rig.Logged);
        }

        [Test]
        public void ASceneThatLeavesWhileLoadingRejectsTheLoad()
        {
            var rig = new Rig();
            NetworkScene scene = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            rig.Scenes.UnloadGlobal(new[] { scene });

            List<SceneEntity> content = rig.Host.Complete(0);

            Assert.IsNull(content[0].Record);
            Assert.IsFalse(rig.Content.IsLoaded(scene));
            CollectionAssert.AreEqual(new[] { content }, rig.Host.Discarded);
            CollectionAssert.IsEmpty(rig.Events);
        }

        [Test]
        public void TwoInstancesOfOneAssetHoldTheirOwnContent()
        {
            var rig = new Rig();
            NetworkScene first = rig.Scenes.Load(SceneId, new ulong[0], ScenePhysics.Own);
            NetworkScene second = rig.Scenes.Load(SceneId, new ulong[0], ScenePhysics.Own);
            List<SceneEntity> firstContent = rig.Host.Complete(0);
            List<SceneEntity> secondContent = rig.Host.Complete(1);
            Assert.AreEqual(ScenePhysics.Own, rig.Host.Loads[1].Physics);

            rig.Scenes.Unload(first);
            rig.Host.FinishUnload(0);

            Assert.IsNull(firstContent[0].Record);
            Assert.IsNotNull(secondContent[0].Record);
            Assert.IsTrue(rig.Content.IsLoaded(second));
            CollectionAssert.AreEqual(new[] { firstContent }, rig.Host.Unloading);
            CollectionAssert.AreEqual(new[] { $"loaded {first}", $"loaded {second}", $"unloaded {first}" }, rig.Events);
        }

        [Test]
        public void ASharedReloadOfAnAssetWaitsUntilItsOldInstanceHasUnloaded()
        {
            var rig = new Rig();
            NetworkScene old = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            rig.Host.Complete(0);
            rig.Scenes.UnloadGlobal(new[] { old });

            NetworkScene fresh = rig.Scenes.LoadGlobal(new[] { SceneId })[0];

            Assert.AreNotEqual(old, fresh);
            Assert.AreEqual(1, rig.Host.Loads.Count);
            Assert.IsTrue(rig.Content.IsLoading(fresh));

            rig.Host.FinishUnload(0);

            Assert.AreEqual(2, rig.Host.Loads.Count);
            Assert.AreEqual(fresh, rig.Host.Loads[1].Scene);
            CollectionAssert.AreEqual(new[] { $"loaded {old}", $"unloaded {old}" }, rig.Events);
        }

        [Test]
        public void AnOwnInstanceLoadsWhileAnOlderInstanceOfItsAssetUnloads()
        {
            var rig = new Rig();
            NetworkScene old = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            rig.Host.Complete(0);
            rig.Scenes.UnloadGlobal(new[] { old });

            NetworkScene room = rig.Scenes.Load(SceneId, new ulong[0], ScenePhysics.Own);

            Assert.AreEqual(2, rig.Host.Loads.Count);
            Assert.AreEqual((room, ScenePhysics.Own), (rig.Host.Loads[1].Scene, rig.Host.Loads[1].Physics));
        }

        [Test]
        public void ASharedInstanceThatLeavesWhileWaitingNeverLoads()
        {
            var rig = new Rig();
            NetworkScene old = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            rig.Host.Complete(0);
            rig.Scenes.UnloadGlobal(new[] { old });
            NetworkScene fresh = rig.Scenes.LoadGlobal(new[] { SceneId })[0];

            rig.Scenes.UnloadGlobal(new[] { fresh });
            rig.Host.FinishUnload(0);

            Assert.AreEqual(1, rig.Host.Loads.Count);
            Assert.IsFalse(rig.Content.IsLoading(fresh));
            Assert.IsFalse(rig.Content.IsLoaded(fresh));
        }

        [Test]
        public void ASharedReloadWaitsForEveryOlderInstanceOfItsAsset()
        {
            var rig = new Rig();
            NetworkScene shared = rig.Scenes.Load(SceneId, new ulong[0]);
            NetworkScene own = rig.Scenes.Load(SceneId, new ulong[0], ScenePhysics.Own);
            rig.Host.Complete(0);
            rig.Host.Complete(1);
            rig.Scenes.Unload(shared);
            rig.Scenes.Unload(own);

            rig.Scenes.Load(SceneId, new ulong[0]);
            rig.Host.FinishUnload(0);

            Assert.AreEqual(2, rig.Host.Loads.Count);

            rig.Host.FinishUnload(1);

            Assert.AreEqual(3, rig.Host.Loads.Count);
        }

        [Test]
        public void AStaleLoadAfterARestartIsDiscardedAndTheNewContentKept()
        {
            var rig = new Rig();
            NetworkScene before = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            rig.Restart();
            NetworkScene scene = rig.Scenes.LoadGlobal(new[] { SceneId })[0];
            List<SceneEntity> fresh = rig.Host.Complete(1);

            List<SceneEntity> stale = rig.Host.Complete(0);

            Assert.AreEqual(before, scene);
            CollectionAssert.AreEqual(new[] { stale }, rig.Host.Discarded);
            Assert.IsNull(stale[0].Record);
            Assert.IsNotNull(fresh[0].Record);
            var found = new List<INetworkEntity>();
            rig.Host.SceneObjectsOf(scene, found);
            CollectionAssert.AreEqual(fresh, found);

            rig.Scenes.UnloadGlobal(new[] { scene });

            CollectionAssert.AreEqual(new[] { fresh }, rig.Host.Unloading);
        }

        [Test]
        public void StoppingTheServerUnloadsEveryLoadedScene()
        {
            var rig = new Rig();
            IReadOnlyList<NetworkScene> scenes = rig.Scenes.LoadGlobal(new[] { SceneId, OtherSceneId });
            List<SceneEntity> first = rig.Host.Complete(0);
            List<SceneEntity> second = rig.Host.Complete(1);

            rig.Session.Stop();

            CollectionAssert.AreEquivalent(new[] { first, second }, rig.Host.Unloading);
            Assert.IsFalse(rig.Content.IsLoaded(scenes[0]));
            Assert.IsFalse(rig.Content.IsLoaded(scenes[1]));
        }

        private sealed class Rig
        {
            public readonly List<string> Events = new List<string>();
            public readonly List<Exception> Logged = new List<Exception>();
            public readonly FakeHost Host = new FakeHost();
            public readonly ServerSession Session;
            public readonly ServerObjects Objects;
            public readonly ServerEntities Entities;
            public readonly ServerSceneContent Content;

            public Rig()
            {
                var dispatcher = new MessageDispatcher(TestObjects.Schema());
                Session = new ServerSession(TestObjects.Schema(), new SessionConfig(), new SessionLimits(), dispatcher, TestBundles.Protocol(TestObjects.Channels()));
                Objects = new ServerObjects(Session, TestObjects.Protocol(TestObjects.Channels()), objectId => Entities.ReadSpawnData(objectId), TestObjects.SceneProtocol(TestObjects.Channels()));
                var clock = new ServerClock(Session, TestObjects.ClockProtocol());
                var inputs = new ServerInputs(Session, Objects, TestObjects.InputProtocol(), clock);
                var log = new NetworkLog(Logged.Add, message => { });
                Entities = new ServerEntities(
                    this,
                    Session,
                    Objects,
                    inputs,
                    dispatcher,
                    TestObjects.Channels(),
                    TestObjects.StateProtocol(TestObjects.Channels()),
                    TestObjects.InputProtocol(),
                    TestObjects.TransformProtocol(TestObjects.Channels()),
                    new RpcMessageIds(),
                    new SceneBackend(Host),
                    log);
                Content = new ServerSceneContent(Session, Objects.Scenes, Entities, Host, log);
                Content.OnLoaded += scene => Events.Add($"loaded {scene}");
                Content.OnLoadFailed += (scene, exception) => Events.Add($"failed {scene} {exception.Message}");
                Content.OnUnloaded += scene => Events.Add($"unloaded {scene}");
                Session.Start(new LoopbackListener(8));
            }

            public ServerScenes Scenes => Objects.Scenes;

            public void Restart()
            {
                Session.Stop();
                Session.Start(new LoopbackListener(8));
            }
        }

        internal sealed class FakeHost : IServerSceneHost
        {
            public readonly List<Load> Loads = new List<Load>();
            public readonly List<List<SceneEntity>> Discarded = new List<List<SceneEntity>>();
            public readonly List<List<SceneEntity>> Unloading = new List<List<SceneEntity>>();
            private readonly Dictionary<NetworkScene, List<SceneEntity>> accepted = new Dictionary<NetworkScene, List<SceneEntity>>();
            private readonly List<Action> unloaded = new List<Action>();

            public bool TryLoad(NetworkScene scene, uint sceneId, ScenePhysics physics, Func<bool> accept, Action loaded, Action<Exception> failed)
            {
                Loads.Add(new Load(scene, sceneId, physics, accept, loaded, failed));
                return true;
            }

            public List<SceneEntity> Complete(int index)
            {
                Load load = Loads[index];
                var content = new List<SceneEntity> { new SceneEntity(load.Scene, load.SceneId, (ulong)(index + 1)) };
                if (!load.Accept())
                {
                    Discarded.Add(content);
                    return content;
                }

                accepted.Add(load.Scene, content);
                load.Loaded();
                return content;
            }

            public void Fail(int index, Exception exception) => Loads[index].Failed(exception);

            public void FinishUnload(int index) => unloaded[index]();

            public void Unload(NetworkScene scene, Action done)
            {
                if (!accepted.Remove(scene, out List<SceneEntity> content))
                {
                    done();
                    return;
                }

                Unloading.Add(content);
                unloaded.Add(done);
            }

            public void SceneObjectsOf(NetworkScene scene, List<INetworkEntity> found)
            {
                if (accepted.TryGetValue(scene, out List<SceneEntity> content))
                {
                    found.AddRange(content);
                }
            }

            public bool Holds(NetworkScene scene, INetworkEntity entity) =>
                accepted.TryGetValue(scene, out List<SceneEntity> content) && content.Contains((SceneEntity)entity);

            public List<SceneEntity> Present { get; } = new List<SceneEntity>();

            public HashSet<uint> Unknown { get; } = new HashSet<uint>();

            public bool Knows(uint sceneId) => !Unknown.Contains(sceneId);

            public void PresentSceneObjects(List<INetworkEntity> found) => found.AddRange(Present);

            public NetworkScene SceneOf(INetworkEntity entity) => ((SceneEntity)entity).Scene;
        }

        internal sealed class Load
        {
            public Load(NetworkScene scene, uint sceneId, ScenePhysics physics, Func<bool> accept, Action loaded, Action<Exception> failed)
            {
                Scene = scene;
                SceneId = sceneId;
                Physics = physics;
                Accept = accept;
                Loaded = loaded;
                Failed = failed;
            }

            public NetworkScene Scene { get; }

            public uint SceneId { get; }

            public ScenePhysics Physics { get; }

            public Func<bool> Accept { get; }

            public Action Loaded { get; }

            public Action<Exception> Failed { get; }
        }

        internal sealed class SceneBackend : IServerEntityBackend
        {
            private readonly FakeHost host;

            public SceneBackend(FakeHost host)
            {
                this.host = host;
            }

            public string NameOf(INetworkEntity entity) => "scene object";

            public void ValidateSpawn(INetworkEntity entity)
            {
            }

            public uint FingerprintOf(INetworkEntity entity, bool isSceneObject) => 0xF1;

            public NetworkScene SceneOf(INetworkEntity entity) => host.SceneOf(entity);

            public void MoveToScene(INetworkEntity entity, NetworkScene scene)
            {
            }

            public bool HasDynamicBody(INetworkEntity entity) => false;

            public void SetParent(INetworkEntity entity, INetworkEntity parent, bool worldPositionStays)
            {
            }

            public void PrepareSpawn(INetworkEntity entity)
            {
            }

            public void Activate(INetworkEntity entity)
            {
            }

            public void End(INetworkEntity entity, bool isSceneObject)
            {
            }

            public INetworkEntity NestedParentOf(INetworkEntity entity, out ushort index)
            {
                index = 0;
                return null;
            }

            public void CollectNestedToSpawn(INetworkEntity entity, List<INetworkEntity> nested)
            {
            }

            public INetworkEntity CreatePredicted(uint prefabId, uint fingerprint, Vector3 position, Quaternion rotation, Vector3 scale, NetworkScene scene) => null;

            public void EndNested(INetworkEntity entity, bool alone)
            {
            }
        }

        internal sealed class SceneEntity : INetworkEntity, IEntityBehaviours
        {
            public SceneEntity(NetworkScene scene, uint sceneId, ulong sceneObjectId)
            {
                Scene = scene;
                SceneObjectId = ((ulong)sceneId << 32) | sceneObjectId;
            }

            public NetworkScene Scene { get; }

            public uint PrefabId => 0;

            public ulong SceneObjectId { get; }

            public bool DespawnWithOwner => true;

            public NetworkVisibility Visibility => NetworkVisibility.Rule;

            public IReadOnlyList<EntityBehaviour> EntityBehaviours => Array.Empty<EntityBehaviour>();

            public EntityRecord Record { get; private set; }

            public Vector3 ReadWorldPosition() => Vector3.Zero;

            public void ReadRootPose(out Vector3 worldPosition, out Quaternion worldRotation, out Vector3 localScale)
            {
                worldPosition = Vector3.Zero;
                worldRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void Bind(EntityRecord record) => Record = record;

            public void Unbind(EntityRecord record)
            {
                if (Record == record)
                {
                    Record = null;
                }
            }
        }
    }
}
