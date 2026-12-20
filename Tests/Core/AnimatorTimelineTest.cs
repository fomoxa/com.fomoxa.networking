using System;
using System.Linq;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class AnimatorTimelineTest
    {
        [Test]
        public void StatesAreKeyedByTheirFullPathAndItsFnv1aHash()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base Layer.Run", 0.8f, loop: true);
            timeline.AddState("Upper.Slash", 0.4f, loop: false, layer: 2, fade: 0.05f);

            TimelineState slash = timeline.Find("Upper.Slash");
            Assert.AreEqual(Fnv1a.Of("Upper.Slash"), slash.Hash);
            Assert.AreEqual(0.4f, slash.Length);
            Assert.IsFalse(slash.Loop);
            Assert.AreEqual(2, slash.Layer);
            Assert.AreEqual(0.05f, slash.Fade);
            Assert.IsTrue(timeline.TryFind(Fnv1a.Of("Base Layer.Run"), out TimelineState run));
            Assert.AreEqual("Base Layer.Run", run.Path);
            Assert.AreEqual(3, timeline.LayerCount);
            Assert.IsTrue(timeline.HasLayer(0));
            Assert.IsFalse(timeline.HasLayer(1));
            Assert.IsTrue(timeline.HasLayer(2));
        }

        [Test]
        public void EventsAreKeptInTimeOrderAndEqualTimesKeepTheirDeclaredOrder()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base Layer.Slash", 0.5f, loop: false);
            timeline.AddEvent("Base Layer.Slash", 0.6f, "Hit");
            timeline.AddEvent("Base Layer.Slash", 0.2f, "Whoosh");
            timeline.AddEvent("Base Layer.Slash", 0.6f, "Shake");
            timeline.AddEvent("Base Layer.Slash", 1f, "End");

            CollectionAssert.AreEqual(new[] { "Whoosh", "Hit", "Shake", "End" }, timeline.Find("Base Layer.Slash").Events.Select(added => added.Name));
        }

        [Test]
        public void WrongDeclarationsThrow()
        {
            var timeline = new AnimatorTimeline();
            timeline.AddState("Base Layer.Idle", 1f, loop: true);

            Assert.Throws<ArgumentException>(() => timeline.AddState(null, 1f, true));
            Assert.Throws<ArgumentException>(() => timeline.AddState("", 1f, true));
            Assert.Throws<ArgumentException>(() => timeline.AddState("Base Layer.Zero", 0f, true));
            Assert.Throws<ArgumentException>(() => timeline.AddState("Base Layer.Nan", float.NaN, true));
            Assert.Throws<ArgumentException>(() => timeline.AddState("Base Layer.Negative", 1f, true, layer: -1));
            Assert.Throws<ArgumentException>(() => timeline.AddState("Base Layer.Fade", 1f, true, fade: -0.1f));
            Assert.Throws<ArgumentException>(() => timeline.AddState("Base Layer.Idle", 2f, false));
            Assert.Throws<ArgumentNullException>(() => timeline.AddEvent(null, 0f, "Step"));
            Assert.Throws<ArgumentException>(() => timeline.AddEvent("Base Layer.Walk", 0f, "Step"));
            Assert.Throws<ArgumentException>(() => timeline.AddEvent("Base Layer.Idle", -0.01f, "Step"));
            Assert.Throws<ArgumentException>(() => timeline.AddEvent("Base Layer.Idle", 1.01f, "Step"));
            Assert.Throws<ArgumentException>(() => timeline.AddEvent("Base Layer.Idle", 0.5f, ""));
            Assert.Throws<ArgumentException>(() => timeline.Find("Base Layer.Walk"));
            Assert.Throws<ArgumentNullException>(() => timeline.Find(null));
        }
    }
}
