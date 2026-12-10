using System;

namespace Fomoxa.Networking
{
    public sealed class SeededRandom
    {
        private const float FloatUnit = 1f / (1 << 24);

        private uint s0;
        private uint s1;
        private uint s2;
        private uint s3;

        public SeededRandom(ulong seed)
        {
            ulong first = SplitMix64(ref seed);
            ulong second = SplitMix64(ref seed);
            s0 = (uint)first;
            s1 = (uint)(first >> 32);
            s2 = (uint)second;
            s3 = (uint)(second >> 32);
            if ((s0 | s1 | s2 | s3) == 0)
            {
                s0 = 1;
            }
        }

        public uint NextUInt()
        {
            uint result = RotateLeft(s1 * 5, 7) * 9;
            uint shifted = s1 << 9;
            s2 ^= s0;
            s3 ^= s1;
            s1 ^= s2;
            s0 ^= s3;
            s2 ^= shifted;
            s3 = RotateLeft(s3, 11);
            return result;
        }

        public ulong NextULong()
        {
            ulong high = NextUInt();
            return (high << 32) | NextUInt();
        }

        public float NextFloat() => (NextUInt() >> 8) * FloatUnit;

        public float Range(float min, float max) => min + (max - min) * NextFloat();

        public int Range(int min, int maxExclusive)
        {
            if (maxExclusive <= min)
            {
                throw new ArgumentOutOfRangeException(nameof(maxExclusive));
            }

            uint span = (uint)((long)maxExclusive - min);
            ulong product = (ulong)NextUInt() * span;
            uint low = (uint)product;
            if (low < span)
            {
                uint threshold = unchecked(0u - span) % span;
                while (low < threshold)
                {
                    product = (ulong)NextUInt() * span;
                    low = (uint)product;
                }
            }

            return (int)((long)min + (long)(product >> 32));
        }

        private static ulong SplitMix64(ref ulong state)
        {
            state = unchecked(state + 0x9E3779B97F4A7C15UL);
            ulong mixed = state;
            mixed = unchecked((mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL);
            mixed = unchecked((mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL);
            return mixed ^ (mixed >> 31);
        }

        private static uint RotateLeft(uint value, int count) => (value << count) | (value >> (32 - count));
    }
}
