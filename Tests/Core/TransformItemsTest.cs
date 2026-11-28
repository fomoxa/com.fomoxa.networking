using System;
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
        public void PositionAndRotationTakeSeventeenBytes()
        {
            var item = new byte[TransformItems.MaxLength];
            Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, 30f * MathF.PI / 180f);

            int length = TransformItems.Write(item, 0x0102_0304, 2, 7, PositionAndRotation, new Vector3(1.234f, 0f, -5.678f), yaw, Vector3.One);
            TransformItem read = ReadOnly(item.AsSpan(0, length));

            Assert.AreEqual(17, length);
            Assert.AreEqual(PositionAndRotation, item[6]);
            Assert.AreEqual(0x0102_0304u, read.ObjectId);
            Assert.AreEqual(2, read.BehaviourIndex);
            Assert.AreEqual(7, read.Generation);
            Assert.AreEqual(PositionAndRotation, read.Mask);
            Assert.AreEqual(new Vector3(1.23f, 0f, -5.68f), read.Position);
            Assert.Less(AngleDegrees(yaw, read.Rotation), 0.25);
        }

        [Test]
        public void AnAxisOutsideTheI16RangeOrNotFiniteIsWrittenAsF32()
        {
            var item = new byte[TransformItems.MaxLength];

            int length = TransformItems.Write(item, 1, 0, 0, SpawnTransform.PositionBit, new Vector3(400.125f, 327.67f, float.NaN), Quaternion.Identity, Vector3.One);
            TransformItem read = ReadOnly(item.AsSpan(0, length));

            Assert.AreEqual(7 + 4 + 2 + 4, length);
            Assert.AreEqual(SpawnTransform.PositionBit | (1 << 3) | (4 << 3), item[6]);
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
        public void ScaleHasItsOwnFlagByteAfterTheFlags()
        {
            var item = new byte[TransformItems.MaxLength];

            int length = TransformItems.Write(item, 1, 0, 0, SpawnTransform.ScaleBit, Vector3.Zero, Quaternion.Identity, new Vector3(1f, 500f, 2f));
            TransformItem read = ReadOnly(item.AsSpan(0, length));

            Assert.AreEqual(7 + 1 + 2 + 4 + 2, length);
            Assert.AreEqual(SpawnTransform.ScaleBit, item[6]);
            Assert.AreEqual(2, item[7]);
            Assert.AreEqual(new Vector3(1f, 500f, 2f), read.Scale);
            Assert.AreEqual(Vector3.Zero, read.Position);
            Assert.AreEqual(Quaternion.Identity, read.Rotation);
        }

        [Test]
        public void EveryAxisAndComponentGivesTheLongestItem()
        {
            var item = new byte[TransformItems.MaxLength];
            var far = new Vector3(1000f, -1000f, 1000f);

            int length = TransformItems.Write(item, 1, 0, 0, SpawnTransform.AllBits, far, Quaternion.Identity, far);

            Assert.AreEqual(TransformItems.MaxLength, length);
            Assert.AreEqual(36, length);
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
            byte[] reserved = (byte[])item.Clone();
            reserved[6] |= 0x40;
            var scale = new byte[TransformItems.MaxLength];
            int scaleLength = TransformItems.Write(scale, 1, 0, 0, SpawnTransform.ScaleBit, Vector3.Zero, Quaternion.Identity, new Vector3(2f, 2f, 2f));
            scale[7] |= 0x08;

            Assert.IsTrue(TransformItems.IsWellFormed(item));
            Assert.IsTrue(TransformItems.IsWellFormed(ReadOnlySpan<byte>.Empty));
            Assert.IsFalse(TransformItems.IsWellFormed(reserved));
            Assert.IsFalse(TransformItems.IsWellFormed(item.AsSpan(0, item.Length - 1)));
            Assert.IsFalse(TransformItems.IsWellFormed(item.AsSpan(0, 6)));
            Assert.IsFalse(TransformItems.IsWellFormed(scale.AsSpan(0, scaleLength)));
        }

        [Test]
        public void FramesOfAPeerSplitAtItsBudgetAndEveryFrameCarriesTheTick()
        {
            var sent = new List<(ulong PeerId, byte[] Payload)>();
            var frames = new TransformFrames(TransformFrameNetAdapter.Instance, peerId => peerId == 1 ? 100 : 1200, (peerId, payload) => sent.Add((peerId, payload.ToArray())));
            frames.Begin(7);
            for (uint objectId = 1; objectId <= 10; objectId++)
            {
                frames.SetItem(objectId, 0, 0, PositionAndRotation, new Vector3(objectId, 0f, 0f), Quaternion.Identity, Vector3.One);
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
                while (TransformItems.TryRead(frame.Data.Span, ref offset, out TransformItem item))
                {
                    objectIds.Add(item.ObjectId);
                    Assert.AreEqual(new Vector3(item.ObjectId, 0f, 0f), item.Position);
                }

                Assert.AreEqual(frame.Data.Length, offset);
            }

            Assert.AreEqual(3, framesOfPeer1);
            Assert.AreEqual(4, sent.Count);
            CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, perPeer[1]);
            CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }, perPeer[2]);
        }

        private static TransformItem ReadOnly(ReadOnlySpan<byte> data)
        {
            int offset = 0;
            Assert.IsTrue(TransformItems.TryRead(data, ref offset, out TransformItem item));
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
