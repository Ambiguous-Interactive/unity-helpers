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
    using WallstopStudios.UnityHelpers.Tests.Runtime.Pool.TestTypes;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [Timeout(60000)]
    public sealed class GlobalPoolRegistryMaintenanceTests
    {
        private const int KnownAllocationLength = 4096;

        private readonly List<ProbePool> _pools = new List<ProbePool>();
        private readonly List<ProbePool> _visits = new List<ProbePool>();
        private bool _wasMemoryPressureEnabled;

#if !SINGLE_THREADED
        private static void RunOnWorker(Action body)
        {
            Exception failure = null;
            Thread worker = ProgressJoin.CreateWorker(() =>
            {
                try
                {
                    body();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });
            worker.Start();
            Assert.IsTrue(
                ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(30), out string leak),
                leak
            );
            Assert.IsTrue(failure == null, $"{failure}");
        }
#endif

        private static int ExpectedPurged(PoolRegistryPass pass, int visitedPools)
        {
            return pass == PoolRegistryPass.Maintenance ? 0 : visitedPools;
        }

        private static int RunPass(PoolRegistryPass pass)
        {
            GlobalPoolRegistry._lastBudgetEnforcementTime =
                GlobalPoolRegistry.BudgetNotYetEnforcedTime;
            switch (pass)
            {
                case PoolRegistryPass.Budget:
                {
                    return GlobalPoolRegistry.EnforceBudget();
                }
                case PoolRegistryPass.PurgeAll:
                {
                    return GlobalPoolRegistry.PurgeAll(true, PurgeReason.Explicit);
                }
                case PoolRegistryPass.ForceFullPurgeAll:
                {
                    return GlobalPoolRegistry.ForceFullPurgeAll(true, PurgeReason.Explicit);
                }
                default:
                {
                    GlobalPoolRegistry.RunMaintenance();
                    return 0;
                }
            }
        }

        private static WallstopGenericPool<object> CreateIdlePool(Func<float> clock)
        {
            return new WallstopGenericPool<object>(
                () => new object(),
                preWarmCount: 100,
                options: new PoolOptions<object> { TimeProvider = clock }
            );
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static WeakReference RegisterOrphan(Action<ProbePool> callback)
        {
            ProbePool pool = new ProbePool(null) { OnVisit = callback, CurrentPooledCount = 5 };
            GlobalPoolRegistry.Register(pool);
            return new WeakReference(pool);
        }

        private static bool TryCollect(WeakReference reference)
        {
            for (int attempt = 0; attempt < 10 && reference.IsAlive; ++attempt)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            return !reference.IsAlive;
        }

        private static void IgnoreUnlessCollected(WeakReference reference)
        {
            if (!TryCollect(reference))
            {
                Assert.Ignore("A conservative collector kept an unreferenced control pool alive.");
            }
        }

        [SetUp]
        public void SetUp()
        {
            PoolStateTestUtilities.ClearRegistry();
            GlobalPoolRegistry.ResetBudgetSettings();
            PoolPurgeSettings.ResetToDefaults();
            _wasMemoryPressureEnabled = MemoryPressureMonitor.Enabled;
            MemoryPressureMonitor.Enabled = false;
            _pools.Clear();
            _visits.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            PoolStateTestUtilities.ClearRegistry();
            GlobalPoolRegistry.ResetBudgetSettings();
            PoolPurgeSettings.ResetToDefaults();
            MemoryPressureMonitor.Reset();
            MemoryPressureMonitor.Enabled = _wasMemoryPressureEnabled;
            _pools.Clear();
            _visits.Clear();
        }

        [Test]
        public void PassAllocatesNothingAfterNewPoolsRegister(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.Budget,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass,
            [Values(1, 5, 40)] int newPoolsPerPass
        )
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            RegisterProbes(1);
            MeasurePass(pass);

            long minimum = long.MaxValue;
            for (int trial = 0; trial < 3; ++trial)
            {
                int target = Math.Max(_pools.Count * 2, _pools.Count + 40);
                long allocated = 0;
                while (_pools.Count < target)
                {
                    RegisterProbes(newPoolsPerPass);
                    allocated += MeasurePass(pass);
                }
                minimum = Math.Min(minimum, allocated);
            }

            TestContext.WriteLine($"{pass}: {minimum} bytes, {_pools.Count} pools");
            Assert.AreEqual(0, minimum, "A pass must not allocate because pools were added.");
        }

        [Test]
        public void AllocationMeasurementSeesAnAllocatingPool(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.Budget,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            byte[] retained = null;
            ProbePool pool = RegisterProbes(1)[0];
            pool.OnVisit = _ => retained = new byte[KnownAllocationLength];
            pool.OnCount = _ => retained = new byte[KnownAllocationLength];

            long allocated = MeasurePass(pass);

            Assert.IsTrue(retained != null);
            Assert.LessOrEqual(KnownAllocationLength, allocated);
        }

        [Test]
        public void PassOverPoolsWithoutIdleItemsAllocatesNothing()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            float clock = 1f;
            List<WallstopGenericPool<object>> pools = new List<WallstopGenericPool<object>>();
            try
            {
                long minimum = long.MaxValue;
                for (int sample = 0; sample < 4; ++sample)
                {
                    int added = pools.Count + 5;
                    for (int index = 0; index < added; ++index)
                    {
                        WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                            () => new object(),
                            preWarmCount: 3,
                            options: new PoolOptions<object> { TimeProvider = () => clock }
                        );
                        pools.Add(pool);
                    }
                    clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds / 5f;
                    long allocated = MeasurePass(PoolRegistryPass.Maintenance);
                    if (0 < sample)
                    {
                        minimum = Math.Min(minimum, allocated);
                    }
                }

                Assert.AreEqual(0, minimum);
                foreach (WallstopGenericPool<object> pool in pools)
                {
                    Assert.AreEqual(3, pool.Count);
                }
            }
            finally
            {
                foreach (WallstopGenericPool<object> pool in pools)
                {
                    pool.Dispose();
                }
            }
        }

        [Test]
        public void EveryLivePoolIsVisitedOnceFromNewestToOldest(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            RegisterProbes(6);

            int purged = RunPass(pass);

            List<ProbePool> expected = new List<ProbePool>(_pools);
            expected.Reverse();
            CollectionAssert.AreEqual(expected, _visits);
            Assert.AreEqual(ExpectedPurged(pass, 6), purged);
        }

        [Test]
        public void CallbackThatRemovesPoolsNeverSkipsOrRepeatsAnother(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass,
            [Values(0, 1, 2, 3, 4)] int actor,
            [Values(0, 1, 2, 3, 4)] int removed
        )
        {
            RegisterProbes(5);
            _pools[actor].OnVisit = _ => GlobalPoolRegistry.Unregister(_pools[removed]);

            int purged = RunPass(pass);

            for (int index = 0; index < _pools.Count; ++index)
            {
                bool removedBeforeItsTurn = index == removed && removed < actor;
                Assert.AreEqual(
                    removedBeforeItsTurn ? 0 : 1,
                    CountVisits(_pools[index]),
                    $"Pool {index}"
                );
            }
            Assert.AreEqual(ExpectedPurged(pass, _visits.Count), purged);
            Assert.AreEqual(4, GlobalPoolRegistry.RegisteredCount);
        }

        [Test]
        public void PoolsRegisteredByACallbackWaitForTheNextPass(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass,
            [Values(false, true)] bool removeVisitedPools
        )
        {
            RegisterProbes(5);
            List<ProbePool> added = new List<ProbePool>();
            _pools[1].OnVisit = pool =>
            {
                pool.OnVisit = null;
                if (removeVisitedPools)
                {
                    for (int index = 1; index < 5; ++index)
                    {
                        GlobalPoolRegistry.Unregister(_pools[index]);
                    }
                }
                added.AddRange(RegisterProbes(10));
            };

            RunPass(pass);

            for (int index = 0; index < 5; ++index)
            {
                Assert.AreEqual(1, CountVisits(_pools[index]), $"Pool {index}");
            }
            foreach (ProbePool pool in added)
            {
                Assert.AreEqual(0, CountVisits(pool));
            }

            RunPass(pass);

            foreach (ProbePool pool in added)
            {
                Assert.AreEqual(1, CountVisits(pool));
            }
        }

        [Test]
        public void PoolRegisteredAgainDuringAPassCountsAsNew(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass,
            [Values(0, 2, 4)] int moved
        )
        {
            RegisterProbes(5);
            _pools[2].OnVisit = pool =>
            {
                pool.OnVisit = null;
                GlobalPoolRegistry.Unregister(_pools[moved]);
                GlobalPoolRegistry.Register(_pools[moved]);
            };

            RunPass(pass);

            for (int index = 0; index < _pools.Count; ++index)
            {
                bool movedBeforeItsTurn = index == moved && moved < 2;
                Assert.AreEqual(
                    movedBeforeItsTurn ? 0 : 1,
                    CountVisits(_pools[index]),
                    $"Pool {index}"
                );
            }

            _visits.Clear();
            RunPass(pass);

            Assert.AreEqual(5, _visits.Count);
            Assert.AreSame(_pools[moved], _visits[0]);
        }

        [Test]
        public void EveryRegistrationLinksOnlyToTheLiveOneBeforeIt()
        {
            RegisterProbes(8);
            PoolRegistration first = GlobalPoolRegistry.RegisteredPools[0];
            PoolRegistration middle = GlobalPoolRegistry.RegisteredPools[4];
            foreach (int index in new[] { 0, 4, 3, 7 })
            {
                GlobalPoolRegistry.Unregister(_pools[index]);
            }
            RegisterProbes(2);

            List<PoolRegistration> registrations = GlobalPoolRegistry.RegisteredPools;
            Assert.AreEqual(6, registrations.Count);
            PoolRegistration older = null;
            foreach (PoolRegistration registration in registrations)
            {
                Assert.AreSame(older, registration.Older);
                Assert.IsFalse(registration.IsRemoved);
                older = registration;
            }
            Assert.IsTrue(first.IsRemoved);
            Assert.IsTrue(middle.IsRemoved);
        }

        [Test]
        public void ThrowingPoolDoesNotStopTheOthers(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            RegisterProbes(5);
            _pools[4].OnVisit = _ => throw new InvalidOperationException("newest");
            _pools[2].OnVisit = pool =>
            {
                GlobalPoolRegistry.Unregister(pool);
                throw new InvalidOperationException("middle");
            };

            int purged = RunPass(pass);

            foreach (ProbePool pool in _pools)
            {
                Assert.AreEqual(1, CountVisits(pool));
            }
            Assert.AreEqual(ExpectedPurged(pass, 3), purged);
        }

        [Test]
        public void NestedPassVisitsEveryPoolOnItsOwn(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            RegisterProbes(5);
            _pools[2].OnVisit = pool =>
            {
                pool.OnVisit = null;
                GlobalPoolRegistry.Unregister(_pools[3]);
                RunPass(pass);
            };

            RunPass(pass);

            Assert.AreEqual(2, CountVisits(_pools[0]));
            Assert.AreEqual(2, CountVisits(_pools[1]));
            Assert.AreEqual(2, CountVisits(_pools[2]));
            Assert.AreEqual(1, CountVisits(_pools[3]));
            Assert.AreEqual(2, CountVisits(_pools[4]));
        }

        [Test]
        public void ReplacingEveryPoolDuringAPassEndsIt(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            RegisterProbes(5);
            List<ProbePool> replacements = new List<ProbePool>();
            _pools[3].OnVisit = _ =>
            {
                foreach (ProbePool pool in _pools)
                {
                    GlobalPoolRegistry.Unregister(pool);
                }
                replacements.AddRange(RegisterProbes(10));
            };

            RunPass(pass);

            CollectionAssert.AreEqual(new[] { _pools[4], _pools[3] }, _visits);

            _visits.Clear();
            RunPass(pass);

            replacements.Reverse();
            CollectionAssert.AreEqual(replacements, _visits);
        }

        [Test]
        public void CallbacksRunWithoutTheRegistryLock(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            bool heldRegistryLock = true;
            RegisterProbes(3);
            _pools[1].OnVisit = _ =>
                heldRegistryLock = Monitor.IsEntered(GlobalPoolRegistry.RegistryLock);

            RunPass(pass);

            Assert.IsFalse(heldRegistryLock);
        }

        [Test]
        public void PassRemovesDeadReferencesAndKeepsLivePools(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.Budget,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            RegisterProbes(2);
            WeakReference orphan = RegisterOrphan(null);
            RegisterProbes(2);
            IgnoreUnlessCollected(orphan);
            Assert.AreEqual(5, GlobalPoolRegistry.RegisteredCount);

            RunPass(pass);

            Assert.AreEqual(4, GlobalPoolRegistry.RegisteredCount);
            Assert.AreEqual(pass == PoolRegistryPass.Budget ? 0 : 4, _visits.Count);
        }

        [Test]
        public void OverBudgetPassKeepsLeastRecentlyUsedOrderAndTotals()
        {
            float[] accessTimes = { 30f, 10f, 20f, 10f, 40f };
            RegisterProbes(accessTimes.Length);
            for (int index = 0; index < accessTimes.Length; ++index)
            {
                _pools[index].LastAccessTime = accessTimes[index];
                _pools[index].CurrentPooledCount = 10;
            }
            _pools[3].MinRetainCount = 8;
            GlobalPoolRegistry.GlobalMaxPooledItems = 25;

            int purged = GlobalPoolRegistry.EnforceBudget();

            Assert.AreEqual(25, purged);
            Assert.AreEqual(25, GlobalPoolRegistry.CurrentTotalPooledItems);
            CollectionAssert.AreEqual(
                new[] { _pools[3], _pools[1], _pools[2], _pools[0] },
                _visits
            );
            CollectionAssert.AreEqual(
                new[] { 7, 0, 0, 8, 10 },
                _pools.ConvertAll(pool => pool.CurrentPooledCount)
            );
        }

        [Test]
        public void RepeatedOverBudgetPassAllocatesNothing()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            RegisterProbes(1);
            _pools[0].CurrentPooledCount = 10;
            _pools[0].MinRetainCount = 10;
            GlobalPoolRegistry.GlobalMaxPooledItems = 5;
            MeasurePass(PoolRegistryPass.Budget);

            long minimum = long.MaxValue;
            for (int sample = 0; sample < ThreadAllocationCounter.MinimumSampleCount; ++sample)
            {
                minimum = Math.Min(minimum, MeasurePass(PoolRegistryPass.Budget));
            }

            Assert.AreEqual(0, minimum);
        }

        [Test]
        public void AutomaticMaintenanceIsOnByDefaultAndAfterAReset()
        {
            Assert.IsTrue(GlobalPoolRegistry.AutomaticMaintenanceEnabled);

            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
            Assert.IsFalse(GlobalPoolRegistry.AutomaticMaintenanceEnabled);

            GlobalPoolRegistry.ResetBudgetSettings();
            Assert.IsTrue(GlobalPoolRegistry.AutomaticMaintenanceEnabled);
        }

        [Test]
        public void ExplicitPassReapsIdleItemsWhileAutomaticMaintenanceIsOff()
        {
            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
            float clock = 1f;
            using WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                () => new object(),
                preWarmCount: 3,
                options: new PoolOptions<object> { TimeProvider = () => clock }
            );
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(3, pool.Count);

            clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
            GlobalPoolRegistry.RunMaintenance();

            Assert.AreEqual(0, pool.Count);
        }

        [Test]
        public void PassPurgesAtMostThePoolLimitAndThenWaitsForThePoolInterval()
        {
            float clock = 1f;
            using WallstopGenericPool<object> pool = CreateIdlePool(() => clock);
            clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;

            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(90, pool.Count);

            GlobalPoolRegistry.RunMaintenance();
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(90, pool.Count, "A second call before the interval changes nothing.");

            clock += PoolOptions<object>.DefaultPurgeIntervalSeconds;
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(80, pool.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PassWithoutAPoolLimitPurgesEveryExpiredItem(bool setBeforeCreation)
        {
            if (setBeforeCreation)
            {
                PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation = 0;
            }
            float clock = 1f;
            using WallstopGenericPool<object> pool = CreateIdlePool(() => clock);
            if (!setBeforeCreation)
            {
                pool.MaxPurgesPerOperation = 0;
            }
            GlobalPoolRegistry.RunMaintenance();
            Assert.AreEqual(100, pool.Count);

            clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
            GlobalPoolRegistry.RunMaintenance();

            Assert.AreEqual(0, pool.Count);
        }

        [Test]
        public void PurgeAllPoolsEmptiesEveryPoolToItsMinimumInOneCall()
        {
            float clock = 1f;
            using WallstopGenericPool<object> expired = CreateIdlePool(() => clock);
            clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
            using WallstopGenericPool<object> fresh = CreateIdlePool(() => clock);
            fresh.MinRetainCount = 5;
            using WallstopGenericPool<object> optedOut = CreateIdlePool(() => clock);
            optedOut.Triggers = PurgeTrigger.Explicit;

            int purged = PoolPurgeSettings.PurgeAllPools();

            Assert.AreEqual(295, purged);
            Assert.AreEqual(0, expired.Count);
            Assert.AreEqual(5, fresh.Count);
            Assert.AreEqual(0, optedOut.Count);
        }

        [Test]
        public void PurgeAllPoolsSkipsAPoolAfterAUsageSpikeUnlessTold()
        {
            float clock = 1f;
            using WallstopGenericPool<object> pool = CreateIdlePool(() => clock);
            for (int rental = 0; rental < 20; ++rental)
            {
                clock += 1f;
                using (pool.Get()) { }
            }
            List<PooledResource<object>> leases = new List<PooledResource<object>>();
            for (int rental = 0; rental < 50; ++rental)
            {
                leases.Add(pool.Get());
            }
            foreach (PooledResource<object> lease in leases)
            {
                lease.Dispose();
            }

            Assert.AreEqual(0, PoolPurgeSettings.PurgeAllPools());
            Assert.AreEqual(100, pool.Count);

            Assert.AreEqual(100, PoolPurgeSettings.PurgeAllPools(false, PurgeReason.Explicit));
            Assert.AreEqual(0, pool.Count);
        }

        [Test]
        public void PoolStillPurgesOnItsOwnRentalsWhileAutomaticMaintenanceIsOff()
        {
            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
            float clock = 1f;
            using WallstopGenericPool<object> pool = CreateIdlePool(() => clock);
            clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;

            using (pool.Get()) { }

            Assert.AreEqual(90, pool.Count);
        }

        [Test]
        public void LifecyclePurgesStillRunWhileAutomaticMaintenanceIsOff(
            [Values(
                PurgeReason.MemoryPressure,
                PurgeReason.AppBackgrounded,
                PurgeReason.SceneUnloaded
            )]
                PurgeReason reason
        )
        {
            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
            using WallstopGenericPool<object> pool = CreateIdlePool(() => 1f);

            switch (reason)
            {
                case PurgeReason.MemoryPressure:
                {
                    PoolPurgeSettings.OnLowMemory();
                    break;
                }
                case PurgeReason.AppBackgrounded:
                {
                    PoolPurgeSettings.OnFocusChanged(false);
                    break;
                }
                default:
                {
                    PoolPurgeSettings.OnSceneUnloaded(default);
                    break;
                }
            }

            Assert.AreEqual(0, pool.Count);
        }

        [Test]
        public void ResettingPurgeSettingsLeavesAutomaticMaintenanceOff()
        {
            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;

            PoolPurgeSettings.ResetToDefaults();

            Assert.IsFalse(GlobalPoolRegistry.AutomaticMaintenanceEnabled);
        }

        [Test]
        public void ReturningALeaseChecksTheBudgetWhileAutomaticMaintenanceIsOff()
        {
            GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
            GlobalPoolRegistry.GlobalMaxPooledItems = 2;
            using WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                () => new object(),
                preWarmCount: 5
            );
            GlobalPoolRegistry._lastBudgetEnforcementTime =
                GlobalPoolRegistry.BudgetNotYetEnforcedTime;

            using (pool.Get()) { }

            Assert.AreEqual(2, pool.Count);
        }

#if !SINGLE_THREADED
        [Test]
        public void PassLeavesNoStrongReferenceToAPool(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.Budget,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass,
            [Values(false, true)] bool overBudget,
            [Values(false, true)] bool throwing
        )
        {
            const int orphanCount = 8;
            GlobalPoolRegistry.GlobalMaxPooledItems = overBudget ? 1 : 1000;
            Action<ProbePool> callback = null;
            if (throwing)
            {
                callback = _ => throw new InvalidOperationException("callback");
            }
            WeakReference control = null;
            WeakReference[] orphans = new WeakReference[orphanCount];
            RunOnWorker(() =>
            {
                control = RegisterOrphan(null);
                PoolStateTestUtilities.ClearRegistry();
                for (int index = 0; index < orphanCount; ++index)
                {
                    orphans[index] = RegisterOrphan(callback);
                }
                RunPass(pass);
            });
            IgnoreUnlessCollected(control);

            int collected = 0;
            foreach (WeakReference orphan in orphans)
            {
                if (TryCollect(orphan))
                {
                    ++collected;
                }
            }

            Assert.Less(
                orphanCount / 2,
                collected,
                "A conservative collector can keep a stray pool; a list left behind keeps them all."
            );
        }

        [Test]
        public void FirstPassOnAThreadAllocatesNothing(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.Budget,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            RegisterProbes(40);
            MeasurePass(pass);

            long minimum = long.MaxValue;
            for (int sample = 0; sample < 3; ++sample)
            {
                RegisterProbes(_pools.Count);
                long allocated = -1;
                RunOnWorker(() => allocated = MeasurePass(pass));
                Assert.LessOrEqual(0, allocated);
                minimum = Math.Min(minimum, allocated);
            }

            Assert.AreEqual(0, minimum);
        }

        [Test]
        public void LivePoolsAreVisitedOncePerPassWhileWorkersAddAndRemovePools(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            const int workerCount = 4;
            const int churnPerWorker = 2000;
            const int liveCount = 32;
            int[] visits = new int[liveCount];
            List<ProbePool> live = new List<ProbePool>(liveCount);
            List<ProbePool> spacers = new List<ProbePool>(liveCount);
            for (int index = 0; index < liveCount; ++index)
            {
                int slot = index;
                ProbePool spacer = new ProbePool(null);
                spacers.Add(spacer);
                GlobalPoolRegistry.Register(spacer);
                ProbePool pool = new ProbePool(null)
                {
                    OnVisit = _ => Interlocked.Increment(ref visits[slot]),
                };
                live.Add(pool);
                GlobalPoolRegistry.Register(pool);
            }

            Exception[] failures = new Exception[workerCount];
            int running = workerCount;
            Thread[] workers = new Thread[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                int slot = worker;
                workers[worker] = ProgressJoin.CreateWorker(() =>
                {
                    try
                    {
                        for (int index = slot; index < liveCount; index += workerCount)
                        {
                            GlobalPoolRegistry.Unregister(spacers[index]);
                        }
                        for (int iteration = 0; iteration < churnPerWorker; ++iteration)
                        {
                            using WallstopGenericPool<object> churned =
                                new WallstopGenericPool<object>(
                                    () => new object(),
                                    preWarmCount: 1
                                );
                            using (churned.Get()) { }
                        }
                    }
                    catch (Exception exception)
                    {
                        failures[slot] = exception;
                    }
                    finally
                    {
                        Interlocked.Decrement(ref running);
                    }
                });
            }

            foreach (Thread worker in workers)
            {
                worker.Start();
            }
            int passes = 0;
            do
            {
                RunPass(pass);
                ++passes;
            } while (0 < Volatile.Read(ref running));

            foreach (Thread worker in workers)
            {
                Assert.IsTrue(
                    ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(30), out string leak),
                    leak
                );
            }
            CollectionAssert.AreEqual(new Exception[workerCount], failures);
            TestContext.WriteLine($"{passes} passes");
            for (int index = 0; index < liveCount; ++index)
            {
                Assert.AreEqual(passes, visits[index], $"Live pool {index}");
            }
            GC.KeepAlive(live);
            GC.KeepAlive(spacers);
        }

        [Test]
        public void ConcurrentPassesEachVisitEveryPool(
            [Values(
                PoolRegistryPass.Maintenance,
                PoolRegistryPass.PurgeAll,
                PoolRegistryPass.ForceFullPurgeAll
            )]
                PoolRegistryPass pass
        )
        {
            const int workerCount = 4;
            const int passesPerWorker = 200;
            const int liveCount = 16;
            int[] visits = new int[liveCount];
            List<ProbePool> live = new List<ProbePool>(liveCount);
            for (int index = 0; index < liveCount; ++index)
            {
                int slot = index;
                ProbePool pool = new ProbePool(null)
                {
                    OnVisit = _ => Interlocked.Increment(ref visits[slot]),
                };
                live.Add(pool);
                GlobalPoolRegistry.Register(pool);
            }

            Exception[] failures = new Exception[workerCount];
            Thread[] workers = new Thread[workerCount];
            for (int worker = 0; worker < workerCount; ++worker)
            {
                int slot = worker;
                workers[worker] = ProgressJoin.CreateWorker(() =>
                {
                    try
                    {
                        for (int index = 0; index < passesPerWorker; ++index)
                        {
                            RunPass(pass);
                        }
                    }
                    catch (Exception exception)
                    {
                        failures[slot] = exception;
                    }
                });
                workers[worker].Start();
            }
            foreach (Thread worker in workers)
            {
                Assert.IsTrue(
                    ProgressJoin.WaitForExit(worker, TimeSpan.FromSeconds(30), out string leak),
                    leak
                );
            }

            CollectionAssert.AreEqual(new Exception[workerCount], failures);
            for (int index = 0; index < liveCount; ++index)
            {
                Assert.AreEqual(workerCount * passesPerWorker, visits[index], $"Pool {index}");
            }
            GC.KeepAlive(live);
        }
#endif

        private long MeasurePass(PoolRegistryPass pass)
        {
            _visits.Clear();
            _visits.Capacity = Math.Max(_visits.Capacity, _pools.Count * 2);
            long before = ThreadAllocationCounter.Read();
            RunPass(pass);
            return ThreadAllocationCounter.Read() - before;
        }

        private int CountVisits(ProbePool pool)
        {
            int count = 0;
            foreach (ProbePool visited in _visits)
            {
                if (ReferenceEquals(visited, pool))
                {
                    ++count;
                }
            }
            return count;
        }

        private List<ProbePool> RegisterProbes(int count)
        {
            List<ProbePool> added = new List<ProbePool>(count);
            for (int index = 0; index < count; ++index)
            {
                ProbePool pool = new ProbePool(_visits);
                added.Add(pool);
                _pools.Add(pool);
                GlobalPoolRegistry.Register(pool);
            }
            return added;
        }

        private sealed class ProbePool
            : GlobalPoolRegistry.IPoolStatistics,
                IAutomaticPoolMaintenance
        {
            public Action<ProbePool> OnVisit { get; set; }

            public Action<ProbePool> OnCount { get; set; }

            public int MinRetainCount { get; set; }

            public float LastAccessTime { get; set; }

            public int CurrentPooledCount
            {
                get
                {
                    OnCount?.Invoke(this);
                    return _currentPooledCount;
                }
                set => _currentPooledCount = value;
            }

            private readonly List<ProbePool> _visits;
            private int _currentPooledCount;

            public ProbePool(List<ProbePool> visits)
            {
                _visits = visits;
            }

            public void Maintain()
            {
                Visit();
            }

            public int Purge(PurgeReason reason, bool ignoreHysteresis = false)
            {
                Visit();
                return 1;
            }

            public int ForceFullPurge(PurgeReason reason, bool ignoreHysteresis = false)
            {
                Visit();
                return 1;
            }

            public int PurgeForBudget(int count)
            {
                Visit();
                int purged = Math.Min(count, Math.Max(0, _currentPooledCount - MinRetainCount));
                _currentPooledCount -= purged;
                return purged;
            }

            private void Visit()
            {
                _visits?.Add(this);
                OnVisit?.Invoke(this);
            }
        }
    }
}
