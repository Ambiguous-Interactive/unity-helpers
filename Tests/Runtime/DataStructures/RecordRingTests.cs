// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
#if !SINGLE_THREADED && !UNITY_WEBGL
    using System.Threading;
    using Stopwatch = System.Diagnostics.Stopwatch;
#endif

    [TestFixture]
    [Category("Fast")]
    public sealed class RecordRingTests
    {
        private const int ProducerCount = 4;
        private const int RecordsPerProducer = 1024;
        private const int MaxRecord = 311;

        private static void AssertNext(RecordRing ring, byte[] expected)
        {
            byte[] destination = new byte[expected.Length];
            Assert.IsTrue(ring.TryRead(destination, out int actual));
            Assert.That(actual, Is.EqualTo(expected.Length));
            CollectionAssert.AreEqual(expected, destination);
        }

        private static int RecordLength(int producer, int sequence)
        {
            return 4 + (producer * 17 + sequence * 31) % (MaxRecord - 3);
        }

        private static int Fill(byte[] payload, int producer, int sequence)
        {
            int length = RecordLength(producer, sequence);
            payload[0] = (byte)producer;
            payload[1] = (byte)(sequence & 255);
            payload[2] = (byte)(sequence >> 8);
            payload.AsSpan(3, length - 3).Fill(unchecked((byte)(producer + sequence)));
            return length;
        }

        private static bool Verify(byte[] payload, int length, int[] received)
        {
            int producer = payload[0];
            int sequence = payload[1] | (payload[2] << 8);
            if (
                ProducerCount <= producer
                || sequence != received[producer]
                || length != RecordLength(producer, sequence)
            )
            {
                return false;
            }
            ++received[producer];
            byte expected = unchecked((byte)(producer + sequence));
            foreach (byte value in payload.AsSpan(3, length - 3))
            {
                if (value != expected)
                {
                    return false;
                }
            }
            return true;
        }

        [TestCase(0, 1)]
        [TestCase(-1, 1)]
        [TestCase(1, 0)]
        [TestCase(1, -1)]
        [TestCase(8, 9)]
        public void InvalidLimitsFailBeforeAllocation(int capacityBytes, int maxRecordBytes)
        {
            ArgumentOutOfRangeException failure = Assert.Throws<ArgumentOutOfRangeException>(() =>
                new RecordRing(capacityBytes, maxRecordBytes)
            );
            Assert.That(
                failure.ParamName,
                Is.EqualTo(capacityBytes <= 0 ? nameof(capacityBytes) : nameof(maxRecordBytes))
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void WholeRecordsSurviveRefusedWritesAndShortDestinations(bool singleProducer)
        {
            RecordRing ring = new(7, 5, singleProducer);
            Assert.That(ring.CapacityBytes, Is.EqualTo(7));
            Assert.That(ring.MaxRecordBytes, Is.EqualTo(5));
            byte[] payload = { 1, 2, 3, 4 };
            byte[] destination = { 9, 9, 9, 9, 9 };
            Assert.IsFalse(ring.TryRead(destination, out int length));
            Assert.That(length, Is.Zero);

            Assert.IsTrue(ring.TryWrite(payload));
            payload[0] = 5;
            Assert.IsTrue(ring.TryWrite(payload.AsSpan(0, 3)));
            payload.AsSpan().Clear();
            Assert.IsFalse(ring.TryWrite(ReadOnlySpan<byte>.Empty));
            Assert.IsFalse(ring.TryWrite(new byte[6]));
            Assert.IsFalse(ring.TryWrite(new byte[1]));
            Assert.That(ring.DroppedRecords, Is.EqualTo(3));
            Assert.That(ring.DroppedBytes, Is.EqualTo(7));

            Assert.IsFalse(ring.TryRead(destination.AsSpan(0, 3), out length));
            Assert.That(length, Is.EqualTo(4));
            CollectionAssert.AreEqual(new byte[] { 9, 9, 9, 9, 9 }, destination);
            Assert.IsTrue(ring.TryRead(destination, out length));
            Assert.That(length, Is.EqualTo(4));
            CollectionAssert.AreEqual(new byte[] { 1, 2, 3, 4, 9 }, destination);
            Assert.IsTrue(ring.TryRead(destination, out length));
            Assert.That(length, Is.EqualTo(3));
            CollectionAssert.AreEqual(new byte[] { 5, 2, 3, 4, 9 }, destination);
            Assert.IsFalse(ring.TryRead(destination, out length));
            Assert.That(length, Is.Zero);
            Assert.That(ring.DroppedRecords, Is.EqualTo(3));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void FragmentedSpaceCannotSplitAPayloadOrOverwriteTheOldest(bool singleProducer)
        {
            RecordRing ring = new(16, 10, singleProducer);
            byte[] a = { 1, 2, 3, 4, 5 };
            byte[] b = { 6, 7, 8, 9, 10, 11, 12 };
            byte[] c = { 13, 14, 15, 16, 17 };
            Assert.IsTrue(ring.TryWrite(a));
            Assert.IsTrue(ring.TryWrite(b));
            AssertNext(ring, a);

            // Four bytes at the end and five at the start cannot hold a six-byte record.
            Assert.IsFalse(ring.TryWrite(new byte[6]));
            Assert.IsTrue(ring.TryWrite(c));
            Assert.IsFalse(ring.TryWrite(new byte[1]));
            AssertNext(ring, b);
            Assert.IsTrue(ring.TryWrite(b));
            AssertNext(ring, c);
            AssertNext(ring, b);
            Assert.That(ring.DroppedRecords, Is.EqualTo(2));
            Assert.That(ring.DroppedBytes, Is.EqualTo(7));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AnEmptyRingCanUseItsEntireCapacityFromAnyPosition(bool singleProducer)
        {
            RecordRing ring = new(17, 17, singleProducer);
            byte[] whole = new byte[17];
            whole.AsSpan().Fill(42);
            for (int position = 1; position < whole.Length; ++position)
            {
                byte[] prefix = new byte[position];
                Assert.IsTrue(ring.TryWrite(prefix));
                AssertNext(ring, prefix);
                Assert.IsTrue(ring.TryWrite(whole));
                AssertNext(ring, whole);
            }
            Assert.That(ring.DroppedRecords, Is.Zero);
            RecordRing smallest = new(1, 1, singleProducer);
            byte[] item = { 23 };
            Assert.IsTrue(smallest.TryWrite(item));
            Assert.IsFalse(smallest.TryWrite(item));
            AssertNext(smallest, item);
            Assert.IsTrue(smallest.TryWrite(item));
            AssertNext(smallest, item);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NeighboringShortAndLongLengthsRemainDistinctAcrossWraps(bool singleProducer)
        {
            RecordRing ring = new(1024, 512, singleProducer);
            byte[] a = new byte[254];
            byte[] b = new byte[255];
            byte[] c = new byte[256];
            byte[] d = new byte[259];
            a.AsSpan().Fill(1);
            b.AsSpan().Fill(2);
            c.AsSpan().Fill(3);
            d.AsSpan().Fill(4);
            for (int round = 0; round < 4; ++round)
            {
                Assert.IsTrue(ring.TryWrite(a));
                Assert.IsTrue(ring.TryWrite(b));
                Assert.IsTrue(ring.TryWrite(c));
                Assert.IsTrue(ring.TryWrite(d));
                AssertNext(ring, a);
                Assert.IsFalse(ring.TryRead(a, out int required));
                Assert.That(required, Is.EqualTo(255));
                AssertNext(ring, b);
                AssertNext(ring, c);
                AssertNext(ring, d);
            }
            Assert.IsTrue(ring.TryWrite(new byte[512]));
            Assert.IsTrue(ring.TryWrite(a));
            Assert.IsTrue(ring.TryWrite(c));
            AssertNext(ring, new byte[512]);
            Assert.IsTrue(ring.TryWrite(d));
            AssertNext(ring, a);
            AssertNext(ring, c);
            AssertNext(ring, d);
            Assert.That(ring.DroppedRecords, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SteadyStateTransfersAndRefusalsDoNotAllocate(bool singleProducer)
        {
            RecordRing ring = new(512, 256, singleProducer);
            byte[] payload = new byte[256];
            byte[] destination = new byte[256];
            const int warmup = 8;
            const int measured = 128;
            int transfers = 0;
            GCAssert.DoesNotAllocate(
                () =>
                {
                    if (
                        ring.TryWrite(payload)
                        && ring.TryWrite(payload)
                        && !ring.TryWrite(payload)
                        && ring.TryRead(destination, out int first)
                        && ring.TryRead(destination, out int second)
                        && first + second == destination.Length * 2
                    )
                    {
                        ++transfers;
                    }
                },
                warmupIterations: warmup,
                measuredIterations: measured
            );
            Assert.That(transfers, Is.EqualTo(warmup + measured));
            Assert.That(ring.DroppedRecords, Is.EqualTo(transfers));
            Assert.That(ring.DroppedBytes, Is.EqualTo(transfers * payload.Length));
        }

        [Test]
        [Timeout(60000)]
        public void ProducersDeliverEveryAcceptedRecordOnceAndCountEveryRefusal()
        {
            RecordRing ring = new(4093, MaxRecord);
            int[] received = new int[ProducerCount];
            long[] retries = new long[ProducerCount];
            long[] bytes = new long[ProducerCount];
            byte[] destination = new byte[MaxRecord];
            bool intact = true;
#if SINGLE_THREADED || UNITY_WEBGL
            byte[] payload = new byte[MaxRecord];
            int retryBudget = ProducerCount * RecordsPerProducer;
            for (int sequence = 0; sequence < RecordsPerProducer; ++sequence)
            {
                for (int producer = 0; producer < ProducerCount; ++producer)
                {
                    int length = Fill(payload, producer, sequence);
                    while (!ring.TryWrite(payload.AsSpan(0, length)))
                    {
                        ++retries[producer];
                        bytes[producer] += length;
                        if (--retryBudget < 0 || !ring.TryRead(destination, out int actual))
                        {
                            Assert.Fail("A sequential producer could neither publish nor drain.");
                            return;
                        }
                        if (!Verify(destination, actual, received))
                        {
                            intact = false;
                        }
                    }
                }
            }
#else
            using Barrier ready = new(ProducerCount + 1);
            Exception[] failures = new Exception[ProducerCount];
            Thread[] workers = new Thread[ProducerCount];
            int completed = 0;
            int stop = 0;
            long deadline = Stopwatch.GetTimestamp() + 30L * Stopwatch.Frequency;
            for (int index = 0; index < ProducerCount; ++index)
            {
                int producer = index;
                workers[index] = ProgressJoin.CreateWorker(() =>
                {
                    try
                    {
                        byte[] payload = new byte[MaxRecord];
                        if (!ready.SignalAndWait(TimeSpan.FromSeconds(10)))
                        {
                            throw new TimeoutException("Producer start timed out.");
                        }
                        for (int sequence = 0; sequence < RecordsPerProducer; ++sequence)
                        {
                            int length = Fill(payload, producer, sequence);
                            while (!ring.TryWrite(payload.AsSpan(0, length)))
                            {
                                ++retries[producer];
                                bytes[producer] += length;
                                if (
                                    Volatile.Read(ref stop) != 0
                                    || deadline <= Stopwatch.GetTimestamp()
                                )
                                {
                                    return;
                                }
                                Thread.Yield();
                            }
                        }
                    }
                    catch (Exception failure)
                    {
                        failures[producer] = failure;
                    }
                    finally
                    {
                        Interlocked.Increment(ref completed);
                    }
                });
                workers[index].Start();
            }

            bool started = ready.SignalAndWait(TimeSpan.FromSeconds(10));
            while (
                Volatile.Read(ref completed) < ProducerCount && Stopwatch.GetTimestamp() < deadline
            )
            {
                if (ring.TryRead(destination, out int actual))
                {
                    if (!Verify(destination, actual, received))
                    {
                        intact = false;
                    }
                }
                else
                {
                    Thread.Yield();
                }
            }
            Volatile.Write(ref stop, 1);
            foreach (Thread worker in workers)
            {
                Assert.That(
                    ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(5), out string leak),
                    Is.True,
                    leak
                );
            }
            Assert.IsTrue(started);
            foreach (Exception failure in failures)
            {
                Assert.That(failure, Is.Null);
            }
#endif
            int drainBudget = ProducerCount * RecordsPerProducer;
            while (ring.TryRead(destination, out int lengthRead))
            {
                if (--drainBudget < 0)
                {
                    Assert.Fail("The reader returned more records than the producers submitted.");
                    return;
                }
                if (!Verify(destination, lengthRead, received))
                {
                    intact = false;
                }
            }
            Assert.IsTrue(intact, "A committed payload was torn, duplicated or reordered.");
            long refused = 0;
            long refusedBytes = 0;
            for (int producer = 0; producer < ProducerCount; ++producer)
            {
                Assert.That(received[producer], Is.EqualTo(RecordsPerProducer));
                refused += retries[producer];
                refusedBytes += bytes[producer];
            }
            Assert.That(ring.DroppedRecords, Is.EqualTo(refused));
            Assert.That(ring.DroppedBytes, Is.EqualTo(refusedBytes));
        }
    }
}
