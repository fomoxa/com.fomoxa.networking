using System;
using System.Numerics;

namespace Fomoxa.Networking
{
    public static class FomoxaMath
    {
        private const float DegreesPerRadian = 180f / MathF.PI;
        private const float ParallelTolerance = 1e-6f;

        public static Vector2 XY(Vector3 value) => new Vector2(value.X, value.Y);

        public static Vector3 WithZ(Vector2 value, float z) => new Vector3(value.X, value.Y, z);

        public static float Lerp(float from, float to, float t) => from + (to - from) * Clamp01(t);

        public static Vector2 Lerp(Vector2 from, Vector2 to, float t) => Vector2.Lerp(from, to, Clamp01(t));

        public static Vector3 Lerp(Vector3 from, Vector3 to, float t) => Vector3.Lerp(from, to, Clamp01(t));

        public static float MoveTowards(float current, float target, float maxDistance)
        {
            float difference = target - current;
            return MathF.Abs(difference) <= maxDistance ? target : current + MathF.Sign(difference) * maxDistance;
        }

        public static Vector2 MoveTowards(Vector2 current, Vector2 target, float maxDistance)
        {
            Vector2 difference = target - current;
            float distance = difference.Length();
            return distance <= maxDistance || distance == 0f ? target : current + difference * (maxDistance / distance);
        }

        public static Vector3 MoveTowards(Vector3 current, Vector3 target, float maxDistance)
        {
            Vector3 difference = target - current;
            float distance = difference.Length();
            return distance <= maxDistance || distance == 0f ? target : current + difference * (maxDistance / distance);
        }

        public static Vector2 ClampLength(Vector2 value, float maxLength)
        {
            float length = value.Length();
            return length <= maxLength ? value : value * (maxLength / length);
        }

        public static Vector3 ClampLength(Vector3 value, float maxLength)
        {
            float length = value.Length();
            return length <= maxLength ? value : value * (maxLength / length);
        }

        public static float SmoothDamp(float current, float target, ref float velocity, float smoothTime, float maxSpeed, float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return current;
            }

            if (smoothTime <= 0f)
            {
                velocity = 0f;
                return target;
            }

            float omega = 2f / smoothTime;
            float maxOffset = maxSpeed * smoothTime;
            float offset = Math.Clamp(current - target, -maxOffset, maxOffset);
            float decay = MathF.Exp(-omega * deltaTime);
            float drift = (velocity + omega * offset) * deltaTime;
            velocity = (velocity - omega * drift) * decay;
            return target + (offset + drift) * decay;
        }

        public static Vector2 SmoothDamp(Vector2 current, Vector2 target, ref Vector2 velocity, float smoothTime, float maxSpeed, float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return current;
            }

            if (smoothTime <= 0f)
            {
                velocity = Vector2.Zero;
                return target;
            }

            float omega = 2f / smoothTime;
            Vector2 offset = ClampLength(current - target, maxSpeed * smoothTime);
            float decay = MathF.Exp(-omega * deltaTime);
            Vector2 drift = (velocity + omega * offset) * deltaTime;
            velocity = (velocity - omega * drift) * decay;
            return target + (offset + drift) * decay;
        }

        public static Vector3 SmoothDamp(Vector3 current, Vector3 target, ref Vector3 velocity, float smoothTime, float maxSpeed, float deltaTime)
        {
            if (deltaTime <= 0f)
            {
                return current;
            }

            if (smoothTime <= 0f)
            {
                velocity = Vector3.Zero;
                return target;
            }

            float omega = 2f / smoothTime;
            Vector3 offset = ClampLength(current - target, maxSpeed * smoothTime);
            float decay = MathF.Exp(-omega * deltaTime);
            Vector3 drift = (velocity + omega * offset) * deltaTime;
            velocity = (velocity - omega * drift) * decay;
            return target + (offset + drift) * decay;
        }

        public static Vector3 ToYawPitchRoll(Quaternion rotation)
        {
            Quaternion q = Quaternion.Normalize(rotation);
            float sinPitch = Math.Clamp(2f * (q.W * q.X - q.Y * q.Z), -1f, 1f);
            float pitch = MathF.Asin(sinPitch);
            if (MathF.Abs(sinPitch) > 1f - ParallelTolerance)
            {
                float yawAtPole = 2f * MathF.Atan2(q.Y, q.W);
                return new Vector3(yawAtPole, pitch, 0f);
            }

            float yaw = MathF.Atan2(2f * (q.W * q.Y + q.X * q.Z), 1f - 2f * (q.X * q.X + q.Y * q.Y));
            float roll = MathF.Atan2(2f * (q.W * q.Z + q.X * q.Y), 1f - 2f * (q.X * q.X + q.Z * q.Z));
            return new Vector3(yaw, pitch, roll);
        }

        public static Quaternion FromAngle2D(float angle) => Quaternion.CreateFromAxisAngle(Vector3.UnitZ, angle);

        public static Quaternion LookRotation(Vector3 forward, Vector3 up)
        {
            float forwardLength = forward.Length();
            if (forwardLength == 0f)
            {
                return Quaternion.Identity;
            }

            Vector3 z = forward / forwardLength;
            Vector3 x = Vector3.Cross(up, z);
            if (x.LengthSquared() < ParallelTolerance)
            {
                x = Vector3.Cross(MathF.Abs(z.Y) < 1f - ParallelTolerance ? Vector3.UnitY : Vector3.UnitX, z);
            }

            x = Vector3.Normalize(x);
            Vector3 y = Vector3.Cross(z, x);
            var basis = new Matrix4x4(
                x.X, x.Y, x.Z, 0f,
                y.X, y.Y, y.Z, 0f,
                z.X, z.Y, z.Z, 0f,
                0f, 0f, 0f, 1f);
            return Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(basis));
        }

        public static float Angle(Vector3 from, Vector3 to)
        {
            float lengths = MathF.Sqrt(from.LengthSquared() * to.LengthSquared());
            return lengths == 0f ? 0f : MathF.Acos(Math.Clamp(Vector3.Dot(from, to) / lengths, -1f, 1f));
        }

        public static float SignedAngle2D(Vector2 from, Vector2 to)
        {
            float cross = from.X * to.Y - from.Y * to.X;
            return MathF.Atan2(cross, Vector2.Dot(from, to));
        }

        public static float DegreesToRadians(float degrees) => degrees / DegreesPerRadian;

        public static float RadiansToDegrees(float radians) => radians * DegreesPerRadian;

        public static float Sign(float value) => value >= 0f ? 1f : -1f;

        public static bool Approximately(float a, float b, float tolerance) => MathF.Abs(a - b) <= tolerance;

        public static float Repeat(float value, float length)
        {
            if (!(length > 0f))
            {
                throw new ArgumentOutOfRangeException(nameof(length));
            }

            float wrapped = value - MathF.Floor(value / length) * length;
            return wrapped >= length ? 0f : wrapped;
        }

        private static float Clamp01(float t) => Math.Clamp(t, 0f, 1f);
    }
}
