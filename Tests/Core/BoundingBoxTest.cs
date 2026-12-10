using System.Numerics;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class BoundingBoxTest
    {
        [Test]
        public void CornersAreOrderedPerAxis()
        {
            var box = new BoundingBox(new Vector3(2f, -1f, 4f), new Vector3(0f, 3f, 1f));
            Assert.AreEqual(new Vector3(0f, -1f, 1f), box.Min);
            Assert.AreEqual(new Vector3(2f, 3f, 4f), box.Max);
            Assert.AreEqual(new Vector3(1f, 1f, 2.5f), box.Center);
            Assert.AreEqual(new Vector3(2f, 4f, 3f), box.Size);
        }

        [Test]
        public void ContainsAndIntersectsIncludeTheBoundary()
        {
            BoundingBox box = BoundingBox.FromCenterSize(Vector3.Zero, new Vector3(2f, 2f, 2f));
            Assert.IsTrue(box.Contains(new Vector3(1f, 0f, -1f)));
            Assert.IsFalse(box.Contains(new Vector3(1.01f, 0f, 0f)));
            Assert.IsTrue(box.Intersects(BoundingBox.FromCenterSize(new Vector3(2f, 0f, 0f), new Vector3(2f, 2f, 2f))));
            Assert.IsFalse(box.Intersects(BoundingBox.FromCenterSize(new Vector3(3f, 0f, 0f), new Vector3(1f, 1f, 1f))));
        }

        [Test]
        public void FromCenterSizeUsesTheSizeMagnitude()
        {
            BoundingBox2D box = BoundingBox2D.FromCenterSize(new Vector2(1f, 1f), new Vector2(-2f, 4f));
            Assert.AreEqual(new Vector2(0f, -1f), box.Min);
            Assert.AreEqual(new Vector2(2f, 3f), box.Max);
        }

        [Test]
        public void TwoDimensionalBoxesTestTheSameWay()
        {
            var box = new BoundingBox2D(new Vector2(1f, 1f), new Vector2(-1f, -1f));
            Assert.AreEqual(Vector2.Zero, box.Center);
            Assert.AreEqual(new Vector2(2f, 2f), box.Size);
            Assert.IsTrue(box.Contains(new Vector2(-1f, 1f)));
            Assert.IsFalse(box.Contains(new Vector2(0f, 1.5f)));
            Assert.IsTrue(box.Intersects(new BoundingBox2D(new Vector2(1f, 1f), new Vector2(2f, 2f))));
            Assert.IsFalse(box.Intersects(new BoundingBox2D(new Vector2(1.5f, 0f), new Vector2(2f, 2f))));
        }
    }
}
