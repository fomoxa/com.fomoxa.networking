using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using BundleFixture;
using Fomoxa.Net;
using Fomoxa.Networking;
using Fomoxa.Networking.Sessions;
using Fomoxa.Unity.Tests.Support;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.TestTools;

namespace Fomoxa.Unity.Tests
{
    public sealed class NetworkAnimatorTest
    {
        private const uint PrefabId = 0xF1;
        private const double FrameSeconds = 1.0 / 30;

        private readonly List<GameObject> created = new List<GameObject>();
        private readonly List<NetworkManager> managers = new List<NetworkManager>();
        private InMemoryNetworkTransport network;
        private NetworkManager server;
        private NetworkObject prefab;
        private NetworkObject otherControllerPrefab;
        private TimeSpan now;

        [SetUp]
        public void CreateServer()
        {
            RecordingBehaviour.Clear();
            TimelineBehaviour.Clear();
            now = TimeSpan.Zero;
            network = new GameObject("InMemoryNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(network.gameObject);
            prefab = Animated("Animated", Controller(false));
            otherControllerPrefab = Animated("OtherController", Controller(true));
            server = CreateManager(network, prefab);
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

            foreach (GameObject gameObject in created)
            {
                UnityEngine.Object.DestroyImmediate(gameObject);
            }

            managers.Clear();
            created.Clear();
            TestPrefabs.DestroyAllInScene();
            RecordingBehaviour.Clear();
            TimelineBehaviour.Clear();
        }

        [Test]
        public void ParametersAndSpeedReachTheClientWithFloatsRoundedToTheStep()
        {
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.Animator.SetFloat("Speed", 0.123f);
            onServer.Animator.SetInteger("Count", 3);
            onServer.Animator.SetBool("Running", true);
            onServer.Animator.speed = 1.5f;

            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            Animator onClient = Remote(client, onServer).Animator;
            float initialSpeed = onClient.GetFloat("Speed");
            onServer.Animator.SetFloat("Speed", 0.5f);
            onServer.Animator.SetInteger("Count", 4);
            RunFrames(3);

            Assert.AreEqual(0.12f, initialSpeed, 0.00001f);
            Assert.AreEqual(0.5f, onClient.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(4, onClient.GetInteger("Count"));
            Assert.IsTrue(onClient.GetBool("Running"));
            Assert.AreEqual(1.5f, onClient.speed);
        }

        [Test]
        public void FloatChangeSmallerThanHalfAStepChangesNoStateByte()
        {
            Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.Animator.SetFloat("Speed", 0.12f);
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            byte[] before = onServer.StateSlot.Sent.ToArray();

            onServer.Animator.SetFloat("Speed", 0.1204f);
            RunFrames(3);

            Assert.AreEqual(before, onServer.StateSlot.Sent.ToArray());
        }

        [Test]
        public void ServerTriggerFiresOnTheClientButTheSpawnFiresNone()
        {
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.SetTrigger("Jump");
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            Animator onClient = Remote(client, onServer).Animator;
            bool afterSpawn = onClient.GetBool("Jump");

            onServer.SetTrigger("Jump");
            RunFrames(3);

            Assert.IsFalse(afterSpawn);
            Assert.IsTrue(onClient.GetBool("Jump"));
            Assert.AreEqual(2, onServer.State.Triggers[0]);
        }

        [Test]
        public void ClientTriggerIsLocalOnly()
        {
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            NetworkAnimator onClient = Remote(client, onServer);

            onClient.SetTrigger("Jump");
            RunFrames(3);

            Assert.IsTrue(onClient.Animator.GetBool("Jump"));
            Assert.AreEqual(0, onClient.State.Triggers[0]);
            Assert.IsFalse(onServer.Animator.GetBool("Jump"));
        }

        [Test]
        public void LateClientStartsInTheLayerStateOfTheServer()
        {
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            onServer.Animator.SetBool("Running", true);
            for (int step = 0; step < 3; step++)
            {
                onServer.Animator.Update(0.1f);
            }

            RunFrames(3);

            (NetworkManager late, ulong _) = Connect();
            Animator onLate = Remote(late, onServer).Animator;
            onLate.Update(0f);

            Assert.AreEqual(Animator.StringToHash("Base.Run"), onServer.Animator.GetCurrentAnimatorStateInfo(0).fullPathHash);
            Assert.AreEqual(Animator.StringToHash("Base.Run"), onLate.GetCurrentAnimatorStateInfo(0).fullPathHash);
        }

        [Test]
        public void DifferentControllerIsReportedOnceAndNothingIsApplied()
        {
            (NetworkManager client, ulong _) = Connect(otherControllerPrefab);
            NetworkAnimator onServer = Instantiate();
            onServer.Animator.SetFloat("Speed", 0.3f);

            LogAssert.Expect(LogType.Error, new Regex("Animator controllers differ between server and client"));
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            onServer.Animator.SetFloat("Speed", 0.6f);
            RunFrames(3);

            Assert.AreEqual(0f, Remote(client, onServer).Animator.GetFloat("Speed"));
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void HostClientDoesNotApplyTheStateItReceives()
        {
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork, prefab);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            NetworkAnimator shared = Instantiate();
            host.ServerManager.Spawn(shared.GetComponent<NetworkObject>());
            RunFrames(3);

            shared.Animator.SetFloat("Speed", 0.3f);
            RunFrames(1);
            shared.Animator.SetFloat("Speed", 0.6f);
            RunFrames(5);

            Assert.AreEqual(0.6f, shared.Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(0.6f, shared.State.Floats[0], 0.00001f);
        }

        [Test]
        public void TheOwnerDecidesItsAnimatorAndTheServerAppliesAndForwardsIt()
        {
            (NetworkManager owner, ulong ownerId) = Connect();
            (NetworkManager other, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.OwnerAuthority = true;
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>(), ownerId);
            RunFrames(5);
            NetworkAnimator onOwner = Remote(owner, onServer);
            NetworkAnimator onOther = Remote(other, onServer);

            onOwner.Animator.SetFloat("Speed", 0.5f);
            onOwner.Animator.SetBool("Running", true);
            onOwner.SetTrigger("Jump");
            RunFrames(5);

            Assert.AreEqual(0.5f, onServer.Animator.GetFloat("Speed"), 0.00001f);
            Assert.IsTrue(onServer.Animator.GetBool("Running"));
            Assert.IsTrue(onServer.Animator.GetBool("Jump"));
            Assert.AreEqual(0.5f, onOther.Animator.GetFloat("Speed"), 0.00001f);
            Assert.IsTrue(onOther.Animator.GetBool("Running"));
            Assert.IsTrue(onOther.Animator.GetBool("Jump"));
            Assert.AreEqual(1, onOwner.State.Triggers[0]);
            Assert.AreEqual(1, onServer.State.Triggers[0]);
            Assert.AreEqual(1, onOther.State.Triggers[0]);
            Assert.Throws<InvalidOperationException>(() => onServer.SetTrigger("Jump"));
            Assert.Throws<InvalidOperationException>(() => onOwner.OwnerAuthority = false);
        }

        [Test]
        public void TurningOwnerAuthorityOffGivesTheAnimatorBackToTheServer()
        {
            (NetworkManager owner, ulong ownerId) = Connect();
            (NetworkManager other, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.OwnerAuthority = true;
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>(), ownerId);
            RunFrames(5);
            NetworkAnimator onOwner = Remote(owner, onServer);
            onOwner.Animator.SetFloat("Speed", 0.5f);
            RunFrames(5);

            onServer.OwnerAuthority = false;
            onOwner.Animator.SetFloat("Speed", 0.9f);
            RunFrames(3);
            onServer.Animator.SetFloat("Speed", 0.2f);
            onServer.SetTrigger("Jump");
            RunFrames(5);

            Assert.IsFalse(onServer.OwnerAuthority);
            Assert.AreEqual(0.2f, onServer.Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(0.2f, onOwner.Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(0.2f, Remote(other, onServer).Animator.GetFloat("Speed"), 0.00001f);
            Assert.IsTrue(onOwner.Animator.GetBool("Jump"));
        }

        [Test]
        public void TheServerDropsAnOwnerStateItsFilterRefuses()
        {
            (NetworkManager owner, ulong ownerId) = Connect();
            (NetworkManager other, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.OwnerAuthority = true;
            var seen = new List<(float Accepted, float Incoming)>();
            onServer.OwnerStateFilter = (accepted, incoming) =>
            {
                seen.Add((accepted.Floats[0], incoming.Floats[0]));
                return incoming.Floats[0] < 1f;
            };
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>(), ownerId);
            RunFrames(5);
            NetworkAnimator onOwner = Remote(owner, onServer);

            onOwner.Animator.SetFloat("Speed", 0.5f);
            RunFrames(5);
            onOwner.Animator.SetFloat("Speed", 2f);
            RunFrames(5);

            Assert.AreEqual(0.5f, onServer.Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(0.5f, Remote(other, onServer).Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(2f, seen[seen.Count - 1].Incoming, 0.00001f);
            Assert.AreEqual(0.5f, seen[seen.Count - 1].Accepted, 0.00001f);
        }

        [Test]
        public void AnOwnerWithAnotherControllerIsReportedOnceOnTheServerAndDropped()
        {
            (NetworkManager owner, ulong ownerId) = Connect(otherControllerPrefab);
            NetworkAnimator onServer = Instantiate();
            onServer.OwnerAuthority = true;

            LogAssert.Expect(LogType.Error, new Regex("Animator controllers differ between server and client"));
            LogAssert.Expect(LogType.Error, new Regex("Animator controllers differ between the owner and the server"));
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>(), ownerId);
            RunFrames(5);
            NetworkAnimator onOwner = Remote(owner, onServer);
            onOwner.Animator.SetFloat("Speed", 0.5f);
            RunFrames(3);
            onOwner.Animator.SetFloat("Speed", 0.7f);
            RunFrames(3);

            Assert.AreEqual(0f, onServer.Animator.GetFloat("Speed"));
            Assert.AreEqual(ConnectionState.Started, owner.ClientManager.State);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void ALateClientStartsWithTheAnimatorStateTheOwnerDecided()
        {
            (NetworkManager owner, ulong ownerId) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.OwnerAuthority = true;
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>(), ownerId);
            RunFrames(5);
            Remote(owner, onServer).Animator.SetFloat("Speed", 0.4f);
            Remote(owner, onServer).Animator.SetInteger("Count", 2);
            RunFrames(5);

            (NetworkManager late, ulong _) = Connect();

            Assert.AreEqual(0.4f, Remote(late, onServer).Animator.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(2, Remote(late, onServer).Animator.GetInteger("Count"));
        }

        [Test]
        public void AHostThatOwnsTheObjectDrivesTheSharedAnimatorLikeTheServer()
        {
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork, prefab);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            NetworkManager remote = CreateManager(hostNetwork, prefab);
            remote.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            NetworkAnimator shared = Instantiate();
            shared.OwnerAuthority = true;
            host.ServerManager.Spawn(shared.GetComponent<NetworkObject>(), host.ClientManager.Objects.LocalPeerId);
            RunFrames(5);

            shared.SetTrigger("Jump");
            shared.Animator.SetFloat("Speed", 0.4f);
            RunFrames(5);

            Assert.AreEqual(1, shared.State.Triggers[0]);
            NetworkAnimator onRemote = ((NetworkObject)remote.ClientManager.Spawned[shared.NetworkObject.ObjectId]).GetComponent<NetworkAnimator>();
            Assert.AreEqual(0.4f, onRemote.Animator.GetFloat("Speed"), 0.00001f);
            Assert.IsTrue(onRemote.Animator.GetBool("Jump"));
        }

        [Test]
        public void AStateWithoutALayoutIsNeitherAppliedNorReported()
        {
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            NetworkAnimator onClient = Remote(client, onServer);
            onClient.Animator.SetFloat("Speed", 0.7f);
            onClient.State.Layout = 0;
            onClient.State.Floats[0] = 0.1f;

            onClient.OnStartClient();

            Assert.AreEqual(0.7f, onClient.Animator.GetFloat("Speed"), 0.00001f);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void TriggerThatTheControllerDoesNotHaveThrows()
        {
            NetworkAnimator onServer = Instantiate();

            Assert.Throws<ArgumentException>(() => onServer.SetTrigger("Fly"));
        }

        [Test]
        public void TheLayoutHashesParameterNamesWithFomoxaKindCodesAndTheLayerCount()
        {
            NetworkAnimator onServer = Instantiate();

            onServer.SetTrigger("Jump");

            Assert.AreEqual(Fnv1a.Of("Speed:1;Count:2;Running:3;Jump:4;1"), onServer.State.Layout);
        }

        [Test]
        public void ServerApiWritesTheAnimatorAndTheValuesReachTheClient()
        {
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            onServer.SetFloat("Speed", 0.5f);
            onServer.SetInteger("Count", 4);
            onServer.SetBool("Running", true);
            onServer.Speed = 1.5f;
            var written = (onServer.Animator.GetFloat("Speed"), onServer.Animator.GetInteger("Count"), onServer.Animator.GetBool("Running"), onServer.Animator.speed);

            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            Animator onClient = Remote(client, onServer).Animator;

            Assert.AreEqual((0.5f, 4, true, 1.5f), written);
            Assert.AreEqual(0.5f, onClient.GetFloat("Speed"), 0.00001f);
            Assert.AreEqual(4, onClient.GetInteger("Count"));
            Assert.IsTrue(onClient.GetBool("Running"));
            Assert.AreEqual(1.5f, onClient.speed);
        }

        [Test]
        public void ServerApiReadsWhatTheAnimatorHolds()
        {
            NetworkAnimator onServer = Instantiate();
            onServer.Animator.SetFloat("Speed", 0.25f);
            onServer.Animator.SetInteger("Count", 7);
            onServer.Animator.SetBool("Running", true);
            onServer.Animator.speed = 0.75f;

            Assert.AreEqual(0.25f, onServer.GetFloat("Speed"));
            Assert.AreEqual(7, onServer.GetInteger("Count"));
            Assert.IsTrue(onServer.GetBool("Running"));
            Assert.AreEqual(0.75f, onServer.Speed);
        }

        [Test]
        public void ParameterThatTheAnimatorDoesNotHaveOrOfAnotherKindThrowsArgumentException()
        {
            NetworkAnimator onServer = Instantiate();

            Assert.Throws<ArgumentException>(() => onServer.SetFloat("Fly", 1f));
            Assert.Throws<ArgumentException>(() => onServer.SetFloat("Count", 1f));
            Assert.Throws<ArgumentException>(() => onServer.SetInteger("Speed", 1));
            Assert.Throws<ArgumentException>(() => onServer.SetBool("Jump", true));
            Assert.Throws<ArgumentException>(() => onServer.GetFloat("Running"));
            Assert.Throws<ArgumentException>(() => onServer.GetInteger("Fly"));
            Assert.Throws<ArgumentException>(() => onServer.GetBool("Count"));
            Assert.Throws<ArgumentException>(() => onServer.ResetTrigger("Running"));
            Assert.Throws<ArgumentException>(() => onServer.ResetTrigger("Fly"));
        }

        [Test]
        public void NullParameterNameThrowsArgumentNullException()
        {
            NetworkAnimator onServer = Instantiate();

            Assert.Throws<ArgumentNullException>(() => onServer.SetFloat(null, 1f));
            Assert.Throws<ArgumentNullException>(() => onServer.SetInteger(null, 1));
            Assert.Throws<ArgumentNullException>(() => onServer.SetBool(null, true));
            Assert.Throws<ArgumentNullException>(() => onServer.GetFloat(null));
            Assert.Throws<ArgumentNullException>(() => onServer.GetInteger(null));
            Assert.Throws<ArgumentNullException>(() => onServer.GetBool(null));
            Assert.Throws<ArgumentNullException>(() => onServer.ResetTrigger(null));
        }

        [Test]
        public void ResetTriggerClearsTheAnimatorTriggerButKeepsTheCounterOnTheWire()
        {
            NetworkAnimator onServer = Instantiate();
            onServer.SetTrigger("Jump");

            onServer.ResetTrigger("Jump");

            Assert.IsFalse(onServer.Animator.GetBool("Jump"));
            Assert.AreEqual(1, onServer.State.Triggers[0]);
        }

        [Test]
        public void SetLayerWeightWritesTheLayerOfTheAnimator()
        {
            NetworkAnimator onServer = UnityEngine.Object.Instantiate(prefab).GetComponent<NetworkAnimator>();
            onServer.Animator.runtimeAnimatorController = TwoLayerController();
            onServer.Animator.Rebind();

            onServer.SetLayerWeight(1, 0.3f);

            Assert.AreEqual(0.3f, onServer.Animator.GetLayerWeight(1), 0.00001f);
        }

        [Test]
        public void SetLayerWeightOutsideTheLayersOfTheAnimatorThrows()
        {
            NetworkAnimator onServer = Instantiate();

            onServer.SetLayerWeight(0, 1f);

            Assert.Throws<ArgumentOutOfRangeException>(() => onServer.SetLayerWeight(-1, 1f));
            Assert.Throws<ArgumentOutOfRangeException>(() => onServer.SetLayerWeight(1, 1f));
        }

        [Test]
        public void ATimelinePlayDrivesTheServerAnimatorAndTheClientFollowsChangesAndRestarts()
        {
            UseTimelinePrefab();
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            NetworkAnimator onClient = Remote(client, onServer);
            Assert.AreSame(TimelineBehaviour.Timeline, onServer.Timeline);
            Assert.AreSame(TimelineBehaviour.Timeline, onClient.Timeline);

            onServer.Play("Base.Attack");
            onServer.Play("Upper.Wave");
            onServer.Animator.Update(0.2f);
            RunFrames(3);
            onClient.Animator.Update(0.2f);

            Assert.AreEqual(Animator.StringToHash("Base.Attack"), onServer.Animator.GetCurrentAnimatorStateInfo(0).fullPathHash);
            Assert.AreEqual(Animator.StringToHash("Base.Attack"), onClient.Animator.GetCurrentAnimatorStateInfo(0).fullPathHash);
            Assert.AreEqual(Animator.StringToHash("Upper.Wave"), onClient.Animator.GetCurrentAnimatorStateInfo(1).fullPathHash);
            Assert.AreEqual(unchecked((int)Fnv1a.Of("Base.Attack")), onServer.State.LayerStates[0]);
            Assert.AreEqual(1, onServer.State.LayerStarts[0]);
            Assert.AreEqual("Base.Attack", onServer.GetCurrentState());
            Assert.IsNull(onClient.GetCurrentState());

            onClient.Animator.Play("Base.Idle", 0, 0f);
            onClient.Animator.Update(0f);
            onServer.Play("Base.Attack");
            RunFrames(3);
            onClient.Animator.Update(0.2f);

            Assert.AreEqual(2, onClient.State.LayerStarts[0]);
            Assert.AreEqual(Animator.StringToHash("Base.Attack"), onClient.Animator.GetCurrentAnimatorStateInfo(0).fullPathHash);
            Assert.Throws<InvalidOperationException>(() => onClient.Play("Base.Attack"));
        }

        [Test]
        public void ALateClientStartsInTheTimelineStateThoughTheTimelineIsSetAfterTheAnimatorStarts()
        {
            UseTimelinePrefab();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            onServer.Play("Base.Attack");
            RunFrames(3);

            (NetworkManager late, ulong _) = Connect();
            Animator onLate = Remote(late, onServer).Animator;
            onLate.Update(0f);

            Assert.AreEqual(Animator.StringToHash("Base.Attack"), onLate.GetCurrentAnimatorStateInfo(0).fullPathHash);
        }

        [Test]
        public void TimelineEventsReachEveryBehaviourOfTheObjectOnTheServerOnly()
        {
            UseTimelinePrefab();
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);

            onServer.Play("Base.Attack");
            RunFrames(30);

            CollectionAssert.AreEqual(new[] { "Swing 0", "Hit 0" }, TimelineBehaviour.Fired);
            Assert.IsTrue(onServer.IsFinished());
            Assert.AreEqual(1f, onServer.GetNormalizedTime());
        }

        [Test]
        public void AHostSetsTheSameTimelineTwiceAndPlaysItOnce()
        {
            UseTimelinePrefab();
            var hostNetwork = new GameObject("HostNetwork").AddComponent<InMemoryNetworkTransport>();
            created.Add(hostNetwork.gameObject);
            NetworkManager host = CreateManager(hostNetwork, prefab);
            host.ServerManager.StartConnection(2);
            host.ClientManager.StartConnection("unused.invalid", 2);
            RunFrames(20);
            NetworkAnimator shared = Instantiate();
            host.ServerManager.Spawn(shared.GetComponent<NetworkObject>());
            shared.Play("Base.Attack");
            RunFrames(30);

            CollectionAssert.AreEqual(new[] { "Swing 0", "Hit 0" }, TimelineBehaviour.Fired);
        }

        [Test]
        public void TheTimelineAndOwnerAuthorityExcludeEachOther()
        {
            UseTimelinePrefab();
            NetworkAnimator onServer = Instantiate();
            onServer.Timeline = TimelineBehaviour.Timeline;

            Assert.Throws<InvalidOperationException>(() => onServer.OwnerAuthority = true);
            onServer.Timeline = null;
            onServer.OwnerAuthority = true;
            Assert.Throws<InvalidOperationException>(() => onServer.Timeline = TimelineBehaviour.Timeline);
            Assert.Throws<InvalidOperationException>(() => onServer.Play("Base.Attack"));
        }

        [Test]
        public void ATimelineWithALayerTheAnimatorDoesNotHaveThrows()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base.Idle", 1f, loop: true);
            timeline.AddState("Upper.Wave", 1f, loop: true, layer: 1);
            NetworkAnimator singleLayer = Instantiate();

            Assert.Throws<InvalidOperationException>(() => singleLayer.Timeline = timeline);
            Assert.IsNull(singleLayer.Timeline);
        }

        [Test]
        public void AClientReportsATimelineStateItsTimelineDoesNotHaveOnce()
        {
            UseTimelinePrefab();
            (NetworkManager client, ulong _) = Connect();
            NetworkAnimator onServer = Instantiate();
            server.ServerManager.Spawn(onServer.GetComponent<NetworkObject>());
            RunFrames(3);
            NetworkAnimator onClient = Remote(client, onServer);
            var other = new AnimatorTimeline();
            other.AddState("Base.Idle", 1f, loop: true);
            onClient.Timeline = other;

            LogAssert.Expect(LogType.Error, new Regex("received animator timeline state 0x[0-9A-F]{8}, but its Timeline has no state with that hash"));
            onServer.Play("Base.Attack");
            RunFrames(3);
            onServer.Play("Base.Attack");
            RunFrames(3);

            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(2, onClient.State.LayerStarts[0]);
        }

        private void UseTimelinePrefab()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base.Idle", 1f, loop: true);
            timeline.AddState("Base.Attack", 0.5f, loop: false, fade: 0.1f);
            timeline.AddEvent("Base.Attack", 0f, "Swing");
            timeline.AddEvent("Base.Attack", 0.5f, "Hit");
            timeline.AddState("Upper.Wave", 1f, loop: true, layer: 1);
            TimelineBehaviour.Timeline = timeline;

            AnimatorController controller = TwoLayerController();
            controller.layers[0].stateMachine.AddState("Attack");
            controller.layers[1].stateMachine.AddState("Wave");
            prefab = Animated("Timeline", controller);
            prefab.gameObject.AddComponent<TimelineBehaviour>();
            server.ServerManager.StopConnection();
            managers.Remove(server);
            server = CreateManager(network, prefab);
            server.ServerManager.StartConnection(1);
        }

        private static AnimatorController TwoLayerController()
        {
            AnimatorController controller = Controller(false);
            controller.AddLayer("Upper");
            return controller;
        }

        private static AnimatorController Controller(bool extraParameter)
        {
            var controller = new AnimatorController();
            controller.AddLayer("Base");
            controller.AddParameter("Speed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Count", AnimatorControllerParameterType.Int);
            controller.AddParameter("Running", AnimatorControllerParameterType.Bool);
            controller.AddParameter("Jump", AnimatorControllerParameterType.Trigger);
            if (extraParameter)
            {
                controller.AddParameter("Extra", AnimatorControllerParameterType.Float);
            }

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            UnityEditor.Animations.AnimatorState idle = machine.AddState("Idle");
            UnityEditor.Animations.AnimatorState run = machine.AddState("Run");
            machine.defaultState = idle;
            AnimatorStateTransition toRun = idle.AddTransition(run);
            toRun.AddCondition(AnimatorConditionMode.If, 0, "Running");
            toRun.hasExitTime = false;
            toRun.duration = 0;
            return controller;
        }

        private NetworkObject Animated(string name, AnimatorController controller)
        {
            NetworkObject networkObject = TestPrefabs.Create(name, PrefabId);
            networkObject.gameObject.AddComponent<NetworkAnimator>().Animator.runtimeAnimatorController = controller;
            return networkObject;
        }

        private NetworkAnimator Instantiate()
        {
            NetworkAnimator instance = UnityEngine.Object.Instantiate(prefab).GetComponent<NetworkAnimator>();
            instance.Animator.Rebind();
            return instance;
        }

        private (NetworkManager Manager, ulong PeerId) Connect(NetworkObject clientPrefab = null)
        {
            ulong peerId = 0;
            Action<ConnectionStateArgs> record = args => peerId = args.PeerId;
            server.ServerManager.OnRemoteConnectionState += record;
            NetworkManager client = CreateManager(network, clientPrefab ?? prefab);
            client.ClientManager.StartConnection("unused.invalid", 1);
            RunFrames(20);
            server.ServerManager.OnRemoteConnectionState -= record;
            Assert.AreEqual(ConnectionState.Started, client.ClientManager.State);
            return (client, peerId);
        }

        private static NetworkAnimator Remote(NetworkManager client, NetworkAnimator onServer) =>
            ((NetworkObject)client.ClientManager.Spawned[onServer.NetworkObject.ObjectId]).GetComponent<NetworkAnimator>();

        private NetworkManager CreateManager(NetworkTransport transport, NetworkObject registered)
        {
            var manager = new GameObject("NetworkManager").AddComponent<NetworkManager>();
            var serialized = new SerializedObject(manager);
            serialized.FindProperty("transport").objectReferenceValue = transport;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            manager.Registry = TestObjects.Registry();
            manager.Initialize();
            manager.FindServerSceneObjects = () => new List<NetworkObject>();
            manager.FindClientSceneObjects = () => new List<NetworkObject>();
            manager.Prefabs.Register(registered);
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
