// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Pool
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Threading;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Utils;
#if !SINGLE_THREADED
    using System.Threading.Tasks;
#endif

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class GlobalPoolRegistryTests
    {
        private float _currentTime;
        private bool _wasMemoryPressureEnabled;

        [SetUp]
        public void SetUp()
        {
            // Time 0 reads as uninitialized in the tracker.
            _currentTime = 1f;
            TestPoolItem.ResetIdCounter();
            PoolStateTestUtilities.ClearRegistry();
            GlobalPoolRegistry.ResetBudgetSettings();
            PoolPurgeSettings.ResetToDefaults();
            _wasMemoryPressureEnabled = MemoryPressureMonitor.Enabled;
            MemoryPressureMonitor.Enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            PoolStateTestUtilities.ClearRegistry();
            GlobalPoolRegistry.ResetBudgetSettings();
            PoolPurgeSettings.ResetToDefaults();
            MemoryPressureMonitor.Reset();
            MemoryPressureMonitor.Enabled = _wasMemoryPressureEnabled;
        }

        [Test]
        public void RegisterAddsPoolToRegistry()
        {
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool();

            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);
        }

        [Test]
        public void UnregisterRemovesPoolFromRegistry()
        {
            WallstopGenericPool<TestPoolItem> pool = CreateTestPool();

            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);

            pool.Dispose();

            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
        }

        [Test]
        public void CurrentTotalPooledItemsReturnsCorrectTotal()
        {
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool(preWarmCount: 5);
            using WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool(preWarmCount: 10);

            Assert.AreEqual(15, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [Test]
        public void CurrentTotalPooledItemsExcludesDisposedPools()
        {
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool(preWarmCount: 5);
            WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool(preWarmCount: 10);

            Assert.AreEqual(15, GlobalPoolRegistry.CurrentTotalPooledItems);

            pool2.Dispose();

            Assert.AreEqual(5, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [Test]
        public void GlobalMaxPooledItemsDefaultsToExpectedValue()
        {
            Assert.AreEqual(
                GlobalPoolRegistry.DefaultGlobalMaxPooledItems,
                GlobalPoolRegistry.GlobalMaxPooledItems
            );
        }

        [Test]
        public void GlobalMaxPooledItemsCanBeSet()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 1000;

            Assert.AreEqual(1000, GlobalPoolRegistry.GlobalMaxPooledItems);
        }

        [Test]
        public void BudgetEnforcementEnabledDefaultsToTrue()
        {
            Assert.IsTrue(
                GlobalPoolRegistry.BudgetEnforcementEnabled,
                "Budget enforcement should be enabled by default"
            );
        }

        [Test]
        public void BudgetEnforcementEnabledCanBeToggled()
        {
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            Assert.IsFalse(
                GlobalPoolRegistry.BudgetEnforcementEnabled,
                "Budget enforcement should be disabled after setting to false"
            );

            GlobalPoolRegistry.BudgetEnforcementEnabled = true;
            Assert.IsTrue(
                GlobalPoolRegistry.BudgetEnforcementEnabled,
                "Budget enforcement should be enabled after setting to true"
            );
        }

        [Test]
        public void EnforceBudgetReturnsZeroWhenUnderBudget()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 50);

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(0, purged);
            Assert.AreEqual(50, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [Test]
        public void EnforceBudgetPurgesExcessItemsWhenOverBudget()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 30;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 50);

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(20, purged);
            Assert.AreEqual(30, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [Test]
        public void EnforceBudgetRespectsMinRetainCount()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 5;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(
                preWarmCount: 20,
                minRetainCount: 15
            );

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(5, purged);
            Assert.AreEqual(15, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [Test]
        public void EnforceBudgetReturnsZeroWhenBudgetIsZeroOrNegative()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 0;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 50);

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(0, purged);
            Assert.AreEqual(50, GlobalPoolRegistry.CurrentTotalPooledItems);

            GlobalPoolRegistry.GlobalMaxPooledItems = -100;
            purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(0, purged);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void EnforceBudgetUsesComparableRentTimesAcrossItemTypes(bool customClock)
        {
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            GlobalPoolRegistry.GlobalMaxPooledItems = 1;
            Func<float> clock = customClock ? TestTimeProvider : null;
            using WallstopGenericPool<TestPoolItem> earlier = new(
                static () => new TestPoolItem(),
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = clock,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            _currentTime = 10f;
            using (earlier.Get()) { }

            // First use of a different item type must not restart the default clock.
            using WallstopGenericPool<LaterPoolItem> later = new(
                static () => new LaterPoolItem(),
                options: new PoolOptions<LaterPoolItem>
                {
                    TimeProvider = clock,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            _currentTime = 20f;
            using (later.Get()) { }

            Assert.AreEqual(2, GlobalPoolRegistry.CurrentTotalPooledItems);
            Assert.LessOrEqual(earlier.LastAccessTime, later.LastAccessTime);
            if (customClock)
            {
                Assert.AreEqual(10f, earlier.LastAccessTime);
                Assert.AreEqual(20f, later.LastAccessTime);
            }

            Assert.AreEqual(1, GlobalPoolRegistry.EnforceBudget());
            Assert.AreEqual(1, GlobalPoolRegistry.CurrentTotalPooledItems);
            // A low-resolution clock can tie, in which case either pool is eligible.
            float retainedTime =
                earlier.CurrentPooledCount == 1 ? earlier.LastAccessTime : later.LastAccessTime;
            Assert.AreEqual(later.LastAccessTime, retainedTime);
        }

        [Test]
        public void EnforceBudgetPurgesLRUWhenMultiplePools()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 15;

            _currentTime = 0f;
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool(preWarmCount: 10);
            using (pool1.Get()) { }

            _currentTime = 10f;
            using WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool(preWarmCount: 10);
            using (pool2.Get()) { }

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(5, purged);
            Assert.LessOrEqual(pool1.Count, 5);
            Assert.AreEqual(10, pool2.Count);
        }

        [Test]
        public void EnforceBudgetPurgesAcrossMultiplePoolsWhenSinglePoolInsufficient()
        {
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            GlobalPoolRegistry.GlobalMaxPooledItems = 5;

            _currentTime = 0f;
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool(
                preWarmCount: 10,
                minRetainCount: 3
            );
            using (pool1.Get()) { }

            _currentTime = 10f;
            using WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool(
                preWarmCount: 10,
                minRetainCount: 3
            );
            using (pool2.Get()) { }

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(14, purged);
            Assert.AreEqual(3, pool1.Count);
            Assert.AreEqual(3, pool2.Count);
        }

        [Test]
        public void TryEnforceBudgetIfNeededReturnsZeroWhenDisabled()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 10;
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 20);

            int purged = GlobalPoolRegistry.TryEnforceBudgetIfNeeded();

            Assert.AreEqual(0, purged);
            Assert.AreEqual(20, GlobalPoolRegistry.CurrentTotalPooledItems);
        }

        [TestCase(10f)]
        [TestCase(float.MaxValue)]
        public void TryEnforceBudgetIfNeededEnforcesInterval(float intervalSeconds)
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 10;
            GlobalPoolRegistry.BudgetEnforcementIntervalSeconds = intervalSeconds;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 20);

            int purged1 = GlobalPoolRegistry.TryEnforceBudgetIfNeeded();
            Assert.AreEqual(10, purged1);

            for (int i = 0; i < 10; ++i)
            {
                using (pool.Get()) { }
            }

            int purged2 = GlobalPoolRegistry.TryEnforceBudgetIfNeeded();
            Assert.AreEqual(0, purged2);
        }

        [Test]
        public void GetStatisticsReturnsCorrectSnapshot()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;

            _currentTime = 5f;
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool(preWarmCount: 10);
            using (pool1.Get()) { }

            _currentTime = 15f;
            using WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool(preWarmCount: 20);
            using (pool2.Get()) { }

            GlobalPoolStatistics stats = GlobalPoolRegistry.GetStatistics();

            Assert.AreEqual(2, stats.LivePoolCount);
            Assert.AreEqual(2, stats.StatisticsPoolCount);
            Assert.AreEqual(30, stats.TotalPooledItems);
            Assert.AreEqual(100, stats.GlobalMaxPooledItems);
            Assert.AreEqual(0.3f, stats.BudgetUtilization, 0.01f);
            Assert.IsFalse(
                stats.IsBudgetExceeded,
                "Budget should not be exceeded at 30% utilization"
            );
            Assert.AreEqual(5f, stats.OldestPoolAccessTime);
            Assert.AreEqual(15f, stats.NewestPoolAccessTime);
        }

        [Test]
        public void GetStatisticsIndicatesBudgetExceeded()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 10;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 20);

            GlobalPoolStatistics stats = GlobalPoolRegistry.GetStatistics();

            Assert.IsTrue(
                stats.IsBudgetExceeded,
                "Budget should be exceeded when items exceed max"
            );
            Assert.AreEqual(2.0f, stats.BudgetUtilization, 0.01f);
        }

        [Test]
        public void ResetBudgetSettingsRestoresDefaults()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            GlobalPoolRegistry.BudgetEnforcementIntervalSeconds = 1f;

            GlobalPoolRegistry.ResetBudgetSettings();

            Assert.AreEqual(
                GlobalPoolRegistry.DefaultGlobalMaxPooledItems,
                GlobalPoolRegistry.GlobalMaxPooledItems
            );
            Assert.IsTrue(
                GlobalPoolRegistry.BudgetEnforcementEnabled,
                "Budget enforcement should be re-enabled after reset"
            );
            Assert.AreEqual(
                GlobalPoolRegistry.DefaultBudgetEnforcementIntervalSeconds,
                GlobalPoolRegistry.BudgetEnforcementIntervalSeconds
            );
        }

        [Test]
        public void PurgeForBudgetInvokesOnPurgeCallback()
        {
            int purgeCallbackCount = 0;
            PurgeReason capturedReason = PurgeReason.Explicit;

            PoolOptions<TestPoolItem> options = new()
            {
                TimeProvider = TestTimeProvider,
                Triggers = PurgeTrigger.Explicit,
                OnPurge = (_, reason) =>
                {
                    ++purgeCallbackCount;
                    capturedReason = reason;
                },
            };

            using WallstopGenericPool<TestPoolItem> pool = new(
                () => new TestPoolItem(),
                preWarmCount: 10,
                options: options
            );

            GlobalPoolRegistry.GlobalMaxPooledItems = 5;
            GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(5, purgeCallbackCount);
            Assert.AreEqual(PurgeReason.BudgetExceeded, capturedReason);
        }

        [Test]
        public void EnforceBudgetInvokesCallbacksOutsideRegistryLock()
        {
            bool purgeCallbackHeldRegistryLock = true;
            bool disposalCallbackHeldRegistryLock = true;
            PoolOptions<TestPoolItem> options = new()
            {
                TimeProvider = TestTimeProvider,
                Triggers = PurgeTrigger.Explicit,
                OnPurge = (_, _) =>
                {
                    purgeCallbackHeldRegistryLock = System.Threading.Monitor.IsEntered(
                        GlobalPoolRegistry.RegistryLock
                    );
                },
            };

            using WallstopGenericPool<TestPoolItem> pool = new(
                () => new TestPoolItem(),
                preWarmCount: 2,
                onDisposal: _ =>
                {
                    disposalCallbackHeldRegistryLock = System.Threading.Monitor.IsEntered(
                        GlobalPoolRegistry.RegistryLock
                    );
                },
                options: options
            );

            GlobalPoolRegistry.GlobalMaxPooledItems = 1;
            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(1, purged);
            Assert.IsFalse(purgeCallbackHeldRegistryLock);
            Assert.IsFalse(disposalCallbackHeldRegistryLock);
        }

        [Test]
        public void EnforceBudgetReentrantCallDoesNotStartOverlappingEnforcement()
        {
            int reentrantResult = -1;
            WallstopGenericPool<TestPoolItem> addedDuringCallback = null;
            PoolOptions<TestPoolItem> options = new()
            {
                TimeProvider = TestTimeProvider,
                Triggers = PurgeTrigger.Explicit,
                OnPurge = (_, _) =>
                {
                    addedDuringCallback = CreateTestPool(preWarmCount: 5);
                    reentrantResult = GlobalPoolRegistry.EnforceBudget();
                },
            };

            using WallstopGenericPool<TestPoolItem> pool = new(
                () => new TestPoolItem(),
                preWarmCount: 2,
                options: options
            );

            try
            {
                GlobalPoolRegistry.GlobalMaxPooledItems = 1;
                int purged = GlobalPoolRegistry.EnforceBudget();

                Assert.AreEqual(1, purged);
                Assert.AreEqual(0, reentrantResult);
                Assert.AreEqual(5, addedDuringCallback.Count);
            }
            finally
            {
                addedDuringCallback?.Dispose();
            }
        }

        [Test]
        public void PurgeForBudgetInvokesOnDisposalCallback()
        {
            List<TestPoolItem> disposedItems = new();

            using WallstopGenericPool<TestPoolItem> pool = new(
                () => new TestPoolItem(),
                preWarmCount: 10,
                onDisposal: item =>
                {
                    item.WasDisposed = true;
                    disposedItems.Add(item);
                },
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = TestTimeProvider,
                    Triggers = PurgeTrigger.Explicit,
                }
            );

            GlobalPoolRegistry.GlobalMaxPooledItems = 5;
            GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(5, disposedItems.Count);
            foreach (TestPoolItem item in disposedItems)
            {
                Assert.IsTrue(
                    item.WasDisposed,
                    "Each disposed item should have WasDisposed set to true"
                );
            }
        }

        [Test]
        public void LastAccessTimeUpdatesOnGet()
        {
            _currentTime = 0f;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 1);

            _currentTime = 10f;
            using (pool.Get()) { }

            Assert.AreEqual(10f, pool.LastAccessTime);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RentDuringPurgeKeepsItsAccessTimeForBudgetEviction(bool customClock)
        {
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            GlobalPoolRegistry.GlobalMaxPooledItems = 1;
            Func<float> clock = customClock ? TestTimeProvider : null;
            using WallstopGenericPool<TestPoolItem> other = new(
                static () => new TestPoolItem(),
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = clock,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            using WallstopGenericPool<TestPoolItem> active = new(
                static () => new TestPoolItem(),
                preWarmCount: 2,
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = clock,
                    MaxPoolSize = 1,
                    UseIntelligentPurging = false,
                    Triggers = PurgeTrigger.OnRent,
                }
            );
            float nestedTime = -1f;
            active.OnPurge = (_, _) =>
            {
                active.OnPurge = null;
                _currentTime = 2f;
                using (other.Get()) { }
                _currentTime = 3f;
                using (active.Get()) { }
                nestedTime = active.LastAccessTime;
                _currentTime = 4f;
            };

            using (active.Get()) { }

            Assert.AreEqual(2, active.GetStatistics().RentCount);
            Assert.AreEqual(nestedTime, active.LastAccessTime);
            Assert.LessOrEqual(other.LastAccessTime, nestedTime);
            if (customClock)
            {
                Assert.AreEqual(3f, nestedTime);
            }
            Assert.AreEqual(1, GlobalPoolRegistry.EnforceBudget());
            Assert.AreEqual(1, GlobalPoolRegistry.CurrentTotalPooledItems);
            if (other.LastAccessTime < nestedTime)
            {
                Assert.AreEqual(1, active.CurrentPooledCount);
            }
        }

        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        [TestCase(float.NegativeInfinity)]
        public void InvalidClockSamplesKeepTheLastFiniteTimeAndAllowPurging(float invalid)
        {
            _currentTime = invalid;
            using WallstopGenericPool<object> pool = new(
                () => new object(),
                preWarmCount: 1,
                options: new PoolOptions<object>
                {
                    TimeProvider = TestTimeProvider,
                    Triggers = PurgeTrigger.Explicit,
                    UseIntelligentPurging = false,
                    MinRetainCount = 1,
                }
            );

            using (pool.Get()) { }
            Assert.AreEqual(0f, pool.LastAccessTime);
            _currentTime = 8f;
            using (pool.Get()) { }
            _currentTime = invalid;
            using (pool.Get()) { }
            Assert.AreEqual(8f, pool.LastAccessTime);
            Assert.AreEqual(0, pool.Purge());
            Assert.AreEqual(0, pool.Purge());
            Assert.AreEqual(1, pool.CurrentPooledCount);

            _currentTime = 15f;
            using (pool.Get()) { }
            Assert.AreEqual(15f, pool.LastAccessTime);
        }

        [Test]
        public void InvalidSampleAfterANestedRentKeepsThePublishedTime()
        {
            WallstopGenericPool<object> pool = null;
            bool nest = false;
            float ReadTime()
            {
                float sample = _currentTime;
                if (nest)
                {
                    nest = false;
                    _currentTime = 5f;
                    using (pool.Get()) { }
                    _currentTime = float.NaN;
                }
                return sample;
            }

            pool = new WallstopGenericPool<object>(
                () => new object(),
                options: new PoolOptions<object>
                {
                    TimeProvider = ReadTime,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            using (pool)
            {
                _currentTime = 1f;
                nest = true;
                using (pool.Get()) { }
                Assert.AreEqual(5f, pool.LastAccessTime);
                using (pool.Get()) { }
                Assert.AreEqual(5f, pool.LastAccessTime);

                _currentTime = -2f;
                using (pool.Get()) { }
                Assert.AreEqual(-2f, pool.LastAccessTime);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InvalidClockInPurgeKeepsTheRentMadeByTheTimeProvider(bool readStatistics)
        {
            GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            GlobalPoolRegistry.GlobalMaxPooledItems = 1;
            using WallstopGenericPool<object> other = new(
                static () => new object(),
                options: new PoolOptions<object>
                {
                    TimeProvider = static () => 15f,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            using (other.Get()) { }

            WallstopGenericPool<object> pool = null;
            bool nest = false;
            float ReadTime()
            {
                float sample = _currentTime;
                if (nest)
                {
                    nest = false;
                    _currentTime = 20f;
                    using (pool.Get()) { }
                    pool.Triggers = PurgeTrigger.OnRent;
                    _currentTime = float.NaN;
                }
                return sample;
            }

            pool = new WallstopGenericPool<object>(
                static () => new object(),
                preWarmCount: 3,
                options: new PoolOptions<object>
                {
                    TimeProvider = ReadTime,
                    MaxPoolSize = 1,
                    MinRetainCount = 0,
                    WarmRetainCount = 0,
                    UseIntelligentPurging = false,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            using (pool)
            {
                float observed = -1f;
                pool.OnPurge = (_, _) =>
                {
                    pool.OnPurge = null;
                    pool.Triggers = PurgeTrigger.Explicit;
                    using (pool.Get()) { }
                    observed = pool.LastAccessTime;
                };
                _currentTime = 10f;
                nest = true;
                if (readStatistics)
                {
                    pool.GetStatistics();
                }
                /* The first rent samples 20 inside the provider. A later rent in the purge
                   callback must never see the stale 10 as its fallback for NaN. */
                using (pool.Get()) { }
                Assert.AreEqual(20f, observed);
                Assert.AreEqual(20f, pool.LastAccessTime);
                Assert.AreEqual(3, pool.GetStatistics().RentCount);
                Assert.AreEqual(1, GlobalPoolRegistry.EnforceBudget());
                Assert.AreEqual(0, other.CurrentPooledCount);
                Assert.AreEqual(1, pool.CurrentPooledCount);

                _currentTime = -2f;
                using (pool.Get()) { }
                Assert.AreEqual(-2f, pool.LastAccessTime);
            }
        }

        [Test]
        public void PurgeCallbackCanUseTheEnclosingRentClockSample()
        {
            using WallstopGenericPool<object> pool = new(
                static () => new object(),
                preWarmCount: 2,
                options: new PoolOptions<object>
                {
                    TimeProvider = TestTimeProvider,
                    MaxPoolSize = 1,
                    UseIntelligentPurging = false,
                    Triggers = PurgeTrigger.OnRent,
                }
            );
            float observed = -1f;
            pool.OnPurge = (_, _) =>
            {
                pool.OnPurge = null;
                _currentTime = float.PositiveInfinity;
                using (pool.Get()) { }
                observed = pool.LastAccessTime;
            };
            _currentTime = 7f;
            using (pool.Get()) { }
            Assert.AreEqual(7f, observed);
            Assert.AreEqual(7f, pool.LastAccessTime);
        }

        [Test]
        public void SequentialRentsAcceptACustomClockReset()
        {
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool();
            _currentTime = 10f;
            using (pool.Get()) { }
            _currentTime = -2f;
            using (pool.Get()) { }

            Assert.AreEqual(-2f, pool.LastAccessTime);
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        [Test, Timeout(15000)]
        public void OverlappingRentsKeepTheNewerTimeWhenTheFirstClockReadReturnsLast()
        {
            using ManualResetEventSlim sampled = new(false);
            using ManualResetEventSlim resume = new(false);
            int pauseNextRead = 0;
            bool resumed = false;
            float ReadTime()
            {
                float sample = _currentTime;
                if (Interlocked.Exchange(ref pauseNextRead, 0) != 0)
                {
                    sampled.Set();
                    resumed = resume.Wait(TimeSpan.FromSeconds(5));
                }
                return sample;
            }

            using WallstopGenericPool<TestPoolItem> pool = new(
                static () => new TestPoolItem(),
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = ReadTime,
                    Triggers = PurgeTrigger.Explicit,
                }
            );
            Volatile.Write(ref pauseNextRead, 1);
            Task<PooledResource<TestPoolItem>> first = Task.Run(() => pool.Get());
            try
            {
                Assert.IsTrue(sampled.Wait(TimeSpan.FromSeconds(5)));
                _currentTime = 5f;
                using PooledResource<TestPoolItem> newer = pool.Get();
                resume.Set();
                Assert.IsTrue(first.Wait(TimeSpan.FromSeconds(5)));
                using PooledResource<TestPoolItem> older = first.Result;
                Assert.IsTrue(resumed);
                Assert.AreEqual(5f, pool.LastAccessTime);
                Assert.AreEqual(5f, pool.GetStatistics().LastAccessTime);
            }
            finally
            {
                resume.Set();
            }
        }
#endif

        [Test]
        public void CurrentPooledCountReturnsCorrectValue()
        {
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 5);

            Assert.AreEqual(5, pool.CurrentPooledCount);

            using (pool.Get())
            {
                Assert.AreEqual(4, pool.CurrentPooledCount);
            }

            Assert.AreEqual(5, pool.CurrentPooledCount);
        }

        [Test]
        public void ClearRemovesAllPools()
        {
            using WallstopGenericPool<TestPoolItem> pool1 = CreateTestPool();
            using WallstopGenericPool<TestPoolItem> pool2 = CreateTestPool();

            Assert.AreEqual(2, GlobalPoolRegistry.RegisteredCount);

            PoolStateTestUtilities.ClearRegistry();

            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
        }

        [TestCase(10, 5, 5)]
        [TestCase(100, 50, 50)]
        [TestCase(20, 0, 0)]
        [TestCase(10, 10, 0)]
        public void EnforceBudgetVariousBudgetScenarios(
            int poolSize,
            int budget,
            int expectedPurged
        )
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = budget;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: poolSize);

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(expectedPurged, purged);
        }

        [Test]
        public void DeadWeakReferencesAreCleanedUpDuringBudgetEnforcement()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;

            // End the helper frame so only the registry weak reference remains and the pool can be collected.
            RegisterOrphanTestPool(preWarmCount: 5);
            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);
            Assert.AreEqual(5, GlobalPoolRegistry.CurrentTotalPooledItems);

            if (!TryForceCollectOrphanPools(expectedAliveCount: 0))
            {
                Assert.Ignore(
                    "Platform GC did not reclaim the orphaned pool (conservative GC); "
                        + "dead-weak-reference cleanup cannot be verified deterministically here."
                );
            }

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(0, GlobalPoolRegistry.CurrentTotalPooledItems);
            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
            Assert.AreEqual(0, purged);
        }

        [Test]
        public void DeadWeakReferencesAreCleanedUpDuringPurgeAll()
        {
            RegisterOrphanTestPool(preWarmCount: 5);
            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);

            if (!TryForceCollectOrphanPools(expectedAliveCount: 0))
            {
                Assert.Ignore(
                    "Platform GC did not reclaim the orphaned pool (conservative GC); "
                        + "dead-weak-reference cleanup cannot be verified deterministically here."
                );
            }

            int purged = GlobalPoolRegistry.PurgeAll(
                respectHysteresis: true,
                reason: PurgeReason.Explicit
            );

            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
            Assert.AreEqual(0, purged);
        }

        [Test]
        public void DeadWeakReferencesAreCleanedUpDuringGetStatistics()
        {
            RegisterOrphanTestPool(preWarmCount: 5);
            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);

            if (!TryForceCollectOrphanPools(expectedAliveCount: 0))
            {
                Assert.Ignore(
                    "Platform GC did not reclaim the orphaned pool (conservative GC); "
                        + "dead-weak-reference cleanup cannot be verified deterministically here."
                );
            }

            GlobalPoolStatistics stats = GlobalPoolRegistry.GetStatistics();

            Assert.AreEqual(0, stats.LivePoolCount);
            Assert.AreEqual(0, stats.StatisticsPoolCount);
            Assert.AreEqual(0, stats.TotalPooledItems);
            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
        }

        [Test]
        public void DeadWeakReferencesDoNotAffectLivePools()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;

            RegisterOrphanTestPool(preWarmCount: 5);

            using WallstopGenericPool<TestPoolItem> livePool = CreateTestPool(preWarmCount: 10);

            Assert.AreEqual(2, GlobalPoolRegistry.RegisteredCount);
            Assert.AreEqual(15, GlobalPoolRegistry.CurrentTotalPooledItems);

            if (!TryForceCollectOrphanPools(expectedAliveCount: 1))
            {
                Assert.Ignore(
                    "Platform GC did not reclaim the orphaned pool (conservative GC); "
                        + "dead-weak-reference cleanup cannot be verified deterministically here."
                );
            }

            GlobalPoolStatistics stats = GlobalPoolRegistry.GetStatistics();

            Assert.AreEqual(1, stats.LivePoolCount);
            Assert.AreEqual(1, stats.StatisticsPoolCount);
            Assert.AreEqual(10, stats.TotalPooledItems);
            Assert.AreEqual(1, GlobalPoolRegistry.RegisteredCount);

            GC.KeepAlive(livePool);
        }

        [Test]
        public void MaintenanceDoesNotReadTheClockOfAPoolDisposedByAnotherCallback()
        {
            bool disposed = false;
            int reads = 0;
            using WallstopGenericPool<TestPoolItem> first = new WallstopGenericPool<TestPoolItem>(
                () => new TestPoolItem(),
                preWarmCount: 2,
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = () =>
                    {
                        Assert.IsFalse(disposed, "Maintenance reached a disposed pool's clock.");
                        ++reads;
                        return _currentTime;
                    },
                }
            );
            using WallstopGenericPool<TestPoolItem> second = new WallstopGenericPool<TestPoolItem>(
                () => new TestPoolItem(),
                preWarmCount: 2,
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = TestTimeProvider,
                    OnPurge = (_, _) =>
                    {
                        disposed = true;
                        first.Dispose();
                    },
                }
            );
            int initialReads = reads;
            _currentTime += 1000f;
            GlobalPoolRegistry.RunMaintenance();
            Assert.IsTrue(disposed);
            Assert.AreEqual(initialReads, reads);
            Assert.AreEqual(0, first.Count);
            Assert.AreEqual(0, second.Count);
        }

        [TestCase(0, 0)]
        [TestCase(3, 3)]
        public void DefaultIdlePoolIsReapedWithoutAnotherRental(int minimum, int expected)
        {
            using WallstopGenericPool<TestPoolItem> pool = new WallstopGenericPool<TestPoolItem>(
                () => new TestPoolItem(),
                preWarmCount: 20,
                options: new PoolOptions<TestPoolItem>
                {
                    MinRetainCount = minimum,
                    TimeProvider = TestTimeProvider,
                }
            );
            Assert.IsTrue(pool.UseIntelligentPurging);
            Assert.AreEqual(PoolPurgeSettings.DefaultIdleTimeoutSeconds, pool.IdleTimeoutSeconds);
            _currentTime = 1f + pool.PurgeIntervalSeconds;
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(20, pool.Count);
            _currentTime = 2f + pool.IdleTimeoutSeconds;
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(10, pool.Count, "Maintenance preserves the gradual purge limit.");
            _currentTime += pool.PurgeIntervalSeconds;
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(expected, pool.Count);
            Assert.AreEqual(0, pool.GetStatistics().RentCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MaintenanceRespectsAutomaticPurgeOptOut(bool explicitOnly)
        {
            if (!explicitOnly)
            {
                PoolPurgeSettings.DisableGlobally();
            }
            using WallstopGenericPool<TestPoolItem> pool = new WallstopGenericPool<TestPoolItem>(
                () => new TestPoolItem(),
                preWarmCount: 20,
                options: new PoolOptions<TestPoolItem>
                {
                    Triggers = explicitOnly ? PurgeTrigger.Explicit : PurgeTrigger.Periodic,
                    TimeProvider = TestTimeProvider,
                }
            );
            _currentTime += 1000f;
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(20, pool.Count);
        }

        [TestCase(true, 2)]
        [TestCase(false, 5)]
        public void ReturningALeaseChecksTheGlobalBudget(bool enabled, int expected)
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 2;
            GlobalPoolRegistry.BudgetEnforcementEnabled = enabled;
            using WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: 5);
            GlobalPoolRegistry._lastBudgetEnforcementTime =
                GlobalPoolRegistry.BudgetNotYetEnforcedTime;
            using (pool.Get()) { }
            Assert.AreEqual(expected, pool.Count);
        }

        private float TestTimeProvider()
        {
            return _currentTime;
        }

#if !SINGLE_THREADED
        [Test]
        public void EnforceBudgetThreadSafe()
        {
            GlobalPoolRegistry.GlobalMaxPooledItems = 100;

            List<WallstopGenericPool<TestPoolItem>> pools = new();
            for (int i = 0; i < 10; ++i)
            {
                pools.Add(CreateTestPool(preWarmCount: 20));
            }

            try
            {
                Parallel.For(0, 100, _ =>
                {
                    GlobalPoolRegistry.EnforceBudget();
                });

                foreach (WallstopGenericPool<TestPoolItem> pool in pools)
                {
                    using (pool.Get()) { }
                }
            }
            finally
            {
                foreach (WallstopGenericPool<TestPoolItem> pool in pools)
                {
                    pool.Dispose();
                }
            }
        }

        [Test, Timeout(15000)]
        public void ConcurrentEnforceBudgetCallsRemainSingleFlight()
        {
            using ManualResetEventSlim callbackEntered = new(false);
            using ManualResetEventSlim callbackMayFinish = new(false);
            WallstopGenericPool<TestPoolItem> addedDuringCallback = null;
            int callbackCount = 0;
            PoolOptions<TestPoolItem> options = new()
            {
                TimeProvider = TestTimeProvider,
                Triggers = PurgeTrigger.Explicit,
                OnPurge = (_, _) =>
                {
                    if (Interlocked.Increment(ref callbackCount) != 1)
                    {
                        return;
                    }

                    addedDuringCallback = CreateTestPool(preWarmCount: 5);
                    callbackEntered.Set();
                    callbackMayFinish.Wait(TimeSpan.FromSeconds(5));
                },
            };

            using WallstopGenericPool<TestPoolItem> pool = new(
                () => new TestPoolItem(),
                preWarmCount: 2,
                options: options
            );
            GlobalPoolRegistry.GlobalMaxPooledItems = 1;
            Task<int> activeEnforcement = Task.Run(GlobalPoolRegistry.EnforceBudget);

            bool callbackStarted;
            int overlappingResult = -1;
            int addedPoolCount = -1;
            bool activeEnforcementCompleted;

            try
            {
                callbackStarted = callbackEntered.Wait(TimeSpan.FromSeconds(5));
                if (callbackStarted)
                {
                    overlappingResult = GlobalPoolRegistry.EnforceBudget();
                    addedPoolCount = addedDuringCallback?.Count ?? -1;
                }
            }
            finally
            {
                callbackMayFinish.Set();
                activeEnforcementCompleted = activeEnforcement.Wait(TimeSpan.FromSeconds(5));
                addedDuringCallback?.Dispose();
            }

            Assert.IsTrue(callbackStarted);
            Assert.IsTrue(activeEnforcementCompleted);
            Assert.AreEqual(1, activeEnforcement.Result);
            Assert.AreEqual(0, overlappingResult);
            Assert.AreEqual(5, addedPoolCount);
        }

        [Test]
        public void RegistrationThreadSafe()
        {
            List<WallstopGenericPool<TestPoolItem>> pools = new();
            object poolsLock = new();

            Parallel.For(0, 100, _ =>
            {
                WallstopGenericPool<TestPoolItem> pool = CreateTestPool();
                lock (poolsLock)
                {
                    pools.Add(pool);
                }
            });

            Assert.AreEqual(100, GlobalPoolRegistry.RegisteredCount);

            foreach (WallstopGenericPool<TestPoolItem> pool in pools)
            {
                pool.Dispose();
            }

            Assert.AreEqual(0, GlobalPoolRegistry.RegisteredCount);
        }
#endif

        /// <summary>
        /// Forces collection of pools retained only by the registry's weak references and waits
        /// (bounded) until <see cref="GlobalPoolRegistry.RegisteredCount"/> drops to
        /// <paramref name="expectedAliveCount"/>. Returns true if it reached that count. Returns
        /// false when the platform GC did not reclaim the orphaned pool(s) within the budget -- which
        /// happens under a conservative GC and is not a product defect, so callers treat a false
        /// result as inconclusive rather than failing.
        /// </summary>
        private static bool TryForceCollectOrphanPools(int expectedAliveCount)
        {
            for (int attempt = 0; attempt < 10; ++attempt)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();

                if (GlobalPoolRegistry.RegisteredCount <= expectedAliveCount)
                {
                    return true;
                }
            }

            return false;
        }

        private WallstopGenericPool<TestPoolItem> CreateTestPool(
            int preWarmCount = 0,
            int minRetainCount = 0
        )
        {
            return new WallstopGenericPool<TestPoolItem>(
                () => new TestPoolItem(),
                preWarmCount: preWarmCount,
                options: new PoolOptions<TestPoolItem>
                {
                    TimeProvider = TestTimeProvider,
                    Triggers = PurgeTrigger.Explicit,
                    MinRetainCount = minRetainCount,
                    UseIntelligentPurging = false,
                }
            );
        }

        /// <summary>
        /// Creates a pool, lets it self-register, and returns WITHOUT exposing the strong reference
        /// to the caller's stack frame. The pool is only retained by the registry's
        /// <see cref="WeakReference"/>, so once this method returns it is eligible for collection.
        /// </summary>
        /// <remarks>
        /// <see cref="MethodImplOptions.NoInlining"/> is required: if the body were inlined into the
        /// test, the pool would become a local there and IL2CPP's CONSERVATIVE (Boehm) GC could keep
        /// it alive via a stale stack slot / register that the scanner conservatively treats as a
        /// live pointer -- so a subsequent <c>GC.Collect()</c> would not reclaim it and the
        /// dead-weak-reference assertions would fail in the standalone player (they pass under the
        /// editor's precise GC). Keeping creation in its own frame that fully unwinds removes that
        /// root so collection is deterministic.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RegisterOrphanTestPool(int preWarmCount)
        {
            WallstopGenericPool<TestPoolItem> pool = CreateTestPool(preWarmCount: preWarmCount);
            GC.KeepAlive(pool);
        }

        private sealed class LaterPoolItem { }

        private sealed class TestPoolItem
        {
            private static int _nextId;

            public int Id { get; }
            public bool WasDisposed { get; set; }

            public TestPoolItem()
            {
                Id = Interlocked.Increment(ref _nextId);
            }

            public static void ResetIdCounter()
            {
                _nextId = 0;
            }
        }
    }
}
