// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// The comparer-keyed pool caches key on the caller's comparer instance, which in Unity is
    /// routinely a scene object or a closure over one. Without a bound those static caches keep
    /// every comparer a game ever built alive for the process. They are the
    /// closed-generic <see cref="Cache{TKey,TValue}"/> callers whose shared live bound is
    /// <see cref="Buffers.ComparerPoolMaxDistinctEntries"/>.
    /// </summary>
    /// <remarks>
    /// <see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/689">#689</see>
    /// asked for a <see cref="System.WeakReference"/> observable -- drop every comparer, force a
    /// collection, assert the cache no longer holds them. These assert instead that the cache
    /// <b>drops</b> what it evicts, which is the property this code establishes and does not depend
    /// on a conservative collector choosing to run. Collectability follows: nothing else in the
    /// package roots a comparer, and <c>GlobalPoolRegistry</c> holds its pools weakly.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class ComparerPoolCacheTests
    {
        private int _originalBound;

        // Reset closed-generic caches so retained domains cannot carry counts into the next run.
        private static void DropProbePools()
        {
            SetBuffers<HashSetProbe>.HashSetCache.Clear();
            SetBuffers<HashSetProbe>.SortedSetCache.Clear();
            SetBuffers<LruProbe>.HashSetCache.Clear();
            SetBuffers<LruProbe>.SortedSetCache.Clear();
            SetBuffers<SortedSetProbe>.HashSetCache.Clear();
            SetBuffers<SortedSetProbe>.SortedSetCache.Clear();
            SetBuffers<UnboundedProbe>.HashSetCache.Clear();
            SetBuffers<UnboundedProbe>.SortedSetCache.Clear();
            SetBuffers<StableProbe>.HashSetCache.Clear();
            SetBuffers<StableProbe>.SortedSetCache.Clear();
            SetBuffers<DictionaryProbe>.HashSetCache.Clear();
            SetBuffers<DictionaryProbe>.SortedSetCache.Clear();
            DictionaryBuffer<DictionaryProbe, int>.DictionaryCache.Clear();
            DictionaryBuffer<DictionaryProbe, int>.SortedDictionaryCache.Clear();
        }

        private static void CheckIndependentPools<T>(
            System.Func<ModeComparer, WallstopGenericPool<T>> get,
            System.Func<ModeComparer, bool> has,
            System.Func<ModeComparer, bool> destroy
        )
        {
            ModeComparer first = new();
            ModeComparer second = new();
            WallstopGenericPool<T> original = get(first);
            Assert.IsFalse(has(second));
            Assert.IsFalse(destroy(second));
            WallstopGenericPool<T> other = get(second);
            Assert.AreNotSame(original, other);
            Assert.AreSame(original, get(first));
            Assert.IsTrue(destroy(second));
            Assert.IsFalse(has(second));
            Assert.IsTrue(has(first));
            Assert.AreSame(original, get(first));
            Assert.IsTrue(destroy(first));
        }

        [SetUp]
        public void SetUp()
        {
            _originalBound = Buffers.ComparerPoolMaxDistinctEntries;
            DropProbePools();
        }

        [TearDown]
        public void TearDown()
        {
            Buffers.ComparerPoolMaxDistinctEntries = _originalBound;
            DropProbePools();
        }

        [Test]
        public void HashSetPoolCacheStopsAtTheConfiguredBound()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 4;

            List<IEqualityComparer<HashSetProbe>> comparers = new();
            for (int index = 0; index < 16; ++index)
            {
                ProbeEqualityComparer comparer = new();
                comparers.Add(comparer);
                _ = SetBuffers<HashSetProbe>.GetHashSetPool(comparer);
                Assert.LessOrEqual(SetBuffers<HashSetProbe>.HashSetPoolCount, 4);
            }

            Assert.AreEqual(4, SetBuffers<HashSetProbe>.HashSetPoolCount);

            int retained = 0;
            foreach (IEqualityComparer<HashSetProbe> comparer in comparers)
            {
                if (SetBuffers<HashSetProbe>.HasHashSetPool(comparer))
                {
                    ++retained;
                }
            }

            Assert.AreEqual(4, retained);
        }

        [Test]
        public void HashSetPoolCacheEvictsTheLeastRecentlyUsedComparer()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 3;

            ProbeEqualityComparer first = new();
            ProbeEqualityComparer second = new();
            ProbeEqualityComparer third = new();
            ProbeEqualityComparer fourth = new();

            _ = SetBuffers<LruProbe>.GetHashSetPool(first);
            _ = SetBuffers<LruProbe>.GetHashSetPool(second);
            _ = SetBuffers<LruProbe>.GetHashSetPool(third);
            _ = SetBuffers<LruProbe>.GetHashSetPool(first);
            _ = SetBuffers<LruProbe>.GetHashSetPool(fourth);

            Assert.IsTrue(SetBuffers<LruProbe>.HasHashSetPool(first));
            Assert.IsFalse(SetBuffers<LruProbe>.HasHashSetPool(second));
            Assert.IsTrue(SetBuffers<LruProbe>.HasHashSetPool(third));
            Assert.IsTrue(SetBuffers<LruProbe>.HasHashSetPool(fourth));
        }

        [Test]
        public void SortedSetPoolCacheStopsAtTheConfiguredBound()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 2;

            for (int index = 0; index < 8; ++index)
            {
                _ = SetBuffers<SortedSetProbe>.GetSortedSetPool(new ProbeComparer());
            }

            Assert.AreEqual(2, SetBuffers<SortedSetProbe>.SortedSetPoolCount);
        }

        [Test]
        public void DictionaryPoolCacheStopsAtTheConfiguredBound()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 2;

            for (int index = 0; index < 8; ++index)
            {
                _ = DictionaryBuffer<DictionaryProbe, int>.GetDictionaryPool(
                    new ProbeDictionaryEqualityComparer()
                );
                _ = DictionaryBuffer<DictionaryProbe, int>.GetSortedDictionaryPool(
                    new ProbeDictionaryComparer()
                );
            }

            Assert.AreEqual(2, DictionaryBuffer<DictionaryProbe, int>.DictionaryPoolCount);
            Assert.AreEqual(2, DictionaryBuffer<DictionaryProbe, int>.SortedDictionaryPoolCount);
        }

        [Test]
        public void PoolCacheIsUnboundedWhenTheBoundIsCleared()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 0;

            for (int index = 0; index < 8; ++index)
            {
                _ = SetBuffers<UnboundedProbe>.GetHashSetPool(new ProbeUnboundedComparer());
            }

            Assert.AreEqual(8, SetBuffers<UnboundedProbe>.HashSetPoolCount);
        }

        [Test]
        public void LoweringPoolCacheBoundEvictsExistingPoolsImmediately()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 0;
            for (int index = 0; index < 8; ++index)
            {
                _ = SetBuffers<UnboundedProbe>.GetHashSetPool(new ProbeUnboundedComparer());
            }

            Buffers.ComparerPoolMaxDistinctEntries = 2;

            Assert.AreEqual(2, SetBuffers<UnboundedProbe>.HashSetPoolCount);
        }

        [Test]
        public void CachesCreatedAfterTheBoundChangesUseTheNewBound()
        {
            Assert.IsTrue(SetBuffers<LateProbe>.SortedSet != null);
            Assert.IsTrue(DictionaryBuffer<LateProbe, int>.Dictionary != null);

            Buffers.ComparerPoolMaxDistinctEntries = 3;

            Assert.AreEqual(3, SetBuffers<LateProbe>.HashSetCache.MaximumSize);
            Assert.AreEqual(3, SetBuffers<LateProbe>.SortedSetCache.MaximumSize);
            Assert.AreEqual(3, DictionaryBuffer<LateProbe, int>.DictionaryCache.MaximumSize);
            Assert.AreEqual(3, DictionaryBuffer<LateProbe, int>.SortedDictionaryCache.MaximumSize);
        }

        [Test]
        public void RepeatedRequestsForOneComparerReturnTheSamePool()
        {
            Buffers.ComparerPoolMaxDistinctEntries = 4;

            ProbeEqualityComparer comparer = new();
            WallstopGenericPool<HashSet<StableProbe>> first =
                SetBuffers<StableProbe>.GetHashSetPool(comparer);
            WallstopGenericPool<HashSet<StableProbe>> second =
                SetBuffers<StableProbe>.GetHashSetPool(comparer);

            Assert.AreSame(first, second);
            Assert.AreEqual(1, SetBuffers<StableProbe>.HashSetPoolCount);
        }

        [TestCase(0)]
        [TestCase(2)]
        public void EqualComparerInstancesOwnIndependentPools(int bound)
        {
            Buffers.ComparerPoolMaxDistinctEntries = bound;
            CheckIndependentPools<HashSet<DictionaryProbe>>(
                SetBuffers<DictionaryProbe>.GetHashSetPool,
                SetBuffers<DictionaryProbe>.HasHashSetPool,
                SetBuffers<DictionaryProbe>.DestroyHashSetPool
            );
            CheckIndependentPools<SortedSet<DictionaryProbe>>(
                SetBuffers<DictionaryProbe>.GetSortedSetPool,
                SetBuffers<DictionaryProbe>.HasSortedSetPool,
                SetBuffers<DictionaryProbe>.DestroySortedSetPool
            );
            CheckIndependentPools<Dictionary<DictionaryProbe, int>>(
                DictionaryBuffer<DictionaryProbe, int>.GetDictionaryPool,
                DictionaryBuffer<DictionaryProbe, int>.HasDictionaryPool,
                DictionaryBuffer<DictionaryProbe, int>.DestroyDictionaryPool
            );
            CheckIndependentPools<SortedDictionary<DictionaryProbe, int>>(
                DictionaryBuffer<DictionaryProbe, int>.GetSortedDictionaryPool,
                DictionaryBuffer<DictionaryProbe, int>.HasSortedDictionaryPool,
                DictionaryBuffer<DictionaryProbe, int>.DestroySortedDictionaryPool
            );
        }

        [TestCase(0)]
        [TestCase(2)]
        public void ChangingFirstComparerBeforeRentKeepsBothKeysInSecondPool(int bound)
        {
            Buffers.ComparerPoolMaxDistinctEntries = bound;
            ModeComparer first = new();
            ModeComparer second = new();
            WallstopGenericPool<Dictionary<DictionaryProbe, int>> firstPool = DictionaryBuffer<
                DictionaryProbe,
                int
            >.GetDictionaryPool(first);
            WallstopGenericPool<Dictionary<DictionaryProbe, int>> secondPool = DictionaryBuffer<
                DictionaryProbe,
                int
            >.GetDictionaryPool(second);
            first.GroupAll = true;

            using PooledResource<Dictionary<DictionaryProbe, int>> lease = secondPool.Get(
                out Dictionary<DictionaryProbe, int> map
            );
            DictionaryProbe left = new() { Id = 1 };
            DictionaryProbe right = new() { Id = 2 };
            map[left] = 1;
            map[right] = 2;
            Assert.AreEqual(2, map.Count);
            Assert.AreSame(second, map.Comparer);
            Assert.AreSame(
                firstPool,
                DictionaryBuffer<DictionaryProbe, int>.GetDictionaryPool(first)
            );
        }

        private sealed class ModeComparer
            : IComparer<DictionaryProbe>,
                IEqualityComparer<DictionaryProbe>
        {
            public bool GroupAll { get; set; }

            public override bool Equals(object obj)
            {
                return obj is ModeComparer other && GroupAll == other.GroupAll;
            }

            public override int GetHashCode()
            {
                return GroupAll.GetHashCode();
            }

            public int Compare(DictionaryProbe left, DictionaryProbe right)
            {
                return GroupAll ? 0 : left.Id.CompareTo(right.Id);
            }

            public bool Equals(DictionaryProbe left, DictionaryProbe right)
            {
                return Compare(left, right) == 0;
            }

            public int GetHashCode(DictionaryProbe key)
            {
                return GroupAll ? 0 : key.Id;
            }
        }

        private sealed class ProbeEqualityComparer
            : IEqualityComparer<HashSetProbe>,
                IEqualityComparer<LruProbe>,
                IEqualityComparer<StableProbe>
        {
            public bool Equals(HashSetProbe x, HashSetProbe y)
            {
                return true;
            }

            public int GetHashCode(HashSetProbe obj)
            {
                return 0;
            }

            public bool Equals(LruProbe x, LruProbe y)
            {
                return true;
            }

            public int GetHashCode(LruProbe obj)
            {
                return 0;
            }

            public bool Equals(StableProbe x, StableProbe y)
            {
                return true;
            }

            public int GetHashCode(StableProbe obj)
            {
                return 0;
            }
        }

        private sealed class ProbeComparer : IComparer<SortedSetProbe>
        {
            public int Compare(SortedSetProbe x, SortedSetProbe y)
            {
                return 0;
            }
        }

        private sealed class ProbeDictionaryEqualityComparer : IEqualityComparer<DictionaryProbe>
        {
            public bool Equals(DictionaryProbe x, DictionaryProbe y)
            {
                return true;
            }

            public int GetHashCode(DictionaryProbe obj)
            {
                return 0;
            }
        }

        private sealed class ProbeDictionaryComparer : IComparer<DictionaryProbe>
        {
            public int Compare(DictionaryProbe x, DictionaryProbe y)
            {
                return 0;
            }
        }

        private sealed class ProbeUnboundedComparer : IEqualityComparer<UnboundedProbe>
        {
            public bool Equals(UnboundedProbe x, UnboundedProbe y)
            {
                return true;
            }

            public int GetHashCode(UnboundedProbe obj)
            {
                return 0;
            }
        }

        // Distinct element types isolate the closed-generic caches whose counts each test asserts.
        private sealed class HashSetProbe { }

        private sealed class LruProbe { }

        private sealed class SortedSetProbe { }

        private sealed class DictionaryProbe
        {
            public int Id { get; set; }
        }

        private sealed class UnboundedProbe { }

        private sealed class StableProbe { }

        private sealed class LateProbe { }
    }
}
