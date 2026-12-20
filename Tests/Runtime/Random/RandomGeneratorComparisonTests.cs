// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Random
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine.Scripting;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class RandomGeneratorComparisonTests
    {
        private static readonly Guid Seed = new("00010203-0405-0607-0809-0a0b0c0d0e0f");

        [Preserve]
        private static IEnumerable<TestCaseData> ComparisonCases()
        {
            List<TestCaseData> cases = new();
            List<Func<AbstractRandom>> factories = new();

            void Register<T>(Func<T> create)
                where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
            {
                AddCases(cases, create);
                factories.Add(create);
            }

            Register(() => new PcgRandom(Seed));
            Register(() => new SplitMix64(Seed));
            Register(() => new RomuDuo(Seed));
            Register(() => new FlurryBurstRandom(Seed));
            Register(() => new PhotonSpinRandom(Seed));
            Register(() => new Sfc64Random(Seed));
            Register(() => new StormDropRandom(Seed));
            Register(() => new WDoomRandom(Seed));
            Register(() => new XoroShiroRandom(Seed));
            Register(() => new Xoshiro128StarStar(Seed));
            Register(() => new Xoshiro256StarStar(Seed));

            Action forward = () => AssertMixedOrder(factories, reverse: false);
            Action reverse = () => AssertMixedOrder(factories, reverse: true);
            cases.Add(new TestCaseData(forward).SetName("MixedFamilies.Forward"));
            cases.Add(new TestCaseData(reverse).SetName("MixedFamilies.Reverse"));
            return cases;
        }

        private static void AddCases<T>(List<TestCaseData> cases, Func<T> create)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            void Add(string scenario, Action assertion)
            {
                cases.Add(new TestCaseData(assertion).SetName($"{typeof(T).Name}.{scenario}"));
            }

            Add("CachedBits", () =>
                AssertDistinctContinuations(create(), random => random.NextBool() ? 1 : 0)
            );
            Add("CachedBytes", () =>
                AssertDistinctContinuations(create(), random => random.NextByte())
            );
            Add("CachedGaussian", () =>
                AssertDistinctContinuations(create(), random =>
                    BitConverter.DoubleToInt64Bits(random.NextGaussian())
                )
            );
            Add("MixedCopy", () => AssertMixedCopy(create()));
            Add("Allocation", () => AssertNoAllocation(create()));
        }

        private static void AssertMixedOrder(List<Func<AbstractRandom>> factories, bool reverse)
        {
            List<AbstractRandom> keys = factories.ConvertAll(create => create());
            if (reverse)
            {
                keys.Reverse();
            }

            SortedSet<AbstractRandom> set = new();
            SortedDictionary<AbstractRandom, int> map = new();
            for (int index = 0; index < keys.Count; ++index)
            {
                set.Add(keys[index]);
                map.Add(keys[index], index);
            }

            Assert.AreEqual(keys.Count, set.Count);
            for (int index = 0; index < keys.Count; ++index)
            {
                Assert.IsTrue(set.Contains(keys[index]));
                AbstractRandom copy = (AbstractRandom)keys[index].Copy();
                Assert.IsTrue(map.TryGetValue(copy, out int storedIndex));
                Assert.AreEqual(index, storedIndex);
            }

            List<AbstractRandom> ordered = new(set);
            for (int left = 0; left < ordered.Count; ++left)
            {
                for (int right = left + 1; right < ordered.Count; ++right)
                {
                    AbstractRandom first = ordered[left];
                    AbstractRandom second = ordered[right];
                    Assert.IsFalse(first.Equals(second));
                    Assert.Less(((IComparable)first).CompareTo(second), 0);
                    Assert.Greater(((IComparable)second).CompareTo(first), 0);
                }
            }
        }

        private static void AssertDistinctContinuations<T>(T first, Func<T, long> draw)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            draw(first);
            T second = (T)first.Copy();
            draw(second);
            AssertDistinct(first, second);
            for (int index = 0; index < 32; ++index)
            {
                if (draw(first) != draw(second))
                {
                    return;
                }
            }
            Assert.Fail("The seeded control did not produce two different continuations.");
        }

        private static void AssertDistinct<T>(T first, T second)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            Assert.AreNotEqual(first.InternalState, second.InternalState);
            int comparison = first.CompareTo(second);
            Assert.AreNotEqual(0, comparison);
            Assert.AreEqual(-Math.Sign(comparison), Math.Sign(second.CompareTo(first)));
            Assert.AreEqual(comparison, first.CompareTo((object)second));
            Assert.IsFalse(first.Equals(second));
            Assert.IsFalse(second.Equals(first));
            Assert.IsFalse(first.Equals((object)second));
            Assert.AreEqual(2, new SortedSet<T> { first, second }.Count);
            Assert.AreEqual(2, new SortedSet<T> { second, first }.Count);
            Assert.AreEqual(2, new HashSet<T> { first, second }.Count);
            Assert.AreEqual(2, new HashSet<T> { second, first }.Count);
        }

        private static void AssertEquivalent<T>(T first, T second)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            Assert.AreEqual(first.InternalState, second.InternalState);
            Assert.AreEqual(0, first.CompareTo(second));
            Assert.AreEqual(0, second.CompareTo(first));
            Assert.AreEqual(0, first.CompareTo((object)second));
            Assert.IsTrue(first.Equals(second));
            Assert.IsTrue(second.Equals(first));
            Assert.IsTrue(first.Equals((object)second));
            Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
            Assert.IsTrue(new Dictionary<T, int> { [first] = 1 }.ContainsKey(second));
            Assert.IsTrue(new SortedDictionary<T, int> { [first] = 1 }.ContainsKey(second));
        }

        private static T MixedCopy<T>(T original)
            where T : AbstractRandom
        {
            original.NextBool();
            original.NextByte();
            original.NextGaussian();
            return (T)original.Copy();
        }

        private static void AssertMixedCopy<T>(T original)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            T copy = MixedCopy(original);
            Assert.IsFalse(original.Equals((T)null));
            Assert.IsFalse(original.Equals(new object()));
            Assert.Greater(original.CompareTo((T)null), 0);
            Assert.AreEqual(1, original.CompareTo((object)null));
            Assert.AreEqual(1, original.CompareTo(new object()));
            Assert.AreEqual(1, original.CompareTo(new Philox4x32(Seed)));
            AssertEquivalent(original, copy);
            Assert.AreEqual(original.NextBool(), copy.NextBool());
            Assert.AreEqual(original.NextByte(), copy.NextByte());
            Assert.AreEqual(original.NextGaussian(), copy.NextGaussian());
            Assert.AreEqual(original.NextUlong(), copy.NextUlong());
            AssertEquivalent(original, copy);
            copy.NextUint();
            AssertDistinct(original, copy);
        }

        private static void AssertNoAllocation<T>(T original)
            where T : AbstractRandom, IComparable, IComparable<T>, IEquatable<T>
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            T copy = MixedCopy(original);
            object otherFamily = original is PcgRandom ? new SplitMix64(Seed) : new PcgRandom(Seed);
            int familyOrder = original.CompareTo(otherFamily);
            int result = 0;
            Action compare = () =>
            {
                for (int index = 0; index < 64; ++index)
                {
                    result |= original.CompareTo(copy);
                    result |= original.CompareTo((object)copy);
                    result |= original.CompareTo(otherFamily) ^ familyOrder;
                    result |= original.Equals(copy) ? 0 : 1;
                    result |= original.GetHashCode() ^ copy.GetHashCode();
                }
            };
            compare();
            long allocated = ThreadAllocationCounter.MinimumAllocatedBytes(compare);
            Assert.AreEqual(0, result);
            Assert.AreEqual(0L, allocated);
        }

        [TestCaseSource(nameof(ComparisonCases))]
        public void GeneratorComparesTheFullReplayState(Action assertion)
        {
            assertion();
        }

        [Test]
        public void PcgOrdersByIncrementThenState()
        {
            PcgRandom first = new(1UL, 42UL);
            PcgRandom second = new(3UL, 42UL);
            PcgRandom third = new(3UL, ulong.MaxValue);
            AssertDistinct(first, second);
            Assert.Less(first.CompareTo(second), 0);
            Assert.Less(second.CompareTo(third), 0);
            Assert.Less(first.CompareTo(third), 0);
            Assert.Greater(third.CompareTo(first), 0);
        }

        [Test]
        public void CacheContentsAndCountsIndependentlyDistinguishPositions()
        {
            PcgRandom empty = new(1UL, 42UL);
            PcgRandom bit = new(new RandomState(42, 1, bitCount: 1));
            PcgRandom octet = new(new RandomState(42, 1, byteCount: 1));
            PcgRandom zero = new(new RandomState(42, 1, gaussian: 0d));
            AssertDistinct(empty, bit);
            AssertDistinct(empty, octet);
            AssertDistinct(empty, zero);
            AssertDistinct(bit, new PcgRandom(new RandomState(42, 1, bitBuffer: 1, bitCount: 1)));
            AssertDistinct(
                octet,
                new PcgRandom(new RandomState(42, 1, byteBuffer: 1, byteCount: 1))
            );
            AssertDistinct(zero, new PcgRandom(new RandomState(42, 1, gaussian: 1d)));
        }

        [Test]
        public void CachedGaussianMatchesSnapshotEqualityForSignedZerosAndNaNs()
        {
            double negativeZero = BitConverter.Int64BitsToDouble(long.MinValue);
            double taggedNaN = BitConverter.Int64BitsToDouble(0x7FF8000000000001L);
            AssertEquivalent(
                new PcgRandom(new RandomState(42, 1, gaussian: 0d)),
                new PcgRandom(new RandomState(42, 1, gaussian: negativeZero))
            );
            AssertEquivalent(
                new PcgRandom(new RandomState(42, 1, gaussian: double.NaN)),
                new PcgRandom(new RandomState(42, 1, gaussian: taggedNaN))
            );
        }
    }
}
