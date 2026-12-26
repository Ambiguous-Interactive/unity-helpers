// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools.Constraints;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using Is = UnityEngine.TestTools.Constraints.Is;

    [TestFixture]
    [Category("Fast")]
    public sealed class CyclicBufferRangeTests
    {
        private static void AssertSame(CyclicBuffer<int> expected, CyclicBuffer<int> actual)
        {
            Assert.AreEqual(expected.Capacity, actual.Capacity);
            Assert.AreEqual(expected.Count, actual.Count);
            CollectionAssert.AreEqual(expected, actual);
            CyclicBuffer<int>.CyclicBufferEnumerator iterator = actual.GetEnumerator();
            iterator.MoveNext();
            iterator.Reset();
            for (int index = 0; index < expected.Count; ++index)
            {
                Assert.IsTrue(iterator.MoveNext());
                Assert.AreEqual(expected[index], actual[index]);
                Assert.AreEqual(expected[index], iterator.Current);
            }
            Assert.IsFalse(iterator.MoveNext());
        }

        private static void Append(CyclicBuffer<int> expected, CyclicBuffer<int> actual, int[] data)
        {
            foreach (int value in data)
            {
                expected.Add(value);
            }
            actual.AddRange(data);
            AssertSame(expected, actual);
        }

        private static void RecordWindows(CyclicBuffer<long> ring, long[] samples)
        {
            foreach (long sample in samples)
            {
                ring.Add(sample);
            }
            ring.Clear();
            ring.AddRange(samples);
            ring.AddRange(new ReadOnlySpan<long>(samples, 1, samples.Length - 1));
            ring.AddRange(samples);
        }

        [Test]
        public void ReservePreservesLiveEntriesAndRejectsImpossibleRequests()
        {
            CyclicBuffer<int> ring = new(8) { 1, 2, 3 };
            Assert.IsTrue(ring.TryPopFront(out _));
            Assert.IsTrue(ring.TryReserve(7));
            ring.Reserve(8);
            ring.Reserve(0);
            Assert.IsTrue(ring.TryReserve(8));
            Assert.IsTrue(ring.TryReserve(0));
            ring.Reserve(-1);
            ring.Reserve(9);
            Assert.IsFalse(ring.TryReserve(-1));
            Assert.IsFalse(ring.TryReserve(9));
            Assert.IsFalse(ring.TryReserve(int.MinValue));
            Assert.IsFalse(ring.TryReserve(int.MaxValue));
            Assert.AreEqual(8, ring.Capacity);
            Assert.AreEqual(2, ring.Count);
            CollectionAssert.AreEqual(new[] { 2, 3 }, ring);
            ring.AddRange(new[] { 4, 5, 6, 7, 8 });
            ring.Add(9);
            CollectionAssert.AreEqual(new[] { 2, 3, 4, 5, 6, 7, 8, 9 }, ring);

            CyclicBuffer<int> empty = new(0);
            Assert.IsTrue(empty.TryReserve(0));
            Assert.IsFalse(empty.TryReserve(1));
            empty.Reserve(1);
            Assert.AreEqual(0, empty.Capacity);
            Assert.AreEqual(0, empty.Count);
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        [TestCase(5)]
        [TestCase(16)]
        [TestCase(int.MaxValue)]
        public void BatchesMatchSingleAddsThroughHolesWrapAndResize(int capacity)
        {
            CyclicBuffer<int> expected = new(capacity);
            CyclicBuffer<int> actual = new(capacity);
            actual.Reserve(Math.Min(capacity, 4));
            Append(expected, actual, new[] { 1, 2, 3, 4 });
            if (0 < expected.Count)
            {
                expected.RemoveAt(0);
                actual.RemoveAt(0);
            }
            int[] source = { -1, 5, 6, 7, 8, 9, 10, -2 };
            ReadOnlySpan<int> slice = new(source, 1, 6);
            foreach (int value in slice)
            {
                expected.Add(value);
            }
            actual.AddRange(slice);
            AssertSame(expected, actual);

            if (0 < expected.Count)
            {
                expected.RemoveAt(expected.Count - 1);
                actual.RemoveAt(actual.Count - 1);
            }
            Assert.AreEqual(expected.TryPopBack(out int last), actual.TryPopBack(out int back));
            Assert.AreEqual(last, back);
            Assert.AreEqual(expected.TryPopFront(out int first), actual.TryPopFront(out int front));
            Assert.AreEqual(first, front);
            Append(expected, actual, new[] { 11, 12 });
            actual.AddRange(null);
            actual.AddRange(Array.Empty<int>());
            actual.AddRange(ReadOnlySpan<int>.Empty);
            AssertSame(expected, actual);

            expected.Resize(3);
            actual.Resize(3);
            Append(expected, actual, source);
            expected.Resize(7);
            actual.Resize(7);
            Append(expected, actual, new[] { 13, 14, 15, 16 });
            expected.Clear();
            actual.Clear();
            Append(expected, actual, new[] { 17, 18 });
        }

        [Test]
        public void CovariantArrayAppendsThenWrapsWithoutChangingReferences()
        {
            object[] input = new string[] { "a", "b", "c", "d" };
            CyclicBuffer<object> ring = new(6);
            ring.AddRange(input);
            CollectionAssert.AreEqual(input, ring);
            ring.AddRange(input);
            ring.AddRange(null);
            ring.AddRange(Array.Empty<object>());
            CollectionAssert.AreEqual(new[] { "c", "d", "a", "b", "c", "d" }, ring);
            ring.AddRange(new ReadOnlySpan<object>(input, 1, 2));
            CollectionAssert.AreEqual(new[] { "a", "b", "c", "d", "b", "c" }, ring);
            Assert.AreSame(input[1], ring[4]);
            Assert.AreSame(input[2], ring[5]);
        }

        [Test]
        public void OversizedBatchPreservesSerializedPositionAndReleasesDiscardedSlots()
        {
            CyclicBuffer<string> expected = new(5) { "old", "older" };
            CyclicBuffer<string> actual = new(5) { "old", "older" };
            string[] batch = { "evicted", "lost", "a", "b", "c", "d", "e" };
            foreach (string item in batch)
            {
                expected.Add(item);
            }
            actual.AddRange(batch);
            Assert.IsTrue(expected.TryPopFront(out _));
            Assert.IsTrue(actual.TryPopFront(out _));
            string saved = JsonUtility.ToJson(actual);
            StringAssert.Contains("\"_position\"", saved);
            Assert.AreEqual(JsonUtility.ToJson(expected), saved);
            StringAssert.DoesNotContain("old", saved);
            StringAssert.DoesNotContain("evicted", saved);
            StringAssert.DoesNotContain("\"a\"", saved);
            CyclicBuffer<string> restored = new(0);
            JsonUtility.FromJsonOverwrite(saved, restored);
            restored.Add("f");
            CollectionAssert.AreEqual(new[] { "b", "c", "d", "e", "f" }, restored);
        }

        [Test]
        public void UnityRecorderSeesNoAllocationInReservedWindows()
        {
            // The Unity recorder can observe allocations even when the thread counter is inert.
            AllocationProbe.IgnoreWhenUnmeasurable();
            const int windowSize = 128;
            long[] samples = new long[windowSize];
            samples[0] = 42;
            RecordWindows(new CyclicBuffer<long>(windowSize), samples);

            CyclicBuffer<long> ring = new(windowSize);
            ring.Reserve(windowSize);
            ring.Reserve(1);
            Assert.That(() => RecordWindows(ring, samples), Is.Not.AllocatingGCMemory());
            Assert.AreEqual(windowSize, ring.Count);
            Assert.AreEqual(42L, ring[0]);
        }

        [Test]
        public void ReservedFirstWindowAndReusedBatchesDoNotAllocate()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            const int windowSize = 128;
            long[] samples = new long[windowSize];
            samples[0] = 42;
            RecordWindows(new CyclicBuffer<long>(windowSize), samples);
            long minimum = long.MaxValue;
            for (int trial = 0; trial < ThreadAllocationCounter.MinimumSampleCount; ++trial)
            {
                CyclicBuffer<long> ring = new(windowSize);
                ring.Reserve(windowSize);
                ring.Reserve(1);
                long before = ThreadAllocationCounter.Read();
                RecordWindows(ring, samples);
                long allocated = ThreadAllocationCounter.Read() - before;
                minimum = Math.Min(minimum, allocated);
                Assert.AreEqual(windowSize, ring.Count);
                Assert.AreEqual(42L, ring[0]);
            }
            Assert.AreEqual(0L, minimum);
        }
    }
}
