using System;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class TickTimerTest
    {
        [Test]
        public void ATimerExpiresOnItsTick()
        {
            var time = new TimeManager(30, 3, TimingMode.Tick);
            Advance(time, 5);
            TickTimer timer = TickTimer.FromTicks(time, 3);

            Assert.IsTrue(timer.IsRunning);
            Assert.AreEqual(3u, timer.RemainingTicks(time));
            Advance(time, 2);
            Assert.IsFalse(timer.Expired(time));
            Assert.AreEqual(1u, timer.RemainingTicks(time));
            Advance(time, 1);
            Assert.IsTrue(timer.Expired(time));
            Assert.AreEqual(0u, timer.RemainingTicks(time));
            Advance(time, 4);
            Assert.IsTrue(timer.Expired(time));
        }

        [Test]
        public void SecondsRoundUpToWholeTicks()
        {
            var time = new TimeManager(30, 3, TimingMode.Tick);
            Assert.AreEqual(3u, TickTimer.FromSeconds(time, 0.1).RemainingTicks(time));
            Assert.AreEqual(4u, TickTimer.FromSeconds(time, 0.101).RemainingTicks(time));
            Assert.AreEqual(0u, TickTimer.FromSeconds(time, 0).RemainingTicks(time));
            Assert.IsTrue(TickTimer.FromSeconds(time, 0).Expired(time));
            Assert.Throws<ArgumentOutOfRangeException>(() => TickTimer.FromSeconds(time, -1));
        }

        [Test]
        public void ADefaultTimerIsNotRunning()
        {
            var time = new TimeManager(30, 3, TimingMode.Tick);
            var timer = default(TickTimer);
            Assert.IsFalse(timer.IsRunning);
            Assert.IsFalse(timer.Expired(time));
            Assert.AreEqual(0u, timer.RemainingTicks(time));
        }

        [Test]
        public void TickTimeCountsTicksInSeconds()
        {
            var time = new TimeManager(20, 3, TimingMode.Tick);
            Assert.AreEqual(0.0, time.TickTime);
            Advance(time, 10);
            Assert.AreEqual(0.5, time.TickTime, 1e-9);
        }

        private static void Advance(TimeManager time, int ticks)
        {
            for (int tick = 0; tick < ticks; tick++)
            {
                time.RaisePreTick(TimeSpan.Zero);
                time.RaiseTick();
                time.RaisePostTick();
            }
        }
    }
}
