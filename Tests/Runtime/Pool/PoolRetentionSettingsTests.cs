// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Pool
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    internal sealed class PoolRetentionSettingsTests
    {
        private float _now;
        private PoolPurgeSettingsScope _settings;

        private static void RentTogether<T>(WallstopGenericPool<T> pool, int count = 5)
            where T : class
        {
            PooledResource<T>[] leases = new PooledResource<T>[count];
            int rented = 0;
            try
            {
                for (; rented < count; ++rented)
                {
                    leases[rented] = pool.Get();
                }
                Assert.AreEqual(0, pool.CurrentPooledCount);
            }
            finally
            {
                for (int index = 0; index < rented; ++index)
                {
                    leases[index].Dispose();
                }
            }
        }

        [SetUp]
        public void SetUp()
        {
            _now = 1f;
            _settings = new PoolPurgeSettingsScope();
            try
            {
                PoolPurgeSettings.ResetToDefaults();
                MemoryPressureMonitor.Enabled = false;
                GlobalPoolRegistry.BudgetEnforcementEnabled = false;
            }
            catch
            {
                TearDown();
                throw;
            }
        }

        [TearDown]
        public void TearDown()
        {
            _settings?.Dispose();
            _settings = null;
        }

        [Test]
        public void OrdinaryDefaultsRemainUnboundedAndPeriodic()
        {
            using WallstopGenericPool<Item> pool = new(() => new Item());
            Assert.AreEqual(0, pool.MaxPoolSize);
            Assert.AreEqual(0, pool.MinRetainCount);
            Assert.AreEqual(2, pool.WarmRetainCount);
            Assert.AreEqual(300f, pool.IdleTimeoutSeconds);
            Assert.AreEqual(PurgeTrigger.Periodic, pool.Triggers);
            Assert.IsTrue(pool.UseIntelligentPurging);
            RentTogether(pool);
            Assert.AreEqual(5, pool.CurrentPooledCount);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void InheritedLimitTrimsReturnsDespiteHigherWarmTarget(bool useGlobal)
        {
            PoolPurgeSettings.DefaultGlobalWarmRetainCount = 6;
            if (useGlobal)
            {
                PoolPurgeSettings.DefaultGlobalMaxPoolSize = 2;
            }
            else
            {
                PoolPurgeSettings.Configure<Item>(o => o.MaxPoolSize = 2);
            }

            using WallstopGenericPool<Item> pool = new(() => new Item());
            PoolPurgeSettings.ResetToDefaults();
            RentTogether(pool);
            Assert.AreEqual(2, pool.CurrentPooledCount);
            Assert.AreEqual(3, pool.GetStatistics().CapacityPurges);
            Assert.AreEqual(6, pool.WarmRetainCount);
            Assert.AreEqual(PurgeTrigger.OnReturn | PurgeTrigger.Periodic, pool.Triggers);
        }

        [Test]
        public void SharedListHonorsTheOpenGenericLimitOnReturn()
        {
            PoolPurgeSettings.ConfigureGeneric(typeof(List<>), o => o.MaxPoolSize = 2);
            WallstopGenericPool<List<SharedItem>> pool = Buffers<SharedItem>.List;
            try
            {
                RentTogether(pool);
                Assert.AreEqual(2, pool.CurrentPooledCount);
            }
            finally
            {
                pool.Purge(PurgeReason.Explicit, ignoreHysteresis: true);
            }
        }

        [Test]
        public void OtherSharedCollectionsReadSettingsAtFirstAccess()
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 3;
            Assert.AreEqual(3, DictionaryBuffer<int, SharedItem>.Dictionary.MaxPoolSize);
            Assert.AreEqual(3, SetBuffers<SharedItem>.SortedSet.MaxPoolSize);
            Assert.AreEqual(3, LinkedListBuffer<SharedItem>.LinkedList.MaxPoolSize);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void GlobalOptOutDistinguishesAnExplicitDefaultTimeout(bool configure)
        {
            if (configure)
            {
                PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds =
                    PoolPurgeSettings.DefaultIdleTimeoutSeconds;
            }
            PoolPurgeSettings.DisableGlobally();
            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                options: new PoolOptions<Item> { TimeProvider = () => _now }
            );
            RentTogether(pool);
            _now += PoolPurgeSettings.DefaultIdleTimeoutSeconds;
            using (pool.Get())
            {
                Assert.AreEqual(configure ? 0 : 4, pool.CurrentPooledCount);
            }
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void SizeLimitAloneKeepsDefaultIdleCleanupOff(bool generic, bool fromSettings)
        {
            PoolPurgeSettings.DisableGlobally();
            if (fromSettings)
            {
                PoolPurgeTypeOptions policy = new() { MaxPoolSize = 2 };
                if (generic)
                {
                    PoolPurgeSettings.ConfigureGenericFromSettings(typeof(List<>), policy);
                }
                else
                {
                    PoolPurgeSettings.ConfigureFromSettings(typeof(List<Item>), policy);
                }
            }
            else if (generic)
            {
                PoolPurgeSettings.ConfigureGeneric(typeof(List<>), o => o.MaxPoolSize = 2);
            }
            else
            {
                PoolPurgeSettings.Configure<List<Item>>(o => o.MaxPoolSize = 2);
            }

            AssertIdleMaintenance(() => new List<Item>(), 0f);
        }

        [TestCase(0f)]
        [TestCase(300f)]
        public void ExplicitGlobalTimeoutAppliesOnlyWhenInherited(float globalTimeout)
        {
            PoolPurgeSettings.DisableGlobally();
            PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = globalTimeout;
            PoolPurgeSettings.Configure<Item>(o => o.MaxPoolSize = 2);
            AssertIdleMaintenance(() => new Item(), globalTimeout);
            AssertIdleMaintenance(() => new List<Item>(), globalTimeout);
            AssertIdleMaintenance(() => new StringBuilder(), 0f);
            AssertIdleMaintenance(() => new byte[1], 0f);
            AssertIdleMaintenance(() => new LinkedList<Item>(), 0f);
        }

        [TestCase(false, 0f)]
        [TestCase(true, 150f)]
        public void SizeAdjustmentRespectsAnExplicitTypeTimeout(bool configure, float expected)
        {
            PoolPurgeSettings.DisableGlobally();
            PoolPurgeSettings.LargeObjectThresholdBytes = 0;
            PoolPurgeSettings.Configure<Item>(o =>
            {
                o.MaxPoolSize = 2;
                if (configure)
                {
                    o.IdleTimeoutSeconds = PoolPurgeSettings.DefaultIdleTimeoutSeconds;
                }
            });

            AssertIdleMaintenance(() => new Item(), expected);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ExplicitTimeoutsSurviveGlobalOptOut(bool generic)
        {
            PoolPurgeSettings.DisableGlobally();
            PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = 0f;
            if (generic)
            {
                PoolPurgeSettings.ConfigureGeneric(typeof(List<>), o =>
                    o.IdleTimeoutSeconds = 300f
                );
            }
            else
            {
                PoolPurgeSettings.Configure<List<Item>>(o => o.IdleTimeoutSeconds = 300f);
            }

            AssertIdleMaintenance(() => new List<Item>(), 300f);
            AssertIdleMaintenance(() => new List<Item>(), 0f, instanceTimeout: 0f);
            AssertIdleMaintenance(() => new StringBuilder(), 300f, instanceTimeout: 300f);
        }

        [Test]
        public void HigherPrioritySizePolicyDoesNotInheritAnUnselectedProjectTimeout()
        {
            PoolPurgeSettings.DisableGlobally();
            PoolPurgeSettings.ConfigureFromSettings(
                typeof(Item),
                new PoolPurgeTypeOptions { IdleTimeoutSeconds = 300f }
            );
            AssertIdleMaintenance(() => new Item(), 300f);
            PoolPurgeSettings.Configure<Item>(o => o.MaxPoolSize = 2);
            AssertIdleMaintenance(() => new Item(), 0f);
        }

        [Test]
        public void OptingBackInRestoresTheAutomaticTimeout()
        {
            PoolPurgeSettings.DisableGlobally();
            PoolPurgeEffectiveOptions raw =
                PoolPurgeSettings.GetSizeAwareEffectiveOptions<StringBuilder>();
            using WallstopGenericPool<StringBuilder> pool = new(
                () => new StringBuilder(),
                options: new PoolOptions<StringBuilder> { UseIntelligentPurging = true }
            );

            Assert.IsFalse(raw.Enabled);
            Assert.AreEqual(120f, raw.IdleTimeoutSeconds);
            Assert.IsTrue(pool.UseIntelligentPurging);
            Assert.AreEqual(raw.IdleTimeoutSeconds, pool.IdleTimeoutSeconds);
        }

        [TestCase(PurgeTrigger.Explicit)]
        [TestCase(PurgeTrigger.Periodic)]
        [TestCase(PurgeTrigger.OnRent)]
        public void ExplicitTriggersOverrideInheritedReturnChecks(PurgeTrigger triggers)
        {
            PoolPurgeSettings.Configure<Item>(o => o.MaxPoolSize = 2);
            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                options: new PoolOptions<Item> { Triggers = triggers, TimeProvider = () => _now }
            );
            RentTogether(pool);
            Assert.AreEqual(2, pool.MaxPoolSize);
            Assert.AreEqual(triggers, pool.Triggers);
            Assert.AreEqual(5, pool.CurrentPooledCount);
        }

        [Test]
        public void ExplicitSizeAloneKeepsPeriodicTrigger()
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 1;
            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                options: new PoolOptions<Item> { MaxPoolSize = 3, TimeProvider = () => _now }
            );
            RentTogether(pool);
            Assert.AreEqual(3, pool.MaxPoolSize);
            Assert.AreEqual(PurgeTrigger.Periodic, pool.Triggers);
            Assert.AreEqual(5, pool.CurrentPooledCount);
        }

        [TestCase(true, 2)]
        [TestCase(false, 2)]
        [TestCase(false, 0)]
        public void IdleAndManualPurgesHonorInheritedFloorsWithIntelligenceOff(
            bool global,
            int floor
        )
        {
            if (global)
            {
                PoolPurgeSettings.DisableGlobally();
                PoolPurgeSettings.DefaultGlobalMinRetainCount = floor;
                PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = 60f;
            }
            else
            {
                PoolPurgeSettings.Configure<Item>(o =>
                {
                    o.Enabled = false;
                    o.MinRetainCount = floor;
                    o.IdleTimeoutSeconds = 60f;
                });
            }

            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                options: new PoolOptions<Item>
                {
                    TimeProvider = () => _now,
                    IdleTimeoutSeconds = null,
                    WarmRetainCount = 0,
                }
            );
            Assert.IsFalse(pool.UseIntelligentPurging);
            Assert.AreEqual(60f, pool.IdleTimeoutSeconds);
            RentTogether(pool);
            Assert.AreEqual(5 - floor, pool.Purge());
            Assert.AreEqual(floor, pool.CurrentPooledCount);
            RentTogether(pool);
            _now += 60f;
            using (pool.Get())
            {
                Assert.AreEqual(Math.Max(0, floor - 1), pool.CurrentPooledCount);
                Assert.AreEqual(5 - floor, pool.GetStatistics().IdleTimeoutPurges);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ProjectSettingsApplyToReturnedItems(bool generic)
        {
            PoolPurgeTypeOptions settings = new()
            {
                MaxPoolSize = 3,
                MinRetainCount = 1,
                WarmRetainCount = 0,
                IdleTimeoutSeconds = 42f,
            };
            if (generic)
            {
                PoolPurgeSettings.ConfigureGenericFromSettings(typeof(List<>), settings);
            }
            else
            {
                PoolPurgeSettings.ConfigureFromSettings(typeof(List<Item>), settings);
            }

            using WallstopGenericPool<List<Item>> pool = new(
                () => new List<Item>(),
                options: new PoolOptions<List<Item>> { MaxPoolSize = null }
            );
            RentTogether(pool);
            Assert.AreEqual(3, pool.CurrentPooledCount);
            Assert.AreEqual(42f, pool.IdleTimeoutSeconds);
            Assert.AreEqual(2, pool.Purge(PurgeReason.Explicit, ignoreHysteresis: true));
            Assert.AreEqual(1, pool.CurrentPooledCount);
        }

        [Test]
        public void BuiltInAndAttributedFloorsSurviveExplicitCleanup()
        {
            using WallstopGenericPool<List<Item>> lists = new(() => new List<Item>());
            using WallstopGenericPool<AttributedItem> attributed = new(() => new AttributedItem());
            RentTogether(lists);
            RentTogether(attributed);
            lists.Purge(PurgeReason.Explicit, ignoreHysteresis: true);
            attributed.Purge(PurgeReason.Explicit, ignoreHysteresis: true);
            Assert.AreEqual(2, lists.CurrentPooledCount);
            Assert.AreEqual(3, attributed.CurrentPooledCount);
            Assert.AreEqual(90f, attributed.IdleTimeoutSeconds);
        }

        [TestCase(0, 0, 0f, 5)]
        [TestCase(3, 1, 9f, 3)]
        public void ExplicitLimitsOverrideEveryInheritedValue(
            int cap,
            int floor,
            float idle,
            int retained
        )
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 4;
            PoolPurgeSettings.DefaultGlobalMinRetainCount = 2;
            PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = 60f;
            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                options: new PoolOptions<Item>
                {
                    MaxPoolSize = cap,
                    MinRetainCount = floor,
                    IdleTimeoutSeconds = idle,
                    WarmRetainCount = 0,
                    Triggers = PurgeTrigger.OnReturn | PurgeTrigger.Periodic,
                    TimeProvider = () => _now,
                }
            );
            RentTogether(pool);
            Assert.AreEqual(retained, pool.CurrentPooledCount);
            Assert.AreEqual(idle, pool.IdleTimeoutSeconds);
            _now += 60f;
            using (pool.Get())
            {
                Assert.AreEqual(idle == 0f ? retained - 1 : floor - 1, pool.CurrentPooledCount);
            }
            pool.Purge();
            Assert.AreEqual(floor, pool.CurrentPooledCount);
        }

        [TestCase(false, 0)]
        [TestCase(true, 2)]
        public void PrewarmRequiresARealRentalToActivateTheWarmFloor(bool rent, int retained)
        {
            using WallstopGenericPool<Item> pool = new(
                () => new Item(),
                preWarmCount: 4,
                options: new PoolOptions<Item>
                {
                    TimeProvider = () => 0f,
                    UseIntelligentPurging = false,
                    IdleTimeoutSeconds = 60f,
                    WarmRetainCount = 2,
                }
            );
            if (rent)
            {
                using (pool.Get()) { }
            }
            Assert.AreEqual(4 - retained, pool.Purge());
            Assert.AreEqual(retained, pool.CurrentPooledCount);
        }

        [Test]
        public void AbsoluteFloorSurvivesAConflictingSizeLimit()
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 1;
            PoolPurgeSettings.DefaultGlobalMinRetainCount = 2;
            using WallstopGenericPool<Item> pool = new(() => new Item());
            RentTogether(pool);
            Assert.AreEqual(2, pool.CurrentPooledCount);
            Assert.AreEqual(0, pool.Purge(PurgeReason.Explicit, ignoreHysteresis: true));
        }

        [Test]
        public void DisabledTypeKeepsItsPolicyDespiteGlobalLimits()
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 3;
            PoolPurgeSettings.DefaultGlobalMinRetainCount = 1;
            PoolPurgeSettings.Disable<Item>();
            using WallstopGenericPool<Item> pool = new(() => new Item());
            RentTogether(pool);
            Assert.AreEqual(5, pool.CurrentPooledCount);
            Assert.AreEqual(0f, pool.IdleTimeoutSeconds);
            Assert.AreEqual(5, pool.Purge());
        }

        [Test]
        public void LowFrequencyBoundedPoolExpiresAtSmallestPositiveTimeout()
        {
            List<PurgeReason> reasons = new();
            PoolOptions<Item> options = PoolOptions<Item>.Bounded(
                4,
                UnityEngine.Mathf.Epsilon,
                (_, reason) => reasons.Add(reason)
            );
            options.TimeProvider = () => _now;
            using WallstopGenericPool<Item> pool = new(() => new Item(), options: options);
            using (pool.Get())
            {
                Assert.AreEqual(0, pool.CurrentPooledCount);
            }
            _now += 60f;
            Assert.AreEqual(1f, pool.GetStatistics().RentalsPerMinute);
            using (pool.Get())
            {
                CollectionAssert.AreEqual(new[] { PurgeReason.IdleTimeout }, reasons);
            }
        }

        [Test]
        public void SizeAwareExpiryPreservesPositiveTimeoutAndExplicitOptOut()
        {
            PoolPurgeSettings.SizeAwarePoliciesEnabled = true;
            PoolPurgeSettings.LargeObjectThresholdBytes = 1;
            PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds = UnityEngine.Mathf.Epsilon;
            PoolPurgeSettings.LargeObjectIdleTimeoutMultiplier = 0.5f;
            Assert.Greater(
                PoolPurgeSettings.GetSizeAwareEffectiveOptions<Item>().IdleTimeoutSeconds,
                0f
            );
            PoolPurgeSettings.LargeObjectIdleTimeoutMultiplier = 0f;
            Assert.AreEqual(
                0f,
                PoolPurgeSettings.GetSizeAwareEffectiveOptions<Item>().IdleTimeoutSeconds
            );
        }

        [Test]
        public void BoundedReturnsAndPeriodicExpiryRetireEachItemOnce()
        {
            PoolPurgeSettings.DefaultGlobalMaxPoolSize = 9;
            PoolPurgeSettings.DefaultGlobalMinRetainCount = 8;
            PoolPurgeSettings.DefaultGlobalWarmRetainCount = 7;
            List<Item> purged = new();
            List<PurgeReason> reasons = new();
            List<Item> disposed = new();
            PoolOptions<Item> options = PoolOptions<Item>.Bounded(4, 60f, (item, reason) =>
            {
                purged.Add(item);
                reasons.Add(reason);
            });
            options.TimeProvider = () => _now;

            using (
                WallstopGenericPool<Item> pool = new(
                    () => new Item(),
                    onDisposal: disposed.Add,
                    options: options
                )
            )
            {
                Assert.AreEqual(4, pool.MaxPoolSize);
                Assert.AreEqual(0, pool.MinRetainCount);
                Assert.AreEqual(0, pool.WarmRetainCount);
                Assert.AreEqual(60f, pool.IdleTimeoutSeconds);
                Assert.AreEqual(PurgeTrigger.OnReturn | PurgeTrigger.Periodic, pool.Triggers);
                Assert.IsFalse(pool.UseIntelligentPurging);
                RentTogether(pool, 6);
                Assert.AreEqual(4, pool.CurrentPooledCount);
                Assert.AreEqual(2, disposed.Count);
                _now += 60f;
                using (pool.Get())
                {
                    Assert.AreEqual(0, pool.CurrentPooledCount);
                    Assert.AreEqual(6, disposed.Count);
                    CollectionAssert.AreEquivalent(purged, disposed);
                }
            }
            Assert.AreEqual(7, disposed.Count);
            CollectionAssert.AllItemsAreUnique(disposed);
            CollectionAssert.AreEqual(
                new[]
                {
                    PurgeReason.CapacityExceeded,
                    PurgeReason.CapacityExceeded,
                    PurgeReason.IdleTimeout,
                    PurgeReason.IdleTimeout,
                    PurgeReason.IdleTimeout,
                    PurgeReason.IdleTimeout,
                },
                reasons
            );
        }

        [TestCase(0)]
        [TestCase(-1)]
        public void BoundedRejectsNonpositiveLimits(int maxIdleItems)
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                PoolOptions<Item>.Bounded(maxIdleItems, 60f)
            );
            Assert.AreEqual(nameof(maxIdleItems), error.ParamName);
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.NegativeInfinity)]
        [TestCase(float.PositiveInfinity)]
        public void BoundedRejectsInvalidTimeouts(float idleSeconds)
        {
            ArgumentOutOfRangeException error = Assert.Throws<ArgumentOutOfRangeException>(() =>
                PoolOptions<Item>.Bounded(4, idleSeconds)
            );
            Assert.AreEqual(nameof(idleSeconds), error.ParamName);
        }

        [TestCase(false, TestName = "PoolRetention.RestoresInheritedTimeout")]
        [TestCase(true, TestName = "PoolRetention.RestoresExplicitDefaultTimeout")]
        public void NestedFixtureRestoresAppliedPolicies(bool explicitTimeout)
        {
            PoolPurgeSettings.DisableGlobally();
            if (explicitTimeout)
            {
                PoolPurgeSettings.DefaultGlobalIdleTimeoutSeconds =
                    PoolPurgeSettings.DefaultIdleTimeoutSeconds;
            }
            PoolPurgeSettings.PurgeOnLowMemory = false;
            PoolPurgeSettings.PurgeOnAppBackground = false;
            PoolPurgeSettings.PurgeOnSceneUnload = false;
            PoolPurgeSettings.SizeAwarePoliciesEnabled = false;
            PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation = 11;
            PoolPurgeSettings.Configure<Item>(options => options.MaxPoolSize = 51);
            PoolPurgeSettings.ConfigureGenericFromSettings(
                typeof(Queue<>),
                new PoolPurgeTypeOptions { MaxPoolSize = 52 }
            );
            MemoryPressureMonitor.Enabled = true;
            GlobalPoolRegistry.BudgetEnforcementEnabled = true;

            PoolRetentionSettingsTests inner = new();
            inner.SetUp();
            try
            {
                inner.InheritedLimitTrimsReturnsDespiteHigherWarmTarget(false);
            }
            finally
            {
                inner.TearDown();
            }

            Assert.IsFalse(PoolPurgeSettings.GlobalEnabled);
            Assert.IsFalse(PoolPurgeSettings.PurgeOnLowMemory);
            Assert.IsFalse(PoolPurgeSettings.PurgeOnAppBackground);
            Assert.IsFalse(PoolPurgeSettings.PurgeOnSceneUnload);
            Assert.IsFalse(PoolPurgeSettings.SizeAwarePoliciesEnabled);
            Assert.AreEqual(11, PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation);
            Assert.AreEqual(51, PoolPurgeSettings.GetEffectiveOptions<Item>().MaxPoolSize);
            Assert.AreEqual(52, PoolPurgeSettings.GetEffectiveOptions<Queue<Item>>().MaxPoolSize);
            Assert.IsTrue(MemoryPressureMonitor.Enabled);
            Assert.IsTrue(GlobalPoolRegistry.BudgetEnforcementEnabled);
            using WallstopGenericPool<Item> restored = new(() => new Item());
            Assert.AreEqual(
                explicitTimeout ? PoolPurgeSettings.DefaultIdleTimeoutSeconds : 0f,
                restored.IdleTimeoutSeconds
            );
        }

        [Test]
        public void CheckingIdleExpiryLeavesOtherPoolsUntouched()
        {
            PoolOptions<Item> options = PoolOptions<Item>.Bounded(1, 10f);
            options.TimeProvider = () => _now;
            using WallstopGenericPool<Item> other = new(() => new Item(), options: options);
            RentTogether(other, 1);

            AssertIdleMaintenance(() => new Item(), PoolPurgeSettings.DefaultIdleTimeoutSeconds);

            Assert.AreEqual(1, other.CurrentPooledCount);
            ((IAutomaticPoolMaintenance)other).Maintain();
            Assert.AreEqual(0, other.CurrentPooledCount);
        }

        private void AssertIdleMaintenance<T>(
            Func<T> producer,
            float expectedTimeout,
            float? instanceTimeout = null
        )
            where T : class
        {
            List<T> disposed = new();
            List<PurgeReason> reasons = new();
            PoolOptions<T> options = new()
            {
                TimeProvider = () => _now,
                MinRetainCount = 0,
                WarmRetainCount = 0,
                IdleTimeoutSeconds = instanceTimeout,
                OnPurge = (_, reason) => reasons.Add(reason),
            };
            using (
                WallstopGenericPool<T> pool = new(
                    producer,
                    onDisposal: disposed.Add,
                    options: options
                )
            )
            {
                RentTogether(pool, 2);
                Assert.AreEqual(2, pool.CurrentPooledCount);
                _now += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
                ((IAutomaticPoolMaintenance)pool).Maintain();

                int purged = expectedTimeout == 0f ? 0 : 2;
                Assert.AreEqual(2 - purged, pool.CurrentPooledCount, typeof(T).Name);
                Assert.AreEqual(purged, disposed.Count);
                Assert.AreEqual(purged, reasons.Count);
                Assert.AreEqual(purged, pool.GetStatistics().IdleTimeoutPurges);
                Assert.AreEqual(expectedTimeout, pool.IdleTimeoutSeconds);
                foreach (PurgeReason reason in reasons)
                {
                    Assert.AreEqual(PurgeReason.IdleTimeout, reason);
                }
            }

            Assert.AreEqual(2, disposed.Count);
            Assert.AreNotSame(disposed[0], disposed[1]);
        }

        private sealed class Item { }

        private sealed class SharedItem { }

        [PoolPurgePolicy(true, idleTimeoutSeconds: 90f, minRetainCount: 3, warmRetainCount: 0)]
        private sealed class AttributedItem { }
    }
}
