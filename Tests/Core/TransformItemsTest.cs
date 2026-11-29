using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using BundleFixture;
using Fomoxa.Networking.Messaging;
using Fomoxa.Networking.Objects;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class TransformItemsTest
    {
        private const byte PositionAndRotation = SpawnTransform.PositionBit | SpawnTransform.RotationBit;

        [Test]
        public void PositionAndRotationOfTheNextObjectTakeThirteenBytes()
        {
            Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * MathF.PI / 180f);

            byte[] item = Item(4, 5, 0, 0, PositionAndRotation, TransformItems.AllAxes, new Vector3(1.234f, 0f, -5.678f), yaw, Vector3.One);
            TransformItem read = ReadOnly(item, 4);

            Assert.AreEqual(13, item.Length);
            Assert.AreEqual(1, item[0]);
            Assert.AreEqual(PositionAndRotation, item[1]);
            Assert.AreEqual(TransformItems.AllAxes, item[2]);
            Assert.AreEqual(5u, read.ObjectId);
            Assert.AreEqual(0, read.BehaviourIndex);
            Assert.AreEqual(0, read.Generation);
            Assert.AreEqual(PositionAndRotation, read.Mask);
            Assert.AreEqual(TransformItems.AllAxes, read.PositionAxes);
            Assert.AreEqual(new Vector3(1.23f, 0f, -5.68f), read.Position);
            Assert.Less(AngleDegrees(yaw, read.Rotation), 0.25);
        }

        [Test]
        public void BehaviourIndexAndGenerationAreWrittenOnlyWhenNotZero()
        {
            byte[] item = Item(0, 1, 2, 7, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One);
            TransformItem read = ReadOnly(item, 0);

            Assert.AreEqual(1 + 1 + 2 + 4, item.Length);
            Assert.AreEqual(SpawnTransform.RotationBit | 0x08 | 0x10, item[1]);
            Assert.AreEqual(2, item[2]);
            Assert.AreEqual(7, item[3]);
            Assert.AreEqual(2, read.BehaviourIndex);
            Assert.AreEqual(7, read.Generation);
            Assert.AreEqual(1 + 1 + 1 + 4, Item(0, 1, 2, 0, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One).Length);
            Assert.AreEqual(1 + 1 + 1 + 4, Item(0, 1, 0, 7, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One).Length);
        }

        [Test]
        public void AnIdStepOfZeroCarriesTheWholeObjectIdWhenTheStepIsZeroOrAbove255()
        {
            Assert.AreEqual(1, TransformItems.IdLength(10, 265));
            Assert.AreEqual(5, TransformItems.IdLength(10, 266));
            Assert.AreEqual(5, TransformItems.IdLength(10, 10));
            Assert.AreEqual(1, TransformItems.IdLength(0, 255));
            Assert.AreEqual(5, TransformItems.IdLength(0, 256));

            byte[] far = Item(10, 0x0102_0304, 0, 0, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One);
            byte[] same = Item(10, 10, 1, 0, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One);

            Assert.AreEqual(0, far[0]);
            Assert.AreEqual(0x0102_0304u, BinaryPrimitives.ReadUInt32LittleEndian(far.AsSpan(1)));
            Assert.AreEqual(0x0102_0304u, ReadOnly(far, 10).ObjectId);
            Assert.AreEqual(0, same[0]);
            Assert.AreEqual(10u, ReadOnly(same, 10).ObjectId);
            Assert.AreEqual(265u, ReadOnly(Item(10, 265, 0, 0, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One), 10).ObjectId);
        }

        [Test]
        public void OnlyThePresentPositionAxesAreWritten()
        {
            byte[] item = Item(0, 1, 0, 0, SpawnTransform.PositionBit, 2, new Vector3(9f, 1.5f, 9f), Quaternion.Identity, Vector3.One);
            TransformItem read = ReadOnly(item, 0);

            Assert.AreEqual(1 + 1 + 1 + 2, item.Length);
            Assert.AreEqual(2, item[2]);
            Assert.AreEqual(2, read.PositionAxes);
            Assert.AreEqual(1.5f, read.Position.Y);
            Assert.AreEqual(new Vector3(7f, 1.5f, 8f), TransformItems.WithAxes(read.PositionAxes, read.Position, new Vector3(7f, 0f, 8f)));
        }

        [Test]
        public void AnAxisOutsideTheI16RangeOrNotFiniteIsWrittenAsF32()
        {
            byte[] item = Item(0, 1, 0, 0, SpawnTransform.PositionBit, TransformItems.AllAxes, new Vector3(400.125f, 327.67f, float.NaN), Quaternion.Identity, Vector3.One);
            TransformItem read = ReadOnly(item, 0);

            Assert.AreEqual(1 + 1 + 1 + 4 + 2 + 4, item.Length);
            Assert.AreEqual(TransformItems.AllAxes | (1 << 3) | (4 << 3), item[2]);
            Assert.AreEqual(400.125f, read.Position.X);
            Assert.AreEqual(327.67f, read.Position.Y, 0.0001f);
            Assert.IsNaN(read.Position.Z);
        }

        [Test]
        public void TheLargestI16AxisStaysI16AndTheNextStepIsF32()
        {
            Assert.IsTrue(TransformItems.TryQuantize(327.67f, out short largest));
            Assert.AreEqual(short.MaxValue, largest);
            Assert.IsTrue(TransformItems.TryQuantize(-327.67f, out short smallest));
            Assert.AreEqual(-short.MaxValue, smallest);
            Assert.IsFalse(TransformItems.TryQuantize(327.68f, out _));
            Assert.IsFalse(TransformItems.TryQuantize(float.PositiveInfinity, out _));
        }

        [Test]
        public void TwoValuesAreTheSameOnTheWireWhenTheyRoundToTheSameI16OrHaveTheSameF32Bits()
        {
            Assert.IsTrue(TransformItems.SameOnWire(1.004f, 0.996f));
            Assert.IsFalse(TransformItems.SameOnWire(1.004f, 1.006f));
            Assert.IsTrue(TransformItems.SameOnWire(500f, 500f));
            Assert.IsFalse(TransformItems.SameOnWire(500f, 500.001f));
            Assert.IsFalse(TransformItems.SameOnWire(327.67f, 327.68f));
            Assert.IsTrue(TransformItems.SameOnWire(float.NaN, float.NaN));
        }

        [Test]
        public void ScaleHasItsOwnFlagByteAfterThePositionAxes()
        {
            byte[] item = Item(0, 1, 0, 0, SpawnTransform.PositionBit | SpawnTransform.ScaleBit, 4, new Vector3(0f, 0f, 3f), Quaternion.Identity, new Vector3(1f, 500f, 2f));
            TransformItem read = ReadOnly(item, 0);

            Assert.AreEqual(1 + 1 + 1 + 1 + 2 + 2 + 4 + 2, item.Length);
            Assert.AreEqual(4, item[2]);
            Assert.AreEqual(2, item[3]);
            Assert.AreEqual(3f, read.Position.Z);
            Assert.AreEqual(new Vector3(1f, 500f, 2f), read.Scale);
            Assert.AreEqual(Quaternion.Identity, read.Rotation);
        }

        [Test]
        public void EveryFieldAxisAndComponentGivesTheLongestItem()
        {
            var far = new Vector3(1000f, -1000f, 1000f);

            byte[] item = Item(0, 0x0102_0304, 3, 4, SpawnTransform.AllBits, TransformItems.AllAxes, far, Quaternion.Identity, far);

            Assert.AreEqual(TransformItems.MaxLength, item.Length);
            Assert.AreEqual(38, item.Length);
        }

        [Test]
        public void RotationRoundTripsWithinAQuarterOfADegreeWhicheverComponentIsLargest()
        {
            var random = new Random(335);
            double worst = 0.0;
            for (int index = 0; index < 20000; index++)
            {
                var rotation = Quaternion.Normalize(new Quaternion(Signed(random), Signed(random), Signed(random), Signed(random)));
                Quaternion read = TransformItems.UnpackRotation(TransformItems.PackRotation(rotation));
                worst = Math.Max(worst, AngleDegrees(rotation, read));
                Assert.AreEqual(1f, read.Length(), 0.0001f);
            }

            foreach (Quaternion axis in new[] { new Quaternion(1f, 0f, 0f, 0f), new Quaternion(0f, -1f, 0f, 0f), new Quaternion(0f, 0f, 1f, 0f), new Quaternion(0f, 0f, 0f, -1f) })
            {
                Assert.AreEqual(0.0, AngleDegrees(axis, TransformItems.UnpackRotation(TransformItems.PackRotation(axis))), 0.0001);
            }

            Assert.Less(worst, 0.25);
            TestContext.WriteLine($"largest rotation error {worst:F4} degrees");
        }

        [Test]
        public void AZeroOrInfiniteQuaternionIsSentAsIdentity()
        {
            Assert.AreEqual(Quaternion.Identity, TransformItems.UnpackRotation(TransformItems.PackRotation(new Quaternion(0f, 0f, 0f, 0f))));
            Assert.AreEqual(Quaternion.Identity, TransformItems.UnpackRotation(TransformItems.PackRotation(new Quaternion(float.PositiveInfinity, 0f, 0f, 1f))));
        }

        [Test]
        public void ReservedBitsOrATruncatedItemAreNotWellFormed()
        {
            byte[] item = TestObjects.PositionItem(1, 0, 0, 1f, 2f, 3f);
            byte[] reservedFlags = (byte[])item.Clone();
            reservedFlags[5] |= 0x20;
            byte[] reservedAxes = (byte[])item.Clone();
            reservedAxes[6] |= 0x40;
            byte[] absentFloat = Item(0, 1, 0, 0, SpawnTransform.PositionBit, 1, new Vector3(1f, 0f, 0f), Quaternion.Identity, Vector3.One);
            absentFloat[2] |= 2 << 3;
            byte[] scale = Item(0, 1, 0, 0, SpawnTransform.ScaleBit, 0, Vector3.Zero, Quaternion.Identity, new Vector3(2f, 2f, 2f));
            scale[2] |= 0x08;
            byte[] missingGeneration = Item(0, 1, 0, 0, SpawnTransform.RotationBit, 0, Vector3.Zero, Quaternion.Identity, Vector3.One);
            missingGeneration[1] |= 0x10;

            Assert.IsTrue(TransformItems.IsWellFormed(item));
            Assert.IsTrue(TransformItems.IsWellFormed(ReadOnlySpan<byte>.Empty));
            Assert.IsFalse(TransformItems.IsWellFormed(reservedFlags));
            Assert.IsFalse(TransformItems.IsWellFormed(reservedAxes));
            Assert.IsFalse(TransformItems.IsWellFormed(absentFloat));
            Assert.IsFalse(TransformItems.IsWellFormed(scale));
            Assert.IsFalse(TransformItems.IsWellFormed(missingGeneration));
            Assert.IsFalse(TransformItems.IsWellFormed(item.AsSpan(0, item.Length - 1)));
            Assert.IsFalse(TransformItems.IsWellFormed(item.AsSpan(0, 3)));
            Assert.IsFalse(TransformItems.IsWellFormed(new byte[] { 1 }));
        }

        [Test]
        public void FramesOfAPeerAreSortedByObjectIdSplitAtItsBudgetAndEachFrameStepsFromZero()
        {
            var sent = new List<(ulong PeerId, byte[] Payload)>();
            var frames = new TransformFrames(TransformFrameNetAdapter.Instance, peerId => peerId == 1 ? 100 : 1200, (peerId, payload) => sent.Add((peerId, payload.ToArray())));
            frames.Begin(7);
            for (uint objectId = 1009; objectId >= 1000; objectId--)
            {
                frames.SetItem(objectId, 0, 0, PositionAndRotation, TransformItems.AllAxes, new Vector3(objectId - 1000, 0f, 0f), Quaternion.Identity, Vector3.One);
                frames.AddTo(1);
                frames.AddTo(2);
            }

            frames.Flush();
            frames.Flush();

            Assert.AreEqual(69, TransformFrames.DataLimit(100));
            var perPeer = new Dictionary<ulong, List<uint>>();
            int framesOfPeer1 = 0;
            foreach ((ulong peerId, byte[] payload) in sent)
            {
                var frame = new TransformFrame();
                TransformFrameNetAdapter.Instance.Decode(payload, ref frame);
                Assert.AreEqual(7u, frame.Tick);
                Assert.AreEqual(0, frame.Items.Span[0]);
                if (peerId == 1)
                {
                    framesOfPeer1++;
                    Assert.LessOrEqual(payload.Length + 11 + 4 + 8, 100);
                }

                if (!perPeer.TryGetValue(peerId, out List<uint> objectIds))
                {
                    objectIds = new List<uint>();
                    perPeer[peerId] = objectIds;
                }

                int offset = 0;
                uint previousObjectId = 0;
                while (TransformItems.TryRead(frame.Items.Span, ref offset, ref previousObjectId, out TransformItem item))
                {
                    objectIds.Add(item.ObjectId);
                    Assert.AreEqual(new Vector3(item.ObjectId - 1000, 0f, 0f), item.Position);
                }

                Assert.AreEqual(frame.Items.Length, offset);
            }

            var ascending = new uint[] { 1000, 1001, 1002, 1003, 1004, 1005, 1006, 1007, 1008, 1009 };
            Assert.AreEqual(2, framesOfPeer1);
            Assert.AreEqual(3, sent.Count);
            CollectionAssert.AreEqual(ascending, perPeer[1]);
            CollectionAssert.AreEqual(ascending, perPeer[2]);
        }

        private static byte[] Item(uint previousObjectId, uint objectId, byte behaviourIndex, byte generation, byte mask, byte positionAxes, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var item = new byte[TransformItems.MaxLength];
            int length = TransformItems.WriteId(item, previousObjectId, objectId);
            length += TransformItems.WriteBody(item.AsSpan(length), behaviourIndex, generation, mask, positionAxes, position, rotation, scale);
            return item.AsSpan(0, length).ToArray();
        }

        private static TransformItem ReadOnly(ReadOnlySpan<byte> data, uint previousObjectId)
        {
            int offset = 0;
            Assert.IsTrue(TransformItems.TryRead(data, ref offset, ref previousObjectId, out TransformItem item));
            Assert.AreEqual(data.Length, offset);
            return item;
        }

        private static double AngleDegrees(Quaternion first, Quaternion second)
        {
            double dot = Math.Abs(((double)first.X * second.X) + ((double)first.Y * second.Y) + ((double)first.Z * second.Z) + ((double)first.W * second.W));
            double lengths = Math.Sqrt((((double)first.X * first.X) + ((double)first.Y * first.Y) + ((double)first.Z * first.Z) + ((double)first.W * first.W))
                * (((double)second.X * second.X) + ((double)second.Y * second.Y) + ((double)second.Z * second.Z) + ((double)second.W * second.W)));
            return 2.0 * Math.Acos(Math.Min(dot / lengths, 1.0)) * 180.0 / Math.PI;
        }

        private static float Signed(Random random) => (float)((random.NextDouble() * 2.0) - 1.0);
    }
}
