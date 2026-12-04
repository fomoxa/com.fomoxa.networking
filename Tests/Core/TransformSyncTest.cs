using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using BundleFixture;
using Fomoxa.Networking.Objects;
using Fomoxa.Networking.Sessions;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class TransformSyncTest
    {
        private static readonly TransformSyncSettings Defaults = new TransformSyncSettings(true, true, false, 0.01f, 0.1f, 0.01f);

        [Test]
        public void AMoveBelowTheThresholdWaitsForTheSettle()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.None, sync.Sample(1, new Vector3(0.005f, 0, 0), Quaternion.Identity, Vector3.One, out byte moving, out _));
            Assert.AreEqual(0, moving);
            Assert.AreEqual(TransformSend.Settle, sync.Sample(2, new Vector3(0.005f, 0, 0), Quaternion.Identity, Vector3.One, out byte settled, out _));
            Assert.AreEqual(SpawnTransform.PositionBit | SpawnTransform.RotationBit, settled);
            Assert.AreEqual(TransformSend.None, sync.Sample(3, new Vector3(0.005f, 0, 0), Quaternion.Identity, Vector3.One, out _, out _));
        }

        [Test]
        public void AMoveAboveTheThresholdSendsOnlyTheChangedPart()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.Update, sync.Sample(1, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, out byte mask, out _));

            Assert.AreEqual(SpawnTransform.PositionBit, mask);
        }

        [Test]
        public void TheRotationThresholdUsesTheAngleOfUnity()
        {
            Quaternion small = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.05f * MathF.PI / 180f);
            Quaternion large = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.2f * MathF.PI / 180f);
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.None, sync.Sample(1, Vector3.Zero, small, Vector3.One, out _, out _));
            Assert.AreEqual(TransformSend.Update, sync.Sample(2, Vector3.Zero, large, Vector3.One, out byte mask, out _));
            Assert.AreEqual(SpawnTransform.RotationBit, mask);
            Assert.AreEqual(10f, TransformSync.Angle(Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 10f * MathF.PI / 180f)), 0.001f);
            Assert.AreEqual(0f, TransformSync.Angle(Quaternion.Identity, Quaternion.CreateFromAxisAngle(Vector3.UnitY, 0.01f * MathF.PI / 180f)));
        }

        [Test]
        public void NewSettingsApplyToTheNextSample()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);
            sync.Settings = new TransformSyncSettings(false, true, false, 0.01f, 0.1f, 0.01f);

            Assert.AreEqual(TransformSend.None, sync.Sample(1, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, out _, out _));
            Assert.AreEqual(SpawnTransform.RotationBit, sync.SelectedMask);
        }

        [Test]
        public void TeleportBeforeTheServerSpawnDoesNothing()
        {
            var sync = new TransformSync(Defaults);

            sync.Teleport();

            Assert.AreEqual(0, sync.Generation);
            Assert.IsFalse(sync.SettlePending);
        }

        [Test]
        public void OnlyChangedPositionAxesAreSentAndEachIsHeldForTwoTicksAfterItsLastChange()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.Update, sync.Sample(1, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, out byte firstMask, out byte first));
            Assert.AreEqual(TransformSend.Update, sync.Sample(2, new Vector3(1, 1, 0), Quaternion.Identity, Vector3.One, out _, out byte second));
            Assert.AreEqual(TransformSend.Update, sync.Sample(3, new Vector3(1, 2, 0), Quaternion.Identity, Vector3.One, out _, out byte third));
            Assert.AreEqual(TransformSend.Update, sync.Sample(4, new Vector3(1, 3, 0), Quaternion.Identity, Vector3.One, out _, out byte fourth));
            Assert.AreEqual(TransformSend.Update, sync.Sample(5, new Vector3(1, 4, 0), Quaternion.Identity, Vector3.One, out _, out byte fifth));

            Assert.AreEqual(SpawnTransform.PositionBit, firstMask);
            Assert.AreEqual(1, first);
            Assert.AreEqual(3, second);
            Assert.AreEqual(3, third);
            Assert.AreEqual(2, fourth);
            Assert.AreEqual(2, fifth);
        }

        [Test]
        public void AnAxisIsChangedOnlyWhenItsValueOnTheWireDiffersFromTheLastWrittenOne()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.Update, sync.Sample(1, new Vector3(0.004f, 0.02f, 0), Quaternion.Identity, Vector3.One, out _, out byte first));
            Assert.AreEqual(TransformSend.None, sync.Sample(10, new Vector3(0.008f, 0.02f, 0), Quaternion.Identity, Vector3.One, out _, out _));
            Assert.AreEqual(TransformSend.Update, sync.Sample(11, new Vector3(0.012f, 0.02f, 0), Quaternion.Identity, Vector3.One, out _, out byte second));

            Assert.AreEqual(2, first);
            Assert.AreEqual(1, second);
        }

        [Test]
        public void AMoveAboveTheThresholdWithNoAxisChangedOnTheWireSendsNoPosition()
        {
            var sync = new TransformSync(new TransformSyncSettings(true, false, false, 0.001f, 0.1f, 0.01f));
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(TransformSend.None, sync.Sample(1, new Vector3(0.004f, 0.004f, 0.004f), Quaternion.Identity, Vector3.One, out byte mask, out byte axes));
            Assert.AreEqual(0, mask);
            Assert.AreEqual(0, axes);
        }

        [Test]
        public void ASettleForgetsTheHeldAxes()
        {
            var sync = new TransformSync(Defaults);
            sync.CaptureSpawn(Vector3.Zero, Quaternion.Identity, Vector3.One);
            sync.Sample(1, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, out _, out _);

            Assert.AreEqual(TransformSend.Settle, sync.Sample(2, new Vector3(1, 0, 0), Quaternion.Identity, Vector3.One, out _, out _));
            Assert.AreEqual(TransformSend.Update, sync.Sample(3, new Vector3(1, 1, 0), Quaternion.Identity, Vector3.One, out _, out byte axes));
            Assert.AreEqual(2, axes);
        }

        [Test]
        public void AnAbsentAxisKeepsTheValueTheClientLastReceived()
        {
            var world = new ClientEntitiesTest.World();
            var onClient = new Mover("client", world.ClientCalls);
            world.Backend.CreateBehaviour = () => onClient;
            var onServer = new Mover("server", world.ServerCalls) { Position = new Vector3(1, 2, 3) };
            world.Server.Spawn(world.Served(onServer), 0);
            world.Run(10);
            world.Server.SyncTransforms(1);
            world.Run(5);

            onServer.Position = new Vector3(4, 2, 3);
            world.Server.SyncTransforms(2);
            world.Run(5);
            for (uint tick = 3; tick <= 6; tick++)
            {
                onServer.Position = new Vector3(4, tick, 3);
                world.Server.SyncTransforms(tick);
                world.Run(5);
            }

            Assert.AreEqual(6, onClient.Received.Count);
            AssertSample(onClient.Received[1], 2, SpawnTransform.PositionBit, new Vector3(4, 2, 3), false, 0);
            for (int index = 2; index < 6; index++)
            {
                AssertSample(onClient.Received[index], (uint)(index + 1), SpawnTransform.PositionBit, new Vector3(4, index + 1, 3), false, 0);
            }
        }

        [Test]
        public void TheServerSendsASettleAfterSpawnThenUpdatesAndTheClientReceivesThem()
        {
            var world = new ClientEntitiesTest.World();
            var onClient = new Mover("client", world.ClientCalls);
            world.Backend.CreateBehaviour = () => onClient;
            var onServer = new Mover("server", world.ServerCalls) { Position = new Vector3(1, 0, 0) };
            world.Server.Spawn(world.Served(onServer), 0);
            world.Run(10);

            Assert.AreEqual(1, onClient.Resets);

            world.Server.SyncTransforms(1);
            world.Run(5);
            onServer.Position = new Vector3(2, 0, 0);
            world.Server.SyncTransforms(2);
            world.Run(5);
            world.Server.SyncTransforms(3);
            world.Run(5);

            Assert.AreEqual(3, onClient.Received.Count);
            AssertSample(onClient.Received[0], 1, SpawnTransform.PositionBit | SpawnTransform.RotationBit, new Vector3(1, 0, 0), true, 0);
            AssertSample(onClient.Received[1], 2, SpawnTransform.PositionBit, new Vector3(2, 0, 0), false, 0);
            AssertSample(onClient.Received[2], 3, SpawnTransform.PositionBit | SpawnTransform.RotationBit, new Vector3(2, 0, 0), true, 0);
        }

        [Test]
        public void TeleportOnTheServerSendsASettleOfTheNextGeneration()
        {
            var world = new ClientEntitiesTest.World();
            var onClient = new Mover("client", world.ClientCalls);
            world.Backend.CreateBehaviour = () => onClient;
            var onServer = new Mover("server", world.ServerCalls);
            world.Server.Spawn(world.Served(onServer), 0);
            world.Run(10);
            world.Server.SyncTransforms(1);
            world.Run(5);

            onServer.Position = new Vector3(50, 0, 0);
            onServer.Sync.Teleport();
            world.Server.SyncTransforms(2);
            world.Run(5);

            Assert.AreEqual(1, onServer.Sync.Generation);
            AssertSample(onClient.Received[onClient.Received.Count - 1], 2, SpawnTransform.PositionBit | SpawnTransform.RotationBit, new Vector3(50, 0, 0), true, 1);
        }

        [Test]
        public void SetParentSendsASettleOfTheNextGenerationAfterTheParentChange()
        {
            var world = new ClientEntitiesTest.World();
            var onClient = new Mover("client", world.ClientCalls);
            int created = 0;
            world.Backend.CreateBehaviour = () => created++ == 0 ? new ClientEntitiesTest.RecordingBehaviour("parent", world.ClientCalls) : onClient;
            ClientEntitiesTest.FakeEntity parent = world.Served();
            var onServer = new Mover("server", world.ServerCalls) { Position = new Vector3(3, 0, 0) };
            ClientEntitiesTest.FakeEntity child = world.Served(onServer);
            world.Server.Spawn(parent, 0);
            world.Server.Spawn(child, 0);
            world.Run(10);
            world.Server.SyncTransforms(1);
            world.Run(5);

            onServer.Position = new Vector3(1, 0, 0);
            Assert.IsTrue(world.Server.SetParent(child, parent, true));
            world.Server.SyncTransforms(2);
            world.Run(5);

            Assert.AreEqual(1, onServer.Sync.Generation);
            AssertSample(onClient.Received[onClient.Received.Count - 1], 2, SpawnTransform.PositionBit | SpawnTransform.RotationBit, new Vector3(1, 0, 0), true, 1);
            Assert.AreSame(world.Backend.Created[0], world.Backend.Parents.Single().Parent);
            Assert.AreSame(world.Backend.Created[1], world.Backend.Parents.Single().Entity);
        }

        [Test]
        public void EveryMovedObjectOfATickArrivesWithTheTickOfItsFrame()
        {
            var world = new ClientEntitiesTest.World();
            var clients = new List<Mover>();
            world.Backend.CreateBehaviour = () =>
            {
                var mover = new Mover("client", world.ClientCalls);
                clients.Add(mover);
                return mover;
            };
            var servers = new List<Mover>();
            for (int index = 0; index < 3; index++)
            {
                var onServer = new Mover("server", world.ServerCalls);
                servers.Add(onServer);
                world.Server.Spawn(world.Served(onServer), 0);
            }

            world.Run(10);
            world.Server.SyncTransforms(1);
            world.Run(5);
            for (int index = 0; index < servers.Count; index++)
            {
                servers[index].Position = new Vector3(index + 0.25f, -2.5f, 1000.5f);
            }

            world.Server.SyncTransforms(2);
            world.Run(5);

            Assert.AreEqual(3, clients.Count);
            for (int index = 0; index < clients.Count; index++)
            {
                AssertSample(clients[index].Received[clients[index].Received.Count - 1], 2, SpawnTransform.PositionBit, new Vector3(index + 0.25f, -2.5f, 1000.5f), false, 0);
            }
        }

        [Test]
        public void AFrameWithAMalformedItemIsDroppedBeforeAnyItemIsApplied()
        {
            var world = new ClientEntitiesTest.World();
            var dropped = new List<ReceiveDroppedArgs>();
            world.ClientSession.OnReceiveDropped += dropped.Add;
            var onClient = new Mover("client", world.ClientCalls);
            world.Backend.CreateBehaviour = () => onClient;
            var onServer = new Mover("server", world.ServerCalls);
            ClientEntitiesTest.FakeEntity entity = world.Served(onServer);
            world.Server.Spawn(entity, 0);
            world.Run(10);
            world.Server.SyncTransforms(1);
            world.Run(5);
            int received = onClient.Received.Count;
            uint objectId = entity.Record.ObjectId;
            byte[] valid = TestObjects.PositionItem(objectId, 0, 0, 9f, 0f, 0f);
            byte[] malformed = TestObjects.PositionItem(objectId, 0, 0, 8f, 0f, 0f);
            malformed[5] |= 0x80;
            var data = new byte[valid.Length + malformed.Length];
            valid.CopyTo(data, 0);
            malformed.CopyTo(data, valid.Length);

            world.ServerSession.Send(world.ServerObjects.ObserversOf(objectId)[0], TestObjects.TransformFrameId, TestObjects.TransformFrame(50, data));
            world.Run(5);

            Assert.AreEqual(received, onClient.Received.Count);
            Assert.AreEqual(1, dropped.Count);
            Assert.AreEqual(8 + data.Length, dropped[0].FrameLength);
        }

        private static void AssertSample(TransformSample sample, uint tick, int mask, Vector3 position, bool settle, byte generation)
        {
            Assert.AreEqual(tick, sample.Tick);
            Assert.AreEqual(mask, sample.Mask);
            Assert.AreEqual(position, sample.LocalPosition);
            Assert.AreEqual(settle, sample.Settle);
            Assert.AreEqual(generation, sample.Generation);
        }

        private sealed class Mover : ClientEntitiesTest.RecordingBehaviour, ITransformSource, ITransformReceiver
        {
            public Mover(string name, List<string> calls)
                : base(name, calls)
            {
                Sync = new TransformSync(Defaults);
                SyncTransform(Sync, this, this);
            }

            public TransformSync Sync { get; }

            public Vector3 Position { get; set; }

            public List<TransformSample> Received { get; } = new List<TransformSample>();

            public int Resets { get; private set; }

            public void ReadLocal(out Vector3 localPosition, out Quaternion localRotation, out Vector3 localScale)
            {
                localPosition = Position;
                localRotation = Quaternion.Identity;
                localScale = Vector3.One;
            }

            public void ResetReceive() => Resets++;

            public void Receive(in TransformSample sample) => Received.Add(sample);
        }
    }
}
