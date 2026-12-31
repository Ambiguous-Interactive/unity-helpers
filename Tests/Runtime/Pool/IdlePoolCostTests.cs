// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Pool
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using WallstopStudios.UnityHelpers.TestSupport;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Holds pools nobody rents from to a small cost, and their first rent to a correct start.</summary>
    /// <remarks>
    /// A pool's usage history holds 66 buckets of 32 bytes, so any operation that creates one
    /// allocates more than <see cref="HistoryBytes"/>. Each first read needs an element type that
    /// nothing else in the domain has used.
    /// </remarks>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [Timeout(60000)]
    public sealed class IdlePoolCostTests
    {
        private const int HistoryBytes = 66 * 32;
        private const int WarmRents = 1024;
        private const string AlreadyUsed =
            "An earlier run in this domain already used these element types.";

        private bool _wasMemoryPressureEnabled;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadList<T>()
        {
            return Buffers<T>.List;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadStack<T>()
        {
            return Buffers<T>.Stack;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadSortedSet<T>()
        {
            return SetBuffers<T>.SortedSet;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object ReadDictionary<T>()
        {
            return DictionaryBuffer<int, T>.Dictionary;
        }

        private static void RentList<T>()
        {
            using PooledResource<List<T>> lease = Buffers<T>.List.Get(out List<T> list);
            RequireEmpty(list.Count);
            list.Add(default);
        }

        private static void RentHashSet<T>()
        {
            using PooledResource<HashSet<T>> lease = Buffers<T>.HashSet.Get(out HashSet<T> set);
            RequireEmpty(set.Count);
            set.Add(default);
        }

        private static void RentQueue<T>()
        {
            using PooledResource<Queue<T>> lease = Buffers<T>.Queue.Get(out Queue<T> queue);
            RequireEmpty(queue.Count);
            queue.Enqueue(default);
        }

        private static void RentStack<T>()
        {
            using PooledResource<Stack<T>> lease = Buffers<T>.Stack.Get(out Stack<T> stack);
            RequireEmpty(stack.Count);
            stack.Push(default);
        }

        // An NUnit assertion allocates, and these rents are measured.
        private static void RequireEmpty(int count)
        {
            if (count != 0)
            {
                throw new InvalidOperationException($"A rented collection held {count} items.");
            }
        }

        private static long Measure(Action body)
        {
            long before = ThreadAllocationCounter.Read();
            body();
            return ThreadAllocationCounter.Read() - before;
        }

        private static long LeastFirstRead(params Func<object>[] reads)
        {
            long least = long.MaxValue;
            foreach (Func<object> read in reads)
            {
                long before = ThreadAllocationCounter.Read();
                object pool = read();
                long bytes = ThreadAllocationCounter.Read() - before;
                Assert.IsTrue(pool != null);
                if (bytes == 0)
                {
                    Assert.Ignore(AlreadyUsed);
                }
                least = Math.Min(least, bytes);
            }
            return least;
        }

        private static void CheckEachKindPaysForItself<T>(params string[] order)
        {
            Dictionary<string, Action> rents = new Dictionary<string, Action>
            {
                [nameof(Buffers<T>.List)] = RentList<T>,
                [nameof(Buffers<T>.HashSet)] = RentHashSet<T>,
                [nameof(Buffers<T>.Queue)] = RentQueue<T>,
                [nameof(Buffers<T>.Stack)] = RentStack<T>,
            };
            if (Buffers<T>.List.GetStatistics().RentCount != 0)
            {
                Assert.Ignore(AlreadyUsed);
            }

            foreach (string kind in order)
            {
                Assert.IsTrue(rents.TryGetValue(kind, out Action rent), kind);
                long first = Measure(rent);
                long warm = ThreadAllocationCounter.MinimumAllocatedBytes(() =>
                {
                    for (int index = 0; index < WarmRents; ++index)
                    {
                        rent();
                    }
                });
                TestContext.WriteLine($"{typeof(T).Name} {kind}: first {first} B, warm {warm} B");
                Assert.GreaterOrEqual(first, HistoryBytes, kind);
                Assert.AreEqual(0, warm, kind);
            }
        }

        private static WallstopGenericPool<object> CreatePool(
            Func<float> clock,
            int preWarmCount = 0
        )
        {
            return new WallstopGenericPool<object>(
                () => new object(),
                preWarmCount,
                options: new PoolOptions<object> { TimeProvider = clock }
            );
        }

        private static int CountRegistrations(object pool)
        {
            int count = 0;
            lock (GlobalPoolRegistry.RegistryLock)
            {
                foreach (PoolRegistration registration in GlobalPoolRegistry.RegisteredPools)
                {
                    if (
                        registration.Pool.TryGetTarget(out GlobalPoolRegistry.IPurgeable target)
                        && ReferenceEquals(target, pool)
                    )
                    {
                        ++count;
                    }
                }
            }
            return count;
        }

        /*
         * A returned local slot is the next one a scratch lease would reuse. Its generation
         * catches even a balanced lease on a warm pool, independently of the GC recorder.
         */
        private static (int Removed, long Advances) ObservePurge(Func<int> purge)
        {
            DisposalLease probe = DisposalLeases.Acquire();
            try
            {
                int slot = probe._slot;
                bool released = probe.TryClaim();
                long before = DisposalLeases.CurrentGeneration(slot);
                int removed = purge();
                long after = DisposalLeases.CurrentGeneration(slot);
                Assert.IsTrue(released);
                return (removed, after - before);
            }
            finally
            {
                probe.TryClaim();
            }
        }

#if !SINGLE_THREADED
        private static void RunTogether(int workerCount, Action<int, Barrier> body)
        {
            using Barrier barrier = new Barrier(workerCount);
            Exception[] failures = new Exception[workerCount];
            Thread[] workers = new Thread[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                int slot = worker;
                workers[slot] = ProgressJoin.CreateWorker(() =>
                {
                    try
                    {
                        body(slot, barrier);
                    }
                    catch (Exception exception)
                    {
                        failures[slot] = exception;
                    }
                });
                workers[slot].Start();
            }
            foreach (Thread worker in workers)
            {
                Assert.IsTrue(
                    ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(30), out string leak),
                    leak
                );
            }
            CollectionAssert.AreEqual(new Exception[workerCount], failures);
        }

        private static void Meet(Barrier barrier)
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(20)))
            {
                throw new TimeoutException("Another worker never reached the barrier.");
            }
        }
#endif

        [SetUp]
        public void SetUp()
        {
            _wasMemoryPressureEnabled = MemoryPressureMonitor.Enabled;
            MemoryPressureMonitor.Enabled = false;
            RentList<int>();
            RentStack<int>();
        }

        [TearDown]
        public void TearDown()
        {
            MemoryPressureMonitor.Enabled = _wasMemoryPressureEnabled;
        }

        [Test]
        public void FirstReadOfBuffersCreatesNoUsageHistory()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();

            long structs = LeastFirstRead(
                ReadList<Value<byte>>,
                ReadStack<Value<short>>,
                ReadList<Value<long>>
            );
            long classes = LeastFirstRead(
                ReadList<Reference<byte>>,
                ReadStack<Reference<short>>,
                ReadList<Reference<long>>
            );

            TestContext.WriteLine($"First read: struct {structs} B, class {classes} B");
            Assert.Less(structs, 4 * HistoryBytes);
            Assert.Less(classes, 4 * HistoryBytes);
        }

        [Test]
        public void FirstReadOfSetAndDictionaryPoolsCreatesNoComparerCache()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();

            long sets = LeastFirstRead(
                ReadSortedSet<Value<byte>>,
                ReadSortedSet<Reference<byte>>,
                ReadSortedSet<Value<short>>
            );
            long dictionaries = LeastFirstRead(
                ReadDictionary<Value<byte>>,
                ReadDictionary<Reference<byte>>,
                ReadDictionary<Value<short>>
            );

            TestContext.WriteLine($"First read: set {sets} B, dictionary {dictionaries} B");
            Assert.Less(sets, 2 * HistoryBytes);
            Assert.Less(dictionaries, 3 * HistoryBytes);
        }

        [Test]
        public void EachBuffersKindPaysForItsHistoryAtItsOwnFirstRentInAnyOrder()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            const string list = nameof(Buffers<int>.List);
            const string set = nameof(Buffers<int>.HashSet);
            const string queue = nameof(Buffers<int>.Queue);
            const string stack = nameof(Buffers<int>.Stack);

            CheckEachKindPaysForItself<Value<int>>(list, set, queue, stack);
            CheckEachKindPaysForItself<Reference<int>>(list, set, queue, stack);
            CheckEachKindPaysForItself<Value<uint>>(stack, queue, set, list);
            CheckEachKindPaysForItself<Reference<uint>>(stack, queue, set, list);
            CheckEachKindPaysForItself<Value<char>>(queue, list, stack, set);
            CheckEachKindPaysForItself<Reference<char>>(set, stack, list, queue);
        }

        [Test]
        public void NeverRentedPoolCreatesNoUsageHistory()
        {
            Func<object> producer = () => new object();
            List<object> pools = new List<object>(16);
            Action create = () => pools.Add(new WallstopGenericPool<object>(producer));
            create();

            long bytes = ThreadAllocationCounter.MinimumAllocatedBytes(create);

            TestContext.WriteLine($"Creating a pool: {bytes} B");
            Assert.Less(bytes, HistoryBytes / 2);
        }

        [Test]
        public void PrewarmedPoolRentsForTheFirstTimeWithoutAllocating()
        {
            WallstopGenericPool<object>[] pools = new WallstopGenericPool<object>[
                ThreadAllocationCounter.MinimumSampleCount + 1
            ];
            int poolCount = pools.Length;
            for (int index = 0; index < poolCount; ++index)
            {
                pools[index] = CreatePool(() => 1f, preWarmCount: 1);
            }
            int next = 0;
            Action rent = () => pools[next++].Get().Dispose();
            rent();

            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(rent));
            Assert.AreEqual(poolCount, next);
        }

        [Test]
        public void NeverRentedPoolReportsZeroAndPurgesNothingWithoutCreatingItsHistory()
        {
            float clock = 1f;
            Func<float> readClock = () => clock;
            using (WallstopGenericPool<object> warmup = CreatePool(readClock))
            {
                warmup.Get().Dispose();
            }
            using WallstopGenericPool<object> pool = CreatePool(readClock);
            PoolStatistics statistics = default;
            int purged = 0;
            Action useWithoutRenting = () =>
            {
                clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds;
                statistics = pool.GetStatistics();
                purged += pool.Purge() + pool.ForceFullPurge() + pool.PurgeForBudget(10);
                purged += pool.Purge(PurgeReason.MemoryPressure, ignoreHysteresis: true);
                purged += pool.ForceFullPurge(PurgeReason.IdleTimeout);
                ((IAutomaticPoolMaintenance)pool).Maintain();
            };

            long unused = ThreadAllocationCounter.MinimumAllocatedBytes(useWithoutRenting);
            long firstRent = Measure(() => pool.Get().Dispose());

            Assert.AreEqual(0, unused);
            Assert.AreEqual(0, purged);
            Assert.AreEqual(default(PoolStatistics), statistics);
            Assert.GreaterOrEqual(firstRent, HistoryBytes);
            Assert.AreEqual(1, pool.GetStatistics().RentCount);
            Assert.AreEqual(1, pool.GetStatistics().ReturnCount);
        }

        [TestCase(0, TestName = "EmergencyCleanup.Empty")]
        [TestCase(1, TestName = "EmergencyCleanup.BelowMinimum")]
        [TestCase(2, TestName = "EmergencyCleanup.AtMinimum")]
        public void EmergencyCleanupSkipsSnapshotsWhenNothingCanLeave(int items)
        {
            int notifications = 0;
            using WallstopGenericPool<object> pool = CreatePool(() => 1f, items);
            pool.MinRetainCount = 2;
            pool.OnPurge = (_, _) => ++notifications;

            Assert.AreEqual(
                (0, 0L),
                ObservePurge(() => pool.ForceFullPurge(PurgeReason.MemoryPressure, true))
            );
            Assert.AreEqual((0, 0L), ObservePurge(() => pool.PurgeCritical(1f)));
            Assert.AreEqual((0, 0L), ObservePurge(() => pool.PurgeForBudget(int.MaxValue)));
            Assert.AreEqual(items, pool.CurrentPooledCount);
            Assert.AreEqual(0, notifications);
            Assert.AreEqual(0, pool.GetStatistics().FullPurgeOperations);
        }

        [Test]
        public void UnobservedPurgesKeepTheOldestItemsWithoutTakingASnapshot()
        {
            int next = 0;
            using WallstopGenericPool<int> pool = new(
                () => ++next,
                preWarmCount: 10,
                options: new PoolOptions<int>
                {
                    MinRetainCount = 2,
                    Triggers = PurgeTrigger.Explicit,
                }
            );

            Assert.AreEqual((2, 0L), ObservePurge(() => pool.PurgeForBudget(2)));
            pool.MinRetainCount = 6;
            Assert.AreEqual(
                (2, 0L),
                ObservePurge(() => pool.Purge(PurgeReason.SceneUnloaded, true))
            );
            pool.MinRetainCount = 4;
            Assert.AreEqual(
                (2, 0L),
                ObservePurge(() => pool.ForceFullPurge(PurgeReason.MemoryPressure, true))
            );
            pool.MinRetainCount = 2;
            Assert.AreEqual((2, 0L), ObservePurge(() => pool.PurgeCritical(1f)));
            PoolStatistics statistics = pool.GetStatistics();
            Assert.AreEqual(8, statistics.PurgeCount);
            Assert.AreEqual(3, statistics.FullPurgeOperations);
            Assert.AreEqual(2, pool.CurrentPooledCount);
            using PooledResource<int> second = pool.Get(out int newest);
            using PooledResource<int> first = pool.Get(out int oldest);
            Assert.AreEqual(2, newest);
            Assert.AreEqual(1, oldest);
        }

        [TestCase(false, TestName = "EmergencyCleanup.PurgeObserver")]
        [TestCase(true, TestName = "EmergencyCleanup.DisposalObserver")]
        public void ASingleObserverStillReceivesTheDetachedBatchNewestFirst(bool disposal)
        {
            int next = 0;
            List<int> notifications = new();
            using WallstopGenericPool<int> pool = new(
                () => ++next,
                preWarmCount: 5,
                onDisposal: disposal ? notifications.Add : null,
                options: new PoolOptions<int> { MinRetainCount = 2 }
            );
            if (!disposal)
            {
                pool.OnPurge = (item, _) => notifications.Add(item);
            }

            (int removed, long advances) = ObservePurge(() =>
                pool.ForceFullPurge(PurgeReason.MemoryPressure, true)
            );
            Assert.AreEqual(3, removed);
            Assert.AreEqual(
                2L,
                advances,
                "The observation must see a lease even after its return."
            );
            CollectionAssert.AreEqual(new[] { 5, 4, 3 }, notifications);
            Assert.AreEqual(2, pool.CurrentPooledCount);
        }

        [Test]
        public void LargeUnobservedEmergencyCleanupDoesNotAllocateAnotherCopy()
        {
            const int count = PurgeBuffer<object>.MaximumRetainedCapacity + 1;
            using WallstopGenericPool<object> warm = CreatePool(() => 1f, count);
            using WallstopGenericPool<object> pool = CreatePool(() => 1f, count);
            warm.MinRetainCount = 0;
            pool.MinRetainCount = 0;
            int removed = 0;
            WallstopGenericPool<object> target = warm;
            Action purge = () => removed = target.ForceFullPurge(PurgeReason.MemoryPressure, true);
            purge();
            Assert.AreEqual(count, removed);

            target = pool;
            removed = 0;
            AllocationMeasurement measured = AllocationMeasurement.Of(
                purge,
                BlindCounterPolicy.Report
            );

            Assert.AreEqual(count, removed);
            Assert.AreEqual(0, pool.CurrentPooledCount);
            if (!measured.CanSee)
            {
                Assert.Ignore(measured.Describe());
            }
            Assert.AreEqual(0, measured.Bytes, measured.Describe());
            Assert.AreEqual(0, measured.Events, measured.Describe());
        }

        [Test]
        public void PoolStaysRegisteredExactlyOnceUntilDisposed()
        {
            WallstopGenericPool<object> pool = CreatePool(() => 1f);
            Assert.AreEqual(1, CountRegistrations(pool));

            pool.GetStatistics();
            pool.Purge();
            Assert.AreEqual(1, CountRegistrations(pool));

            pool.Get().Dispose();
            pool.Get().Dispose();
            Assert.AreEqual(1, CountRegistrations(pool));

            pool.Dispose();
            Assert.AreEqual(0, CountRegistrations(pool));
        }

        [Test]
        public void PoolDisposedBeforeItsFirstRentRetiresEachItemOnReturn()
        {
            List<object> retired = new List<object>();
            WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                () => new object(),
                onDisposal: retired.Add
            );
            pool.Dispose();
            pool.Dispose();

            List<object> rented = new List<object>();
            for (int index = 0; index < 3; ++index)
            {
                PooledResource<object> lease = pool.Get(out object item);
                rented.Add(item);
                Assert.AreEqual(index, retired.Count);
                lease.Dispose();
                lease.Dispose();
            }

            CollectionAssert.AreEqual(rented, retired);
            Assert.AreEqual(0, pool.Count);
            Assert.AreEqual(0, pool.CurrentlyRented);
            Assert.AreEqual(0, CountRegistrations(pool));
        }

        [Test]
        public void RentingRepeatedlyFromADisposedPoolDoesNotAllocate()
        {
            object shared = new object();
            WallstopGenericPool<object> pool = new WallstopGenericPool<object>(() => shared);
            pool.Dispose();
            Action rent = () => pool.Get().Dispose();
            rent();

            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(rent));
        }

#if !SINGLE_THREADED
        [Test]
        public void RacingFirstRentsLoseNoSample()
        {
            const int workerCount = 4;
            const int rounds = 300;
            float clock = 1f;
            WallstopGenericPool<object>[] pools = new WallstopGenericPool<object>[rounds];
            RollingHighWaterMark[] histories = new RollingHighWaterMark[rounds];
            for (int round = 0; round < rounds; ++round)
            {
                pools[round] = CreatePool(() => Volatile.Read(ref clock));
                histories[round] = new RollingHighWaterMark(10f);
            }

            RunTogether(workerCount, (worker, barrier) =>
            {
                for (int round = 0; round < rounds; ++round)
                {
                    Meet(barrier);
                    histories[round].Record(5f, worker + 1);
                    PooledResource<object> lease = pools[round].Get();
                    Meet(barrier);
                    lease.Dispose();
                }
            });
            Volatile.Write(ref clock, 61f);

            for (int round = 0; round < rounds; ++round)
            {
                Assert.AreEqual(workerCount, histories[round].SampleCount, $"Round {round}");
                Assert.AreEqual(workerCount, histories[round].Peak, $"Round {round}");
                Assert.AreEqual(2.5f, histories[round].GetAverage(5f), $"Round {round}");

                // An older sample that expires makes the history read its stored samples again.
                histories[round].Record(1f, 100);
                Assert.AreEqual(workerCount, histories[round].GetPeak(12.5f), $"Round {round}");
                Assert.AreEqual(workerCount, histories[round].SampleCount, $"Round {round}");

                PoolStatistics statistics = pools[round].GetStatistics();
                Assert.AreEqual(workerCount, statistics.RentCount, $"Round {round}");
                Assert.AreEqual(workerCount, statistics.ReturnCount, $"Round {round}");
                Assert.AreEqual(workerCount, statistics.PeakSize, $"Round {round}");
                Assert.AreEqual(workerCount, statistics.CurrentSize, $"Round {round}");
                Assert.AreEqual((float)workerCount, statistics.RentalsPerMinute, $"Round {round}");
                Assert.AreEqual(0, pools[round].CurrentlyRented, $"Round {round}");
            }
        }

        [Test]
        public void PoolWithoutAClockUsesRealTime()
        {
            WallstopGenericPool<object> pool = new(() => new object());
            using (pool.Get()) { }
            float first = pool.GetStatistics().LastAccessTime;

            Thread.Sleep(50);
            using (pool.Get()) { }

            Assert.Less(first, pool.GetStatistics().LastAccessTime);
        }

        [Test]
        public void RacingFirstRentsOfADisposedPoolRetireEachItemOnce()
        {
            const int workerCount = 4;
            const int rounds = 300;
            int[] retired = new int[rounds];
            WallstopGenericPool<object>[] pools = new WallstopGenericPool<object>[rounds];
            for (int round = 0; round < rounds; ++round)
            {
                int slot = round;
                pools[round] = new WallstopGenericPool<object>(
                    () => new object(),
                    onDisposal: _ => Interlocked.Increment(ref retired[slot])
                );
                pools[round].Dispose();
            }

            RunTogether(workerCount, (_, barrier) =>
            {
                for (int round = 0; round < rounds; ++round)
                {
                    Meet(barrier);
                    pools[round].Get().Dispose();
                }
            });

            foreach (int count in retired)
            {
                Assert.AreEqual(workerCount, count);
            }
        }

        [Test]
        public void RacingFirstRequestsForAComparerPoolShareOnePool()
        {
            const int workerCount = 4;
            WallstopGenericPool<HashSet<Value<ulong>>>[] sets = new WallstopGenericPool<
                HashSet<Value<ulong>>
            >[workerCount];
            WallstopGenericPool<Dictionary<Value<ulong>, int>>[] dictionaries =
                new WallstopGenericPool<Dictionary<Value<ulong>, int>>[workerCount];

            /* Race the first pool requests with the exact same key. Racing the first
               Default reads can produce several distinct comparer objects on Unity. */
            EqualityComparer<Value<ulong>> comparer = EqualityComparer<Value<ulong>>.Default;
            try
            {
                RunTogether(workerCount, (worker, barrier) =>
                {
                    Meet(barrier);
                    sets[worker] = SetBuffers<Value<ulong>>.GetHashSetPool(comparer);
                    dictionaries[worker] = DictionaryBuffer<Value<ulong>, int>.GetDictionaryPool(
                        comparer
                    );
                });

                for (int worker = 0; worker < workerCount; ++worker)
                {
                    Assert.IsTrue(sets[worker] != null);
                    Assert.IsTrue(dictionaries[worker] != null);
                    Assert.AreSame(sets[0], sets[worker]);
                    Assert.AreSame(dictionaries[0], dictionaries[worker]);
                }
                Assert.AreEqual(1, SetBuffers<Value<ulong>>.HashSetPoolCount);
                Assert.AreEqual(1, DictionaryBuffer<Value<ulong>, int>.DictionaryPoolCount);
            }
            finally
            {
                SetBuffers<Value<ulong>>.DestroyHashSetPool(comparer);
                DictionaryBuffer<Value<ulong>, int>.DestroyDictionaryPool(comparer);
            }
        }

        [Test]
        public void ConcurrentDefaultComparerReadsUseEachReturnedInstance()
        {
            const int WorkerCount = 4;
            EqualityComparer<Value<ushort>>[] setKeys = new EqualityComparer<Value<ushort>>[
                WorkerCount
            ];
            EqualityComparer<Value<ushort>>[] dictionaryKeys = new EqualityComparer<Value<ushort>>[
                WorkerCount
            ];
            WallstopGenericPool<HashSet<Value<ushort>>>[] sets = new WallstopGenericPool<
                HashSet<Value<ushort>>
            >[WorkerCount];
            WallstopGenericPool<Dictionary<Value<ushort>, int>>[] dictionaries =
                new WallstopGenericPool<Dictionary<Value<ushort>, int>>[WorkerCount];

            try
            {
                RunTogether(WorkerCount, (worker, barrier) =>
                {
                    Meet(barrier);
                    setKeys[worker] = EqualityComparer<Value<ushort>>.Default;
                    sets[worker] = SetBuffers<Value<ushort>>.GetHashSetPool(setKeys[worker]);
                    dictionaryKeys[worker] = EqualityComparer<Value<ushort>>.Default;
                    dictionaries[worker] = DictionaryBuffer<Value<ushort>, int>.GetDictionaryPool(
                        dictionaryKeys[worker]
                    );
                });

                int setCount = 0;
                int dictionaryCount = 0;
                for (int worker = 0; worker < WorkerCount; ++worker)
                {
                    using PooledResource<HashSet<Value<ushort>>> setLease = sets[worker]
                        .Get(out HashSet<Value<ushort>> set);
                    using PooledResource<Dictionary<Value<ushort>, int>> dictionaryLease =
                        dictionaries[worker].Get(out Dictionary<Value<ushort>, int> dictionary);
                    Assert.AreSame(setKeys[worker], set.Comparer);
                    Assert.AreSame(dictionaryKeys[worker], dictionary.Comparer);
                    bool firstSet = true;
                    bool firstDictionary = true;
                    for (int other = 0; other < worker; ++other)
                    {
                        bool sameSet = ReferenceEquals(setKeys[worker], setKeys[other]);
                        bool sameDictionary = ReferenceEquals(
                            dictionaryKeys[worker],
                            dictionaryKeys[other]
                        );
                        Assert.AreEqual(sameSet, ReferenceEquals(sets[worker], sets[other]));
                        Assert.AreEqual(
                            sameDictionary,
                            ReferenceEquals(dictionaries[worker], dictionaries[other])
                        );
                        firstSet = firstSet && !sameSet;
                        firstDictionary = firstDictionary && !sameDictionary;
                    }
                    if (firstSet)
                    {
                        ++setCount;
                    }
                    if (firstDictionary)
                    {
                        ++dictionaryCount;
                    }
                }
                Assert.AreEqual(setCount, SetBuffers<Value<ushort>>.HashSetPoolCount);
                Assert.AreEqual(
                    dictionaryCount,
                    DictionaryBuffer<Value<ushort>, int>.DictionaryPoolCount
                );
            }
            finally
            {
                // A cold Default read can leave multiple keys in a retained test domain.
                for (int worker = 0; worker < WorkerCount; ++worker)
                {
                    if (setKeys[worker] != null)
                    {
                        SetBuffers<Value<ushort>>.DestroyHashSetPool(setKeys[worker]);
                    }
                    if (dictionaryKeys[worker] != null)
                    {
                        DictionaryBuffer<Value<ushort>, int>.DestroyDictionaryPool(
                            dictionaryKeys[worker]
                        );
                    }
                }
            }
        }
#endif

        // Typed equality keeps the sets under test from boxing their elements.
        private readonly struct Value<TTag> : IEquatable<Value<TTag>>
        {
            public bool Equals(Value<TTag> other)
            {
                return true;
            }

            public override bool Equals(object obj)
            {
                return obj is Value<TTag>;
            }

            public override int GetHashCode()
            {
                return 0;
            }
        }

        private sealed class Reference<TTag> { }
    }
}
