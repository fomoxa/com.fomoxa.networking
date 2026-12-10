using System.Numerics;

namespace Fomoxa.Networking
{
    public readonly struct BoundingBox
    {
        public BoundingBox(Vector3 corner, Vector3 oppositeCorner)
        {
            Min = Vector3.Min(corner, oppositeCorner);
            Max = Vector3.Max(corner, oppositeCorner);
        }

        public Vector3 Min { get; }

        public Vector3 Max { get; }

        public Vector3 Center => (Min + Max) * 0.5f;

        public Vector3 Size => Max - Min;

        public static BoundingBox FromCenterSize(Vector3 center, Vector3 size)
        {
            Vector3 halfSize = Vector3.Abs(size) * 0.5f;
            return new BoundingBox(center - halfSize, center + halfSize);
        }

        public bool Contains(Vector3 point) =>
            point.X >= Min.X && point.X <= Max.X &&
            point.Y >= Min.Y && point.Y <= Max.Y &&
            point.Z >= Min.Z && point.Z <= Max.Z;

        public bool Intersects(BoundingBox other) =>
            Min.X <= other.Max.X && Max.X >= other.Min.X &&
            Min.Y <= other.Max.Y && Max.Y >= other.Min.Y &&
            Min.Z <= other.Max.Z && Max.Z >= other.Min.Z;
    }
}
