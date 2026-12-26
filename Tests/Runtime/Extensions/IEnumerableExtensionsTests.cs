// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class IEnumerableExtensionsTests : CommonTestBase
    {
        private static IEnumerable<int> ThrowsPartWayThrough()
        {
            for (int index = 0; index < 6; ++index)
            {
                yield return index;
            }

            throw new InvalidOperationException("the source stopped part way through a partition");
        }

#pragma warning disable MA0072 // Test helper deliberately throws from finally to simulate a failing source cleanup.
        private static IEnumerable<int> ThrowsOnDisposal(Action onDispose)
        {
            try
            {
                for (int index = 0; index < 12; ++index)
                {
                    yield return index;
                }
            }
            finally
            {
                onDispose();
                throw new InvalidOperationException("Source cleanup failed.");
            }
        }
#pragma warning restore MA0072

        private static void EnumerateWithoutDisposing(List<int> values)
        {
            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(8)
                .GetEnumerator();
            while (enumerator.MoveNext())
            {
                Assert.LessOrEqual(enumerator.Current.resource.Count, 8);
            }
        }

        private static IEnumerable<int> StreamingSequence()
        {
            yield return 0;
            yield return 1;
        }

        private static IEnumerable<int> SinglePassValues(Action onEnumerate)
        {
            onEnumerate();
            yield return 5;
            yield return 2;
            yield return 3;
            yield return 1;
            yield return 4;
        }

        [Test]
        public void ToLinkedListPreservesOrder()
        {
            int[] values = { 1, 2, 3 };
            LinkedList<int> linked = values.ToLinkedList();
            CollectionAssert.AreEqual(values, linked);
        }

        [Test]
        public void AsListReturnsExistingListWhenPossible()
        {
            List<int> list = new() { 1, 2, 3 };
            Assert.AreSame(list, list.AsList());

            int[] array = { 1, 2, 3 };
            IList<int> converted = array.AsList();
            CollectionAssert.AreEqual(array, converted);
            Assert.IsInstanceOf<int[]>(converted);
        }

        [Test]
        public void AsListTurnsOtherCollectionsIntoLists()
        {
            HashSet<int> hashSet = new() { 1, 2, 3 };
            IList<int> list = hashSet.AsList();
            CollectionAssert.AreEqual(hashSet, list);

            Queue<int> queue = new();
            queue.Enqueue(1);
            queue.Enqueue(2);
            queue.Enqueue(3);
            list = queue.AsList();
            CollectionAssert.AreEqual(queue, list);

            Stack<int> stack = new();
            stack.Push(1);
            stack.Push(2);
            stack.Push(3);
            list = stack.AsList();
            CollectionAssert.AreEqual(stack, list);

            LinkedList<int> linked = new();
            linked.AddLast(1);
            linked.AddLast(2);
            linked.AddLast(3);
            list = linked.AsList();
            CollectionAssert.AreEqual(linked, list);

            SortedSet<int> sortedSet = new() { 1, 2, 3 };
            list = sortedSet.AsList();
            CollectionAssert.AreEqual(sortedSet, list);
        }

        [Test]
        public void OrderByUsesProvidedComparer()
        {
            int[] values = { 3, 1, 2 };
            IEnumerable<int> ordered = values.OrderBy((x, y) => y.CompareTo(x));
            CollectionAssert.AreEqual(new[] { 3, 2, 1 }, ordered.ToArray());
        }

        [Test]
        public void OrderedUsesNaturalOrdering()
        {
            int[] values = { 5, 2, 3 };
            CollectionAssert.AreEqual(new[] { 2, 3, 5 }, values.Ordered().ToArray());
        }

        [Test]
        public void ShuffledRetainsAllElements()
        {
            int[] values = Enumerable.Range(0, 10).ToArray();
            IReadOnlyCollection<int> shuffled = values.Shuffled().ToArray();
            CollectionAssert.AreEquivalent(values, shuffled);
        }

        [Test]
        public void OrderingHelpersEnumerateTheSourceOnce()
        {
            int orderedEnumerations = 0;
            List<int> ordered = SinglePassValues(() => ++orderedEnumerations).Ordered();
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, ordered);
            Assert.AreEqual(1, orderedEnumerations);

            int comparerEnumerations = 0;
            List<int> byComparer = SinglePassValues(() => ++comparerEnumerations)
                .OrderBy((left, right) => right.CompareTo(left));
            CollectionAssert.AreEqual(new[] { 5, 4, 3, 2, 1 }, byComparer);
            Assert.AreEqual(1, comparerEnumerations);
        }

        [Test]
        public void ShuffledPreservesSeededPermutationWithSingleEnumeration()
        {
            int[] values = { 5, 2, 3, 1, 4 };
            WyRandom expectedRandom = new(781UL);
            int[] expected = (int[])values.Clone();
            expected.Shuffle(expectedRandom);

            int enumerations = 0;
            WyRandom actualRandom = new(781UL);
            List<int> actual = SinglePassValues(() => ++enumerations).Shuffled(actualRandom);

            CollectionAssert.AreEqual(expected, actual);
            Assert.AreEqual(1, enumerations);
            Assert.AreEqual(expectedRandom.NextUint(), actualRandom.NextUint());
        }

        [Test]
        public void UnknownSizeSourcesReturnCompactLists()
        {
            List<int> ordered = SinglePassValues(() => { }).Ordered();
            List<int> byComparer = SinglePassValues(() => { })
                .OrderBy((left, right) => left.CompareTo(right));
            List<int> shuffled = SinglePassValues(() => { }).Shuffled(new WyRandom(781UL));

            Assert.AreEqual(5, ordered.Count);
            Assert.AreEqual(ordered.Count, ordered.Capacity);
            Assert.AreEqual(byComparer.Count, byComparer.Capacity);
            Assert.AreEqual(shuffled.Count, shuffled.Capacity);
        }

        [Test]
        public void InfiniteRepeatsSequence()
        {
            int[] values = { 1, 2 };
            int[] repeated = values.Infinite().Take(5).ToArray();
            CollectionAssert.AreEqual(new[] { 1, 2, 1, 2, 1 }, repeated);
        }

        [Test]
        public void InfiniteQueueMaintainsFifoOrder()
        {
            Queue<int> queue = new();
            queue.Enqueue(10);
            queue.Enqueue(20);
            queue.Enqueue(30);

            int[] repeated = queue.Infinite().Take(7).ToArray();
            CollectionAssert.AreEqual(new[] { 10, 20, 30, 10, 20, 30, 10 }, repeated);
        }

        [Test]
        public void InfiniteStackUsesEnumeratorOrder()
        {
            Stack<int> stack = new();
            stack.Push(1);
            stack.Push(2);
            stack.Push(3);

            int[] repeated = stack.Infinite().Take(6).ToArray();
            CollectionAssert.AreEqual(new[] { 3, 2, 1, 3, 2, 1 }, repeated);
        }

        [Test]
        public void InfiniteBuffersNonCollectionEnumerables()
        {
            IEnumerable<int> source = StreamingSequence();
            int[] repeated = source.Infinite().Take(6).ToArray();
            CollectionAssert.AreEqual(new[] { 0, 1, 0, 1, 0, 1 }, repeated);
        }

        [Test]
        public void InfiniteHandlesEmptyEnumerable()
        {
            IEnumerable<int> source = Array.Empty<int>();
            Assert.IsFalse(source.Infinite().GetEnumerator().MoveNext());
        }

        [Test]
        [Timeout(10_000)]
        public void InfiniteEndsWhenTheListBecomesEmpty([Values(true, false)] bool isReadOnlyList)
        {
            PcgRandom random = new(1692);
            for (int round = 0; round < 50; ++round)
            {
                List<int> values = Enumerable.Range(0, random.Next(1, 8)).ToList();
                int valueCount = values.Count;
                IEnumerable<int> source = isReadOnlyList ? values : new ListWithoutReadOnly(values);
                using IEnumerator<int> infinite = source.Infinite().GetEnumerator();
                int steps = random.Next(1, 20);
                for (int i = 0; i < steps; ++i)
                {
                    Assert.IsTrue(infinite.MoveNext());
                    Assert.AreEqual(i % valueCount, infinite.Current);
                }

                values.Clear();

                Assert.IsFalse(infinite.MoveNext());
            }
        }

        [Test]
        public void InfiniteBufferedSequenceSupportsMultipleEnumerations()
        {
            IEnumerable<int> infinite = StreamingSequence().Infinite();
            int[] first = infinite.Take(4).ToArray();
            int[] second = infinite.Take(4).ToArray();

            CollectionAssert.AreEqual(new[] { 0, 1, 0, 1 }, first);
            CollectionAssert.AreEqual(first, second);
        }

        [Test]
        public void PartitionSplitsIntoChunks()
        {
            int[] values = { 1, 2, 3, 4, 5 };
            List<int[]> partitions = new();
            foreach (List<int> chunk in values.Partition(2))
            {
                partitions.Add(chunk.ToArray());
            }

            Assert.AreEqual(3, partitions.Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, partitions[0]);
            CollectionAssert.AreEqual(new[] { 3, 4 }, partitions[1]);
            CollectionAssert.AreEqual(new[] { 5 }, partitions[2]);
        }

        [Test]
        public void PartitionReturnsConcreteListBatchesAndValidatesSizeImmediately()
        {
            IEnumerable<int> values = new[] { 1, 2, 3, 4, 5 };
            PartitionEnumerable<int> batches = values.Partition(2);
            using PartitionEnumerator<int> enumerator = batches.GetEnumerator();
            List<List<int>> actual = new();
            while (enumerator.MoveNext())
            {
                actual.Add(enumerator.Current);
            }

            Assert.AreEqual(3, actual.Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, actual[0]);
            CollectionAssert.AreEqual(new[] { 3, 4 }, actual[1]);
            CollectionAssert.AreEqual(new[] { 5 }, actual[2]);
            IEnumerable<IEnumerable<int>> legacyEnumerable = values.Partition(2);
            Assert.AreEqual(3, legacyEnumerable.Count());
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = values.Partition(0));
            Assert.Throws<ArgumentOutOfRangeException>(() => _ = values.Partition(-1));
        }

        [Test]
        public void PartitionDirectEnumerationOfEmptySourceDoesNotAllocate()
        {
            int[] values = Array.Empty<int>();
            GCAssert.DoesNotAllocate(() =>
            {
                foreach (List<int> batch in values.Partition(2))
                {
                    Assert.Fail("Empty source must not yield a partition.");
                }
            });
        }

        [Test]
        public void PartitionReturnsNoPartitionsForEmptySequence()
        {
            int[][] partitions = Array
                .Empty<int>()
                .Partition(3)
                .Select(chunk => chunk.ToArray())
                .ToArray();

            Assert.IsEmpty(partitions);
        }

        [Test]
        public void PartitionThrowsOnNonPositiveSize()
        {
            int[] values = { 1, 2, 3 };
            Assert.Throws<ArgumentOutOfRangeException>(() => values.Partition(0).ToArray());
            Assert.Throws<ArgumentOutOfRangeException>(() => values.Partition(-1).ToArray());
        }

        [Test]
        public void PartitionPooledDoesNotLeakADisposalSlotPerPartition()
        {
            List<int> values = new();
            for (int index = 0; index < 256; ++index)
            {
                values.Add(index);
            }

            /*
                Enumerator disposal must reclaim every partition lease; nested leases previously leaked one slot
                per partition for process lifetime.
            */
            EnumerateWithoutDisposing(values);
            EnumerateWithoutDisposing(values);

            int before = DisposalLeases.SlotsCreated;
            for (int repetition = 0; repetition < 32; ++repetition)
            {
                EnumerateWithoutDisposing(values);
            }

            int created = DisposalLeases.SlotsCreated - before;
            Assert.LessOrEqual(
                created,
                16,
                $"32 undisposed passes over 32 partitions each created {created} disposal slots. "
                    + "A leak here is hundreds; anything within the budget is another thread's "
                    + "lease, not this."
            );
        }

        [Test]
        public void PartitionPooledReleasesItsRentWhenTheSourceThrows()
        {
            int before = DisposalLeases.SlotsCreated;
            for (int repetition = 0; repetition < 32; ++repetition)
            {
                Assert.Throws<InvalidOperationException>(() =>
                {
                    foreach (
                        PooledResource<List<int>> partition in ThrowsPartWayThrough()
                            .PartitionPooled(4)
                    )
                    {
                        Assert.LessOrEqual(partition.resource.Count, 4);
                    }
                });
            }

            int created = DisposalLeases.SlotsCreated - before;
            Assert.LessOrEqual(
                created,
                16,
                $"32 throwing enumerations created {created} disposal slots. The rent is not in the "
                    + "enumerator's safety net until the partition is complete, so a source that "
                    + "throws mid-partition used to drop it entirely."
            );
        }

        [Test]
        public void PartitionPooledThrowsOnNonPositiveSize()
        {
            int[] values = { 1, 2, 3 };
            Assert.Throws<ArgumentOutOfRangeException>(() => values.PartitionPooled(0).ToArray());
            Assert.Throws<ArgumentOutOfRangeException>(() => values.PartitionPooled(-1).ToArray());
        }

        [Test]
        public void PartitionPooledReturnsIndependentPooledLists()
        {
            int[] values = { 1, 2, 3, 4, 5 };
            List<int[]> partitions = new();
            foreach (PooledResource<List<int>> pooled in values.PartitionPooled(2))
            {
                using PooledResource<List<int>> lease = pooled; // ensure return to pool
                partitions.Add(lease.resource.ToArray());
            }

            Assert.AreEqual(3, partitions.Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, partitions[0]);
            CollectionAssert.AreEqual(new[] { 3, 4 }, partitions[1]);
            CollectionAssert.AreEqual(new[] { 5 }, partitions[2]);
        }

        [Test]
        public void PartitionHandlesRemainingElementsWithoutPadding()
        {
            int[] values = Enumerable.Range(1, 7).ToArray();
            List<int[]> partitions = values.Partition(5).Select(chunk => chunk.ToArray()).ToList();

            Assert.AreEqual(2, partitions.Count);
            CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, partitions[0]);
            CollectionAssert.AreEqual(new[] { 6, 7 }, partitions[1]);
        }

        [Test]
        public void PartitionHandlesChunkSizeLargerThanSequence()
        {
            int[] values = { 1, 2, 3 };
            int[][] partitions = values.Partition(5).Select(chunk => chunk.ToArray()).ToArray();

            Assert.That(partitions.Length, Is.EqualTo(1));
            CollectionAssert.AreEqual(values, partitions[0]);
        }

        [Test]
        public void PartitionWithSizeOneProducesSingleElementChunks()
        {
            int[] values = { 9, 8, 7 };
            int[][] partitions = values.Partition(1).Select(chunk => chunk.ToArray()).ToArray();

            Assert.That(partitions.Length, Is.EqualTo(values.Length));
            for (int i = 0; i < values.Length; ++i)
            {
                CollectionAssert.AreEqual(new[] { values[i] }, partitions[i]);
            }
        }

        [Test]
        public void PartitionPooledRequiresDisposalToReturnBuffers()
        {
            int[] values = { 1, 2, 3, 4 };
            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> first = enumerator.Current;
            List<int> firstChunk = first.resource;
            int[] firstSnapshot = firstChunk.ToArray();
            CollectionAssert.AreEqual(new[] { 1, 2 }, firstSnapshot);

            Assert.IsTrue(enumerator.MoveNext());
            using PooledResource<List<int>> second = enumerator.Current;
            CollectionAssert.AreEqual(new[] { 3, 4 }, second.resource);

            first.Dispose();
            Assert.AreEqual(0, firstChunk.Count, "Disposed pooled list should be cleared.");
        }

        [Test]
        public void PartitionPooledReusesClearedBuffers()
        {
            int[] values = { 1, 2, 3, 4 };
            List<int> capturedBuffer = null;

            foreach (PooledResource<List<int>> pooled in values.PartitionPooled(2))
            {
                using PooledResource<List<int>> lease = pooled;
                if (capturedBuffer == null)
                {
                    capturedBuffer = lease.resource;
                }
            }

            Assert.IsTrue(capturedBuffer != null);
            Assert.AreEqual(0, capturedBuffer.Count);

            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();
            Assert.IsTrue(enumerator.MoveNext());
            using PooledResource<List<int>> leased = enumerator.Current;
            Assert.AreSame(
                capturedBuffer,
                leased.resource,
                "Buffers should be reused after disposal."
            );
            CollectionAssert.AreEqual(new[] { 1, 2 }, leased.resource);
        }

        [Test]
        public void PartitionPooledEnumeratorDisposesOutstandingChunks()
        {
            int[] values = { 1, 2, 3, 4 };
            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> chunk = enumerator.Current;
            List<int> buffer = chunk.resource;
            CollectionAssert.AreEqual(new[] { 1, 2 }, buffer);

            enumerator.Dispose();

            Assert.AreEqual(
                0,
                buffer.Count,
                "Enumerator disposal should release outstanding pooled lists."
            );
        }

        [TestCase(1, false, TestName = "PartitionPooled.DisposeFailure.OneChunk.ReturnsRent")]
        [TestCase(3, false, TestName = "PartitionPooled.DisposeFailure.ManyChunks.ReturnsRents")]
        [TestCase(
            3,
            true,
            TestName = "PartitionPooled.DisposeFailure.ReturnedChunk.ReturnsRemainingRents"
        )]
        public void PartitionPooledReturnsOutstandingChunksWhenSourceDisposalThrows(
            int chunkCount,
            bool returnFirst
        )
        {
            int disposalCount = 0;
            IEnumerator<PooledResource<List<int>>> enumerator = ThrowsOnDisposal(() =>
                    ++disposalCount
                )
                .PartitionPooled(2)
                .GetEnumerator();
            List<PooledResource<List<int>>> chunks = new();
            try
            {
                for (int index = 0; index < chunkCount; ++index)
                {
                    Assert.IsTrue(enumerator.MoveNext());
                    PooledResource<List<int>> chunk = enumerator.Current;
                    CollectionAssert.AreEqual(new[] { index * 2, index * 2 + 1 }, chunk.resource);
                    chunks.Add(chunk);
                }
                if (returnFirst)
                {
                    chunks[0].Dispose();
                }

                Assert.DoesNotThrow(() => enumerator.Dispose());
                Assert.AreEqual(1, disposalCount);
                foreach (PooledResource<List<int>> chunk in chunks)
                {
                    Assert.IsFalse(chunk.IsHeld);
                    CollectionAssert.IsEmpty(chunk.resource);
                }
                Assert.IsFalse(enumerator.Current.IsHeld);
                Assert.IsFalse(enumerator.MoveNext());
                Assert.DoesNotThrow(() => enumerator.Dispose());
                Assert.AreEqual(1, disposalCount);
            }
            finally
            {
                foreach (PooledResource<List<int>> chunk in chunks)
                {
                    chunk.Dispose();
                }
                enumerator.Dispose();
            }
        }

        [Test]
        public void PartitionPooledSourceCleanupDoesNotReplaceBatchFailure()
        {
            int disposalCount = 0;
            PooledResource<List<int>> captured = default;
            ApplicationException failure = new("Batch processing failed.");
            ApplicationException observed = Assert.Throws<ApplicationException>(() =>
            {
                foreach (
                    PooledResource<List<int>> batch in ThrowsOnDisposal(() => ++disposalCount)
                        .PartitionPooled(2)
                )
                {
                    captured = batch;
                    throw failure;
                }
            });
            Assert.AreSame(failure, observed);
            Assert.AreEqual(1, disposalCount);
            Assert.IsFalse(captured.IsHeld);
            CollectionAssert.IsEmpty(captured.resource);
        }

        [UnityTest]
        public IEnumerator PartitionPooledSupportsFrameDelayedDisposal()
        {
            int[] values = { 10, 11, 12, 13 };
            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> chunk = enumerator.Current;
            List<int> buffer = chunk.resource;
            CollectionAssert.AreEqual(new[] { 10, 11 }, buffer);

            yield return null;
            CollectionAssert.AreEqual(new[] { 10, 11 }, buffer);

            chunk.Dispose();
            Assert.AreEqual(
                0,
                buffer.Count,
                "Disposing after a frame should still release the pooled list."
            );
        }

        [UnityTest]
        public IEnumerator PartitionPooledReleasesChunksWhenExceptionOccurs()
        {
            int[] values = { 5, 6, 7, 8 };
            List<int> leakedBuffer = null;

            IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> chunk = enumerator.Current;
            leakedBuffer = chunk.resource;
            // Intentionally leak (no dispose) and mimic async work.
            yield return null;

            bool exceptionObserved = false;
            try
            {
                throw new InvalidOperationException("Simulated failure mid-enumeration.");
            }
            catch (InvalidOperationException)
            {
                exceptionObserved = true;
            }
            finally
            {
                enumerator.Dispose();
            }

            Assert.IsTrue(exceptionObserved, "The simulated failure should be observed.");
            Assert.IsTrue(leakedBuffer != null);
            Assert.AreEqual(
                0,
                leakedBuffer.Count,
                "Enumerator disposal should return leaked pooled lists even after exceptions."
            );
        }

        [UnityTest]
        public IEnumerator PartitionPooledHandlesMultipleOutstandingDisposals()
        {
            int[] values = { 1, 2, 3, 4, 5, 6 };
            using IEnumerator<PooledResource<List<int>>> enumerator = values
                .PartitionPooled(2)
                .GetEnumerator();

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> first = enumerator.Current;

            Assert.IsTrue(enumerator.MoveNext());
            PooledResource<List<int>> second = enumerator.Current;

            first.Dispose();
            Assert.AreEqual(0, first.resource.Count);

            enumerator.Dispose();
            Assert.AreEqual(0, second.resource.Count);
            yield break;
        }

        /* An IList that is not an IReadOnlyList, unlike the lists of .NET. */
        private sealed class ListWithoutReadOnly : IList<int>
        {
            public int Count => _values.Count;

            public bool IsReadOnly => false;

            public int this[int index]
            {
                get => _values[index];
                set => _values[index] = value;
            }

            private readonly List<int> _values;

            public ListWithoutReadOnly(List<int> values)
            {
                _values = values;
            }

            public void Add(int item)
            {
                _values.Add(item);
            }

            public void Clear()
            {
                _values.Clear();
            }

            public bool Contains(int item)
            {
                return _values.Contains(item);
            }

            public void CopyTo(int[] array, int arrayIndex)
            {
                _values.CopyTo(array, arrayIndex);
            }

            public IEnumerator<int> GetEnumerator()
            {
                foreach (int value in _values)
                {
                    yield return value;
                }
            }

            public int IndexOf(int item)
            {
                return _values.IndexOf(item);
            }

            public void Insert(int index, int item)
            {
                _values.Insert(index, item);
            }

            public bool Remove(int item)
            {
                return _values.Remove(item);
            }

            public void RemoveAt(int index)
            {
                _values.RemoveAt(index);
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }
    }
}
