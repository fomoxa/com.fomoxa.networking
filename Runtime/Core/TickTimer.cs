using System;

namespace Fomoxa.Networking
{
    public readonly struct TickTimer
    {
        private const double TickRoundingTolerance = 1e-9;

        private readonly uint expiryTick;

        private TickTimer(uint expiryTick)
        {
            this.expiryTick = expiryTick;
            IsRunning = true;
        }

        public bool IsRunning { get; }

        public static TickTimer FromTicks(TimeManager time, uint ticks)
        {
            if (time == null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            return new TickTimer(unchecked(time.Tick + ticks));
        }

        public static TickTimer FromSeconds(TimeManager time, double seconds)
        {
            if (time == null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            if (!(seconds >= 0) || seconds * time.TickRate > uint.MaxValue)
            {
                throw new ArgumentOutOfRangeException(nameof(seconds));
            }

            return FromTicks(time, (uint)Math.Ceiling(seconds * time.TickRate - TickRoundingTolerance));
        }

        public bool Expired(TimeManager time)
        {
            if (time == null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            return IsRunning && unchecked((int)(time.Tick - expiryTick)) >= 0;
        }

        public uint RemainingTicks(TimeManager time)
        {
            if (time == null)
            {
                throw new ArgumentNullException(nameof(time));
            }

            if (!IsRunning)
            {
                return 0;
            }

            int remaining = unchecked((int)(expiryTick - time.Tick));
            return remaining > 0 ? (uint)remaining : 0;
        }
    }
}
