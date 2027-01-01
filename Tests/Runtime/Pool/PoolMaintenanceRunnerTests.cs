// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Pool
{
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [Category("Slow")]
    [Timeout(60000)]
    public sealed class PoolMaintenanceRunnerTests
    {
        [Test]
        public void RuntimeStartupCreatesOneRunnerAndInitializationIsIdempotent()
        {
            PoolMaintenanceRunner[] initial =
                Resources.FindObjectsOfTypeAll<PoolMaintenanceRunner>();
            Assert.AreEqual(
                1,
                initial.Length,
                "Player startup must install the maintenance runner."
            );
            PoolMaintenanceRunner.Initialize();
            PoolMaintenanceRunner.Initialize();
            PoolMaintenanceRunner[] runners =
                Resources.FindObjectsOfTypeAll<PoolMaintenanceRunner>();
            Assert.AreEqual(1, runners.Length);
            Assert.AreSame(initial[0], runners[0]);
            Assert.AreEqual(HideFlags.HideInHierarchy, runners[0].gameObject.hideFlags);
            Assert.IsTrue(runners[0].enabled);
        }

        [UnityTest]
        public IEnumerator PendingCleanupResumesAfterRunnerLoss([Values] bool watchFirst)
        {
            int calls = 0;
            LinkedListNode<System.Action> check = new(() => ++calls);
            try
            {
                PoolMaintenanceRunner.Initialize();
                if (watchFirst)
                {
                    PendingEffectCleanup.Watch(check);
                }
                foreach (
                    PoolMaintenanceRunner runner in Resources.FindObjectsOfTypeAll<PoolMaintenanceRunner>()
                )
                {
                    Object.Destroy(runner.gameObject); // UNH-SUPPRESS: Simulate loss of the update owner.
                }
                yield return null;
                if (!watchFirst)
                {
                    PendingEffectCleanup.Watch(check);
                }

                int afterLoss = calls;
                Stopwatch deadline = Stopwatch.StartNew();
                while (calls == afterLoss && deadline.Elapsed.TotalSeconds < 5)
                {
                    yield return null;
                }
                Assert.That(calls, Is.GreaterThan(afterLoss));
                Assert.That(
                    Resources.FindObjectsOfTypeAll<PoolMaintenanceRunner>(),
                    Has.Length.EqualTo(1)
                );
            }
            finally
            {
                PendingEffectCleanup.Cancel(check);
                PoolMaintenanceRunner.Initialize();
            }
        }

        [UnityTest]
        public IEnumerator IdlePoolIsReapedAtZeroTimeScaleWithoutAnotherRental(
            [Values(false, true)] bool lengthenIntervalFirst
        )
        {
            bool previousMemoryMonitoring = MemoryPressureMonitor.Enabled;
            float previousScale = Time.timeScale;
            PoolPurgeSettings.ResetToDefaults();
            MemoryPressureMonitor.Enabled = false;
            float clock = 1f;
            try
            {
                using WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                    () => new object(),
                    preWarmCount: 3,
                    options: new PoolOptions<object> { TimeProvider = () => clock }
                );
                Assert.IsTrue(pool.UseIntelligentPurging);
                Assert.AreEqual(3, pool.Count);
                GlobalPoolRegistry.BudgetEnforcementIntervalSeconds = lengthenIntervalFirst
                    ? float.Epsilon
                    : GlobalPoolRegistry.DefaultBudgetEnforcementIntervalSeconds;
                foreach (
                    PoolMaintenanceRunner runner in Resources.FindObjectsOfTypeAll<PoolMaintenanceRunner>()
                )
                {
                    Object.Destroy(runner.gameObject); // UNH-SUPPRESS: Restart the global frame-loop owner to establish a fresh interval.
                }
                yield return null;
                PoolMaintenanceRunner.Initialize();
                yield return null;
                yield return null;
                clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
                Time.timeScale = 0f;
                if (lengthenIntervalFirst)
                {
                    GlobalPoolRegistry.BudgetEnforcementIntervalSeconds =
                        GlobalPoolRegistry.DefaultBudgetEnforcementIntervalSeconds;
                    for (int frame = 0; frame < 3; ++frame)
                    {
                        yield return null;
                    }
                    Assert.AreEqual(
                        3,
                        pool.Count,
                        "Lengthening the live interval must defer maintenance."
                    );
                }
                GlobalPoolRegistry.BudgetEnforcementIntervalSeconds = float.Epsilon;
                Stopwatch deadline = Stopwatch.StartNew();
                while (0 < pool.Count && deadline.Elapsed.TotalSeconds < 5)
                {
                    yield return null;
                }
                Assert.AreEqual(0, pool.Count, "The runtime frame loop must clean an idle pool.");
                Assert.AreEqual(0, pool.GetStatistics().RentCount);
            }
            finally
            {
                Time.timeScale = previousScale;
                MemoryPressureMonitor.Enabled = previousMemoryMonitoring;
                PoolPurgeSettings.ResetToDefaults();
                PoolMaintenanceRunner.Initialize();
            }
        }

        [UnityTest]
        public IEnumerator TurningAutomaticMaintenanceOffStopsOnlyTheRunner()
        {
            bool previousMemoryMonitoring = MemoryPressureMonitor.Enabled;
            PoolPurgeSettings.ResetToDefaults();
            GlobalPoolRegistry.ResetBudgetSettings();
            MemoryPressureMonitor.Enabled = false;
            float clock = 1f;
            try
            {
                PoolMaintenanceRunner.Initialize();
                GlobalPoolRegistry.BudgetEnforcementIntervalSeconds = float.Epsilon;
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
                using WallstopGenericPool<object> pool = new WallstopGenericPool<object>(
                    () => new object(),
                    preWarmCount: 3,
                    options: new PoolOptions<object> { TimeProvider = () => clock }
                );
                clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
                for (int frame = 0; frame < 5; ++frame)
                {
                    yield return null;
                }
                Assert.AreEqual(3, pool.Count, "The runner must stay idle while it is off.");

                GlobalPoolRegistry.RunMaintenance();
                Assert.AreEqual(0, pool.Count, "An explicit pass must work while it is off.");

                using WallstopGenericPool<object> second = new WallstopGenericPool<object>(
                    () => new object(),
                    preWarmCount: 3,
                    options: new PoolOptions<object> { TimeProvider = () => clock }
                );
                clock += PoolPurgeSettings.DefaultIdleTimeoutSeconds + 1f;
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = true;
                Stopwatch deadline = Stopwatch.StartNew();
                while (0 < second.Count && deadline.Elapsed.TotalSeconds < 5)
                {
                    yield return null;
                }
                Assert.AreEqual(0, second.Count, "The runner must resume when it is turned on.");
            }
            finally
            {
                GlobalPoolRegistry.ResetBudgetSettings();
                PoolPurgeSettings.ResetToDefaults();
                MemoryPressureMonitor.Enabled = previousMemoryMonitoring;
            }
        }
    }
}
