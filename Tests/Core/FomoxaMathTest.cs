using System;
using System.Numerics;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class FomoxaMathTest
    {
        private const float Tolerance = 1e-5f;

        [Test]
        public void LerpClampsTheFactorToZeroAndOne()
        {
            Assert.AreEqual(2f, FomoxaMath.Lerp(2f, 4f, -1f));
            Assert.AreEqual(3f, FomoxaMath.Lerp(2f, 4f, 0.5f));
            Assert.AreEqual(4f, FomoxaMath.Lerp(2f, 4f, 2f));
            Assert.AreEqual(new Vector3(4f, 0f, 0f), FomoxaMath.Lerp(Vector3.Zero, new Vector3(4f, 0f, 0f), 3f));
            Assert.AreEqual(new Vector2(1f, 1f), FomoxaMath.Lerp(Vector2.Zero, new Vector2(2f, 2f), 0.5f));
        }

        [Test]
        public void MoveTowardsStepsByAtMostTheDistanceAndStopsAtTheTarget()
        {
            Assert.AreEqual(1.5f, FomoxaMath.MoveTowards(1f, 3f, 0.5f));
            Assert.AreEqual(0.5f, FomoxaMath.MoveTowards(1f, -3f, 0.5f));
            Assert.AreEqual(3f, FomoxaMath.MoveTowards(1f, 3f, 5f));
            Assert.AreEqual(new Vector3(0f, 1f, 0f), FomoxaMath.MoveTowards(Vector3.Zero, new Vector3(0f, 10f, 0f), 1f));
            Assert.AreEqual(new Vector2(3f, 4f), FomoxaMath.MoveTowards(Vector2.Zero, new Vector2(3f, 4f), 7f));
            Assert.AreEqual(Vector2.One, FomoxaMath.MoveTowards(Vector2.One, Vector2.One, 0f));
        }

        [Test]
        public void ClampLengthKeepsTheDirection()
        {
            Assert.AreEqual(new Vector3(0f, 0f, 2f), FomoxaMath.ClampLength(new Vector3(0f, 0f, 5f), 2f));
            Assert.AreEqual(new Vector2(3f, 4f), FomoxaMath.ClampLength(new Vector2(3f, 4f), 5f));
            Vector2 clamped = FomoxaMath.ClampLength(new Vector2(3f, 4f), 1f);
            Assert.AreEqual(0.6f, clamped.X, Tolerance);
            Assert.AreEqual(0.8f, clamped.Y, Tolerance);
        }

        [Test]
        public void SmoothDampFollowsTheCriticallyDampedSpring()
        {
            float velocity = 0f;
            float smoothTime = 0.5f;
            float deltaTime = 0.1f;
            float result = FomoxaMath.SmoothDamp(0f, 1f, ref velocity, smoothTime, float.MaxValue, deltaTime);
            float omega = 2f / smoothTime;
            float expected = 1f - (1f + omega * deltaTime) * MathF.Exp(-omega * deltaTime);
            float expectedVelocity = omega * omega * deltaTime * MathF.Exp(-omega * deltaTime);
            Assert.AreEqual(expected, result, Tolerance);
            Assert.AreEqual(expectedVelocity, velocity, Tolerance);
        }

        [Test]
        public void SmoothDampApproachesTheTargetWithoutOvershootFromRest()
        {
            Vector3 current = Vector3.Zero;
            Vector3 velocity = Vector3.Zero;
            var target = new Vector3(10f, 0f, 0f);
            for (int step = 0; step < 200; step++)
            {
                current = FomoxaMath.SmoothDamp(current, target, ref velocity, 0.3f, float.MaxValue, 1f / 60f);
                Assert.LessOrEqual(current.X, target.X + Tolerance);
            }

            Assert.AreEqual(target.X, current.X, 1e-3f);
        }

        [Test]
        public void SmoothDampLimitsTheOffsetByMaxSpeedTimesSmoothTime()
        {
            Vector2 velocity = Vector2.Zero;
            Vector2 result = FomoxaMath.SmoothDamp(new Vector2(100f, 0f), Vector2.Zero, ref velocity, 1f, 2f, 0f);
            Assert.AreEqual(new Vector2(100f, 0f), result);

            float scalarVelocity = 0f;
            float limited = FomoxaMath.SmoothDamp(100f, 0f, ref scalarVelocity, 1f, 2f, 1e-6f);
            Assert.AreEqual(2f, limited, 1e-3f);
        }

        [Test]
        public void SmoothDampWithoutSmoothTimeJumpsToTheTarget()
        {
            float velocity = 5f;
            Assert.AreEqual(3f, FomoxaMath.SmoothDamp(0f, 3f, ref velocity, 0f, 10f, 0.1f));
            Assert.AreEqual(0f, velocity);
        }

        [Test]
        public void YawPitchRollRoundTripsThroughTheNumericsConvention()
        {
            var angles = new[]
            {
                new Vector3(0.3f, -0.4f, 1.1f),
                new Vector3(-2.5f, 1.2f, -0.7f),
                new Vector3(3f, 0f, 0f),
                new Vector3(0f, 0f, -3f),
            };
            foreach (Vector3 angle in angles)
            {
                Quaternion rotation = Quaternion.CreateFromYawPitchRoll(angle.X, angle.Y, angle.Z);
                Vector3 read = FomoxaMath.ToYawPitchRoll(rotation);
                Assert.AreEqual(angle.X, read.X, 1e-4f);
                Assert.AreEqual(angle.Y, read.Y, 1e-4f);
                Assert.AreEqual(angle.Z, read.Z, 1e-4f);
            }
        }

        [Test]
        public void YawPitchRollAtAPoleKeepsTheRotation()
        {
            Quaternion rotation = Quaternion.CreateFromYawPitchRoll(0.5f, MathF.PI / 2f, 0.2f);
            Vector3 read = FomoxaMath.ToYawPitchRoll(rotation);
            Quaternion rebuilt = Quaternion.CreateFromYawPitchRoll(read.X, read.Y, read.Z);
            Assert.AreEqual(0f, read.Z);
            Assert.AreEqual(1f, MathF.Abs(Quaternion.Dot(rotation, rebuilt)), 1e-4f);
        }

        [Test]
        public void FromAngle2DTurnsAroundTheZAxis()
        {
            Vector3 turned = Vector3.Transform(Vector3.UnitX, FomoxaMath.FromAngle2D(MathF.PI / 2f));
            Assert.AreEqual(0f, turned.X, Tolerance);
            Assert.AreEqual(1f, turned.Y, Tolerance);
        }

        [Test]
        public void LookRotationTurnsUnitZToForwardAndUnitYTowardsUp()
        {
            var forward = new Vector3(1f, 0f, 1f);
            Quaternion rotation = FomoxaMath.LookRotation(forward, Vector3.UnitY);
            Vector3 turnedForward = Vector3.Transform(Vector3.UnitZ, rotation);
            Vector3 turnedUp = Vector3.Transform(Vector3.UnitY, rotation);
            AssertClose(Vector3.Normalize(forward), turnedForward);
            AssertClose(Vector3.UnitY, turnedUp);
        }

        [Test]
        public void LookRotationWithUpAlongForwardStillPointsForward()
        {
            Quaternion rotation = FomoxaMath.LookRotation(Vector3.UnitY, Vector3.UnitY);
            AssertClose(Vector3.UnitY, Vector3.Transform(Vector3.UnitZ, rotation));
            Assert.AreEqual(Quaternion.Identity, FomoxaMath.LookRotation(Vector3.Zero, Vector3.UnitY));
        }

        [Test]
        public void AnglesAreInRadians()
        {
            Assert.AreEqual(MathF.PI / 2f, FomoxaMath.Angle(Vector3.UnitX, Vector3.UnitY), Tolerance);
            Assert.AreEqual(0f, FomoxaMath.Angle(Vector3.Zero, Vector3.UnitY));
            Assert.AreEqual(MathF.PI / 2f, FomoxaMath.SignedAngle2D(Vector2.UnitX, Vector2.UnitY), Tolerance);
            Assert.AreEqual(-MathF.PI / 2f, FomoxaMath.SignedAngle2D(Vector2.UnitY, Vector2.UnitX), Tolerance);
            Assert.AreEqual(MathF.PI, FomoxaMath.DegreesToRadians(180f), Tolerance);
            Assert.AreEqual(90f, FomoxaMath.RadiansToDegrees(MathF.PI / 2f), 1e-4f);
        }

        [Test]
        public void SignTreatsZeroAsPositive()
        {
            Assert.AreEqual(1f, FomoxaMath.Sign(0f));
            Assert.AreEqual(1f, FomoxaMath.Sign(3f));
            Assert.AreEqual(-1f, FomoxaMath.Sign(-0.5f));
        }

        [Test]
        public void ApproximatelyUsesTheGivenTolerance()
        {
            Assert.IsTrue(FomoxaMath.Approximately(1f, 1.05f, 0.1f));
            Assert.IsFalse(FomoxaMath.Approximately(1f, 1.2f, 0.1f));
        }

        [Test]
        public void RepeatWrapsIntoTheHalfOpenRange()
        {
            Assert.AreEqual(1f, FomoxaMath.Repeat(5f, 2f), Tolerance);
            Assert.AreEqual(1.5f, FomoxaMath.Repeat(-0.5f, 2f), Tolerance);
            Assert.AreEqual(0f, FomoxaMath.Repeat(4f, 2f));
            Assert.Throws<ArgumentOutOfRangeException>(() => FomoxaMath.Repeat(1f, 0f));
        }

        [Test]
        public void VectorShapesConvertBetweenTwoAndThreeDimensions()
        {
            Assert.AreEqual(new Vector2(1f, 2f), FomoxaMath.XY(new Vector3(1f, 2f, 3f)));
            Assert.AreEqual(new Vector3(1f, 2f, 5f), FomoxaMath.WithZ(new Vector2(1f, 2f), 5f));
        }

        private static void AssertClose(Vector3 expected, Vector3 actual)
        {
            Assert.AreEqual(expected.X, actual.X, 1e-4f);
            Assert.AreEqual(expected.Y, actual.Y, 1e-4f);
            Assert.AreEqual(expected.Z, actual.Z, 1e-4f);
        }
    }
}
