using System.Numerics;

namespace Fomoxa.Networking
{
    public readonly struct BoundingBox2D
    {
        public BoundingBox2D(Vector2 corner, Vector2 oppositeCorner)
        {
            Min = Vector2.Min(corner, oppositeCorner);
            Max = Vector2.Max(corner, oppositeCorner);
        }

        public Vector2 Min { get; }

        public Vector2 Max { get; }

        public Vector2 Center => (Min + Max) * 0.5f;

        public Vector2 Size => Max - Min;

        public static BoundingBox2D FromCenterSize(Vector2 center, Vector2 size)
        {
            Vector2 halfSize = Vector2.Abs(size) * 0.5f;
            return new BoundingBox2D(center - halfSize, center + halfSize);
        }

        public bool Contains(Vector2 point) =>
            point.X >= Min.X && point.X <= Max.X &&
            point.Y >= Min.Y && point.Y <= Max.Y;

        public bool Intersects(BoundingBox2D other) =>
            Min.X <= other.Max.X && Max.X >= other.Min.X &&
            Min.Y <= other.Max.Y && Max.Y >= other.Min.Y;
    }
}
