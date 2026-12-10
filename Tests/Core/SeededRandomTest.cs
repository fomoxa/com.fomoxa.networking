using System;
using NUnit.Framework;

namespace Fomoxa.Networking.Tests
{
    public sealed class SeededRandomTest
    {
        [Test]
        public void TheSequenceIsXoshiro128StarStarSeededBySplitMix64()
        {
            var zero = new SeededRandom(0);
            CollectionAssert.AreEqual(new[] { 0xdec9045du, 0x9a089d75u, 0xab77d362u, 0xc3e16405u }, Take(zero, 4));
            var answer = new SeededRandom(42);
            CollectionAssert.AreEqual(new[] { 0x69e85a2au, 0xf843fad0u, 0x0105185fu, 0x8a1f1ea6u }, Take(answer, 4));
        }

        [Test]
        public void NextULongJoinsTwoDrawsHighFirst()
        {
            Assert.AreEqual(0x69e85a2af843fad0UL, new SeededRandom(42).NextULong());
        }

        [Test]
        public void NextFloatUsesTheHigh24Bits()
        {
            var random = new SeededRandom(7);
            Assert.AreEqual(0.4193505048751831f, random.NextFloat());
            Assert.AreEqual(0.3618946671485901f, random.NextFloat());
            Assert.AreEqual(0.6968157291412354f, random.NextFloat());
        }

        [Test]
        public void TheSameSeedGivesTheSameSequence()
        {
            var first = new SeededRandom(123456789);
            var second = new SeededRandom(123456789);
            for (int draw = 0; draw < 100; draw++)
            {
                Assert.AreEqual(first.Range(-10, 10), second.Range(-10, 10));
                Assert.AreEqual(first.Range(-1f, 1f), second.Range(-1f, 1f));
            }
        }

        [Test]
        public void RangesStayInsideTheirBounds()
        {
            var random = new SeededRandom(99);
            var seen = new bool[5];
            for (int draw = 0; draw < 1000; draw++)
            {
                int value = random.Range(3, 8);
                Assert.That(value, Is.InRange(3, 7));
                seen[value - 3] = true;
                float real = random.Range(2f, 4f);
                Assert.That(real, Is.GreaterThanOrEqualTo(2f).And.LessThan(4f));
            }

            CollectionAssert.DoesNotContain(seen, false);
            Assert.AreEqual(int.MinValue, new SeededRandom(1).Range(int.MinValue, int.MinValue + 1));
            Assert.That(new SeededRandom(1).Range(int.MinValue, int.MaxValue), Is.LessThan(int.MaxValue));
        }

        [Test]
        public void AnEmptyIntegerRangeIsRejected()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new SeededRandom(1).Range(5, 5));
        }

        private static uint[] Take(SeededRandom random, int count)
        {
            var values = new uint[count];
            for (int index = 0; index < count; index++)
            {
                values[index] = random.NextUInt();
            }

            return values;
        }
    }
}
