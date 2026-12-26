// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class BuffersWaitInstructionTests : CommonTestBase
    {
        private IDisposable _waitInstructionScope;

        private static IEnumerator MeasureRealtimeWait(float seconds, List<float> elapsed)
        {
            float started = Time.realtimeSinceStartup;
            yield return Buffers.GetWaitForSecondsRealTime(seconds);
            elapsed.Add(Time.realtimeSinceStartup - started);
        }

        [SetUp]
        public void SetUp()
        {
            _waitInstructionScope = new WaitInstructionCacheScope();
        }

        [TearDown]
        public override void TearDown()
        {
            base.TearDown();
            _waitInstructionScope?.Dispose();
        }

        [Test]
        public void GetWaitForSecondsCachesByValue()
        {
            WaitForSeconds a1 = Buffers.GetWaitForSeconds(0.25f);
            WaitForSeconds a2 = Buffers.GetWaitForSeconds(0.25f);
            WaitForSeconds b = Buffers.GetWaitForSeconds(0.5f);

            Assert.AreSame(a1, a2);
            Assert.AreNotSame(a1, b);
        }

        [TestCase(1f, float.Epsilon)]
        [TestCase(-1f, float.Epsilon)]
        [TestCase(float.MaxValue, 1e-20f)]
        [TestCase(float.MinValue, 1e-20f)]
        [TestCase(float.MaxValue, 2e38f)]
        public void QuantizationPreservesFiniteDurationWhenArithmeticOverflows(
            float seconds,
            float step
        )
        {
            Buffers.WaitInstructionQuantizationStepSeconds = step;
            WaitForSecondsRealtime wait = Buffers.GetWaitForSecondsRealTime(seconds);
            Assert.AreEqual(seconds, wait.waitTime);
            Assert.AreEqual(seconds, Buffers.TryGetWaitForSecondsRealtimePooled(seconds).waitTime);
        }

        [Test]
        public void RealtimeWaitsAreQuantizedAndNeverCached()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;
            Buffers.WaitInstructionMaxDistinctEntries = 1;
            for (int index = 1; index < 4; ++index)
            {
                float seconds = index * 0.1f;
                float requested = seconds + 0.04f;
                WaitForSecondsRealtime wait = Buffers.GetWaitForSecondsRealTime(requested);
                WaitForSecondsRealtime pooled = Buffers.TryGetWaitForSecondsRealtimePooled(
                    requested
                );
                Assert.AreEqual(seconds, wait.waitTime, 0.000001f);
                Assert.AreEqual(seconds, pooled.waitTime, 0.000001f);
            }

            WaitInstructionCacheDiagnostics diagnostics =
                Buffers.WaitForSecondsRealtimeCacheDiagnostics;
            Assert.AreEqual("WaitForSecondsRealtime", diagnostics.CacheName);
            Assert.AreEqual(0, diagnostics.DistinctEntries);
            Assert.AreEqual(0, diagnostics.LimitRefusals);
            Assert.AreEqual(0, diagnostics.Evictions);
        }

        [UnityTest]
        public IEnumerator VariableDurationsWaitInPlayMode()
        {
            float previousTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 1f;
                float[] durations = { 0.04f, 0.12f, 0.04f };
                foreach (float seconds in durations)
                {
                    float started = Time.time;
                    yield return Buffers.GetWaitForSeconds(seconds);
                    Assert.GreaterOrEqual(Time.time - started, seconds - 0.005f);
                    Assert.Less(Time.time - started, seconds + 2f);
                }
                Assert.AreEqual(2, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [UnityTest]
        public IEnumerator VariableDurationsUseQuantizationAfterCacheFills()
        {
            float previousTimeScale = Time.timeScale;
            try
            {
                Time.timeScale = 1f;
                Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;
                Buffers.WaitInstructionMaxDistinctEntries = 1;
                Buffers.GetWaitForSeconds(0.2f);
                float seconds = 0.06f;
                float started = Time.time;
                yield return Buffers.GetWaitForSeconds(seconds);
                Assert.GreaterOrEqual(Time.time - started, 0.095f);
                Assert.Less(Time.time - started, 2.1f);
                Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            }
            finally
            {
                Time.timeScale = previousTimeScale;
            }
        }

        [Test]
        public void ComputedDurationsKeepTheCacheBounded()
        {
            Buffers.WaitInstructionMaxDistinctEntries = 8;
            for (int index = 0; index < 20; ++index)
            {
                Assert.IsTrue(Buffers.GetWaitForSeconds(index / 100f) != null);
            }
            Assert.AreEqual(8, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void EveryRealtimeWaitHasItsOwnInstance()
        {
            WaitForSecondsRealtime[] waits =
            {
                Buffers.GetWaitForSecondsRealTime(1f),
                Buffers.GetWaitForSecondsRealTime(1f),
                Buffers.TryGetWaitForSecondsRealtimePooled(1f),
                Buffers.TryGetWaitForSecondsRealtimePooled(1f),
            };

            CollectionAssert.AllItemsAreUnique(waits);
            foreach (WaitForSecondsRealtime wait in waits)
            {
                Assert.AreEqual(1f, wait.waitTime);
            }
        }

        [UnityTest]
        public IEnumerator RealtimeWaitsThatStartTogetherEndTogether()
        {
            EnabledProbe runner = Track(new GameObject("Realtime waits"))
                .AddComponent<EnabledProbe>();
            const float seconds = 0.3f;
            const int count = 3;
            List<float> elapsed = new();
            List<Coroutine> coroutines = new();
            for (int index = 0; index < count; ++index)
            {
                coroutines.Add(runner.StartCoroutine(MeasureRealtimeWait(seconds, elapsed)));
            }

            Assert.AreEqual(count, coroutines.Count);

            float started = Time.realtimeSinceStartup;
            while (elapsed.Count < count && Time.realtimeSinceStartup - started < 5f)
            {
                yield return null;
            }

            Assert.AreEqual(count, elapsed.Count);
            foreach (float duration in elapsed)
            {
                Assert.GreaterOrEqual(duration, seconds - 0.005f);
                Assert.Less(duration, elapsed[0] + 0.1f);
            }
        }

        [UnityTest]
        public IEnumerator RealtimeWaitIsFullAfterAnotherOneWasStopped()
        {
            EnabledProbe runner = Track(new GameObject("Stopped wait"))
                .AddComponent<EnabledProbe>();
            const float seconds = 0.2f;
            List<float> elapsed = new();
            Coroutine stopped = runner.StartCoroutine(MeasureRealtimeWait(seconds, elapsed));
            yield return null;
            runner.StopCoroutine(stopped);
            yield return new WaitForSecondsRealtime(seconds * 1.5f);

            yield return MeasureRealtimeWait(seconds, elapsed);
            Assert.AreEqual(1, elapsed.Count);
            Assert.GreaterOrEqual(elapsed[0], seconds - 0.005f);
        }

        [TestCase(0.14f, 0.1f)]
        [TestCase(0.149f, 0.1f)]
        [TestCase(0.151f, 0.2f)]
        [TestCase(0.16f, 0.2f)]
        [TestCase(0.26f, 0.3f)]
        public void QuantizationRoundsDurationsToNearestStep(
            float requestedSeconds,
            float expectedQuantizedSeconds
        )
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds baseline = Buffers.GetWaitForSeconds(expectedQuantizedSeconds);
            WaitForSeconds quantized = Buffers.GetWaitForSeconds(requestedSeconds);

            Assert.AreSame(baseline, quantized);
            Assert.IsTrue(Buffers.WaitForSecondsCacheDiagnostics.IsQuantized);
        }

        [TestCase(0.049f, 0.051f)]
        [TestCase(0.14f, 0.16f)]
        [TestCase(1.249f, 1.251f)]
        public void QuantizationSeparatesDurationsAcrossStepBoundaries(
            float firstSeconds,
            float secondSeconds
        )
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds first = Buffers.GetWaitForSeconds(firstSeconds);
            WaitForSeconds second = Buffers.GetWaitForSeconds(secondSeconds);

            Assert.AreNotSame(first, second);
        }

        [TestCase(0.24f, 0.22f)]
        public void TryGetQuantizationCollapsesDurations(float firstSeconds, float secondSeconds)
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;
            Buffers.WaitInstructionMaxDistinctEntries = 8;

            WaitForSeconds first = Buffers.TryGetWaitForSecondsPooled(firstSeconds);
            WaitForSeconds second = Buffers.TryGetWaitForSecondsPooled(secondSeconds);

            Assert.NotNull(first);
            Assert.AreSame(first, second);

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.IsTrue(diagnostics.IsQuantized);
            Assert.AreEqual(1, diagnostics.DistinctEntries);
        }

        [TestCase(0.24f, 0.26f)]
        public void TryGetQuantizationSeparatesDurations(float firstSeconds, float secondSeconds)
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;
            Buffers.WaitInstructionMaxDistinctEntries = 8;

            WaitForSeconds first = Buffers.TryGetWaitForSecondsPooled(firstSeconds);
            WaitForSeconds second = Buffers.TryGetWaitForSecondsPooled(secondSeconds);

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.AreNotSame(first, second);

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(2, diagnostics.DistinctEntries);
        }

        [Test]
        public void CacheLimitPreventsAdditionalEntries()
        {
            Buffers.WaitInstructionMaxDistinctEntries = 1;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.25f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.25f);
            WaitForSeconds third = Buffers.GetWaitForSeconds(0.5f);
            WaitForSeconds fourth = Buffers.GetWaitForSeconds(0.5f);

            Assert.AreSame(first, second, "cached duration should still reuse pooled instance");
            Assert.AreNotSame(
                third,
                fourth,
                "limit hit should prevent caching additional durations"
            );

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, diagnostics.DistinctEntries);
            Assert.GreaterOrEqual(diagnostics.LimitRefusals, 1);
        }

        [Test]
        public void TryGetWaitForSecondsPooledReturnsNullWhenLimitExceeded()
        {
            Buffers.WaitInstructionMaxDistinctEntries = 1;

            WaitForSeconds cached = Buffers.TryGetWaitForSecondsPooled(0.25f);
            WaitForSeconds shouldBeNull = Buffers.TryGetWaitForSecondsPooled(0.5f);

            Assert.NotNull(cached);
            Assert.IsTrue(shouldBeNull == null, "TryGet should return null when limit exceeded");
        }

        [Test]
        public void LruEvictsOldestDurationWhenEnabled()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);
            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.NotNull(third);

            WaitForSeconds shouldBeNull = Buffers.TryGetWaitForSecondsPooled(0.1f);
            Assert.IsTrue(
                shouldBeNull == null,
                "Least recently used entry should have been evicted."
            );

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, diagnostics.Evictions);
            Assert.IsTrue(diagnostics.IsLruEnabled);
        }

        [Test]
        public void TryGetDoesNotTriggerEvictionWhenCacheOnly()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 1;

            WaitForSeconds cached = Buffers.GetWaitForSeconds(0.1f);
            Assert.NotNull(cached);

            WaitForSeconds shouldBeNull = Buffers.TryGetWaitForSecondsPooled(0.2f);
            Assert.IsTrue(
                shouldBeNull == null,
                "TryGet should return null for non-cached duration"
            );

            WaitForSeconds shouldStillExist = Buffers.TryGetWaitForSecondsPooled(0.1f);
            Assert.NotNull(shouldStillExist);

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(0, diagnostics.Evictions);
        }

        [TestCase(0.25f)]
        public void TryGetPopulatesCacheWhenCapacityAvailable(float seconds)
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 4;

            WaitForSeconds initial = Buffers.TryGetWaitForSecondsPooled(seconds);
            Assert.NotNull(initial);

            WaitForSeconds second = Buffers.TryGetWaitForSecondsPooled(seconds);
            Assert.AreSame(initial, second);

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, diagnostics.DistinctEntries);
            Assert.AreEqual(0, diagnostics.Evictions);
        }

        [Test]
        public void TryGetRefreshesLruOrdering()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);
            WaitForSeconds refreshed = Buffers.TryGetWaitForSecondsPooled(0.1f);

            Assert.AreSame(first, refreshed);

            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);
            Assert.NotNull(third);

            WaitForSeconds shouldRemain = Buffers.TryGetWaitForSecondsPooled(0.1f);
            Assert.NotNull(shouldRemain);

            WaitForSeconds shouldBeEvicted = Buffers.TryGetWaitForSecondsPooled(0.2f);
            Assert.IsTrue(shouldBeEvicted == null, "Entry should have been evicted from cache");

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, diagnostics.Evictions);
        }

        [Test]
        public void LruEvictsMultipleEntriesInCorrectOrder()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 3;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);
            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.NotNull(third);
            Assert.AreEqual(3, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);

            WaitForSeconds fourth = Buffers.GetWaitForSeconds(0.4f);
            Assert.NotNull(fourth);
            Assert.AreEqual(3, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.Evictions);

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.1f) == null,
                "Entry 0.1f should have been evicted"
            );
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.2f));

            WaitForSeconds fifth = Buffers.GetWaitForSeconds(0.5f);
            Assert.NotNull(fifth);
            Assert.AreEqual(2, Buffers.WaitForSecondsCacheDiagnostics.Evictions);

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.3f) == null,
                "Entry 0.3f should have been evicted"
            );
        }

        [Test]
        public void LruAccessUpdatesOrderingPreventingEviction()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);

            WaitForSeconds accessFirst = Buffers.GetWaitForSeconds(0.1f);
            Assert.AreSame(first, accessFirst);

            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);
            Assert.NotNull(third);

            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.1f));
            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.2f) == null,
                "Entry 0.2f should have been evicted as least recently used"
            );
        }

        [Test]
        public void LruWithSingleEntryCacheEvictsOnEveryNewValue()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 1;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            Assert.NotNull(first);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            Assert.AreEqual(0, Buffers.WaitForSecondsCacheDiagnostics.Evictions);

            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);
            Assert.NotNull(second);
            Assert.AreNotSame(first, second);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.Evictions);

            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);
            Assert.NotNull(third);
            Assert.AreNotSame(second, third);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            Assert.AreEqual(2, Buffers.WaitForSecondsCacheDiagnostics.Evictions);
        }

        [Test]
        public void LruDisabledDoesNotEvictAndReportsLimitHits()
        {
            Buffers.WaitInstructionUseLruEviction = false;
            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.2f);
            Assert.NotNull(first);
            Assert.NotNull(second);

            WaitForSeconds third = Buffers.GetWaitForSeconds(0.3f);
            WaitForSeconds fourth = Buffers.GetWaitForSeconds(0.4f);
            Assert.NotNull(third);
            Assert.NotNull(fourth);

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(2, diagnostics.DistinctEntries);
            Assert.AreEqual(0, diagnostics.Evictions);
            Assert.GreaterOrEqual(diagnostics.LimitRefusals, 2);
            Assert.IsFalse(diagnostics.IsLruEnabled);
        }

        [Test]
        public void LruEvictionWithQuantizationEvictsQuantizedValues()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.14f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.24f);
            Assert.AreEqual(
                2,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "After inserting 0.14f (quantized to 0.1f) and 0.24f (quantized to 0.2f), cache should have 2 entries"
            );

            WaitForSeconds third = Buffers.GetWaitForSeconds(0.34f);
            Assert.NotNull(third);
            Assert.AreEqual(
                2,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "After inserting 0.34f (quantized to 0.3f), cache should still have 2 entries due to eviction"
            );
            Assert.AreEqual(
                1,
                Buffers.WaitForSecondsCacheDiagnostics.Evictions,
                "Inserting 0.34f should have triggered exactly 1 eviction of the LRU entry (0.1f)"
            );

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.1f) == null,
                "0.1f should have been evicted as the LRU entry"
            );
            Assert.NotNull(
                Buffers.TryGetWaitForSecondsPooled(0.2f),
                "0.2f should still be cached (was accessed second)"
            );
            Assert.NotNull(
                Buffers.TryGetWaitForSecondsPooled(0.3f),
                "0.3f should be cached (was just inserted)"
            );
        }

        [Test]
        public void QuantizedCacheHitDoesNotTriggerEviction()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.14f);
            WaitForSeconds second = Buffers.GetWaitForSeconds(0.24f);
            Assert.AreEqual(
                2,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "After inserting 0.14f->0.1f and 0.24f->0.2f, cache should have 2 entries"
            );

            WaitForSeconds hitOnFirst = Buffers.GetWaitForSeconds(0.12f);
            Assert.AreSame(
                first,
                hitOnFirst,
                "0.12f should quantize to 0.1f and return the same cached instance"
            );
            Assert.AreEqual(
                2,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "Cache hit should not change entry count"
            );
            Assert.AreEqual(
                0,
                Buffers.WaitForSecondsCacheDiagnostics.Evictions,
                "Cache hit should not trigger eviction"
            );

            WaitForSeconds hitOnSecond = Buffers.GetWaitForSeconds(0.19f);
            Assert.AreSame(
                second,
                hitOnSecond,
                "0.19f should quantize to 0.2f and return the same cached instance"
            );
            Assert.AreEqual(
                0,
                Buffers.WaitForSecondsCacheDiagnostics.Evictions,
                "Cache hit should not trigger eviction"
            );
        }

        [Test]
        public void MultipleValuesInSameQuantizationBucketReturnSameInstance()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 10;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            float[] valuesInSameBucket = { 0.26f, 0.27f, 0.28f, 0.29f, 0.31f, 0.32f, 0.33f, 0.34f };

            WaitForSeconds baseline = Buffers.GetWaitForSeconds(0.3f);
            Assert.AreEqual(
                1,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "Initial 0.3f should create exactly 1 cache entry"
            );

            foreach (float value in valuesInSameBucket)
            {
                WaitForSeconds result = Buffers.GetWaitForSeconds(value);
                Assert.AreSame(
                    baseline,
                    result,
                    $"Value {value}f should quantize to 0.3f and return the same cached instance"
                );
            }

            Assert.AreEqual(
                1,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                "All values should have been cache hits, entry count should still be 1"
            );
            Assert.AreEqual(
                0,
                Buffers.WaitForSecondsCacheDiagnostics.Evictions,
                "No evictions should have occurred"
            );
        }

        [TestCase(0.14f, 0.1f)]
        [TestCase(0.15f, 0.2f)]
        [TestCase(0.16f, 0.2f)]
        [TestCase(0.24f, 0.2f)]
        [TestCase(0.25f, 0.2f)]
        [TestCase(0.26f, 0.3f)]
        [TestCase(0.34f, 0.3f)]
        [TestCase(0.35f, 0.4f)]
        [TestCase(0.36f, 0.4f)]
        public void QuantizationBoundaryValuesWithLru(float inputValue, float expectedQuantized)
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 10;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds baseline = Buffers.GetWaitForSeconds(expectedQuantized);
            WaitForSeconds quantized = Buffers.GetWaitForSeconds(inputValue);

            Assert.AreSame(
                baseline,
                quantized,
                $"Input {inputValue}f should quantize to {expectedQuantized}f and return the same cached instance"
            );
            Assert.AreEqual(
                1,
                Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries,
                $"Both {expectedQuantized}f and {inputValue}f should map to the same cache entry"
            );
        }

        [TestCase(false, 0)]
        [TestCase(true, 0)]
        [TestCase(false, 4)]
        [TestCase(true, 4)]
        public void LoweringWaitLimitKeepsRecentQuantizedDurations(bool useLru, int startingLimit)
        {
            Buffers.WaitInstructionUseLruEviction = useLru;
            Buffers.WaitInstructionMaxDistinctEntries = startingLimit;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.25f;
            WaitForSeconds first = Buffers.GetWaitForSeconds(0.24f);
            Buffers.GetWaitForSeconds(0.5f);
            Buffers.GetWaitForSeconds(0.75f);
            WaitForSeconds fourth = Buffers.GetWaitForSeconds(1f);
            Assert.AreSame(first, Buffers.TryGetWaitForSecondsPooled(0.26f));

            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitInstructionCacheDiagnostics trimmed = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(2, trimmed.MaxDistinctEntries);
            Assert.AreEqual(2, trimmed.DistinctEntries);
            Assert.AreEqual(2, trimmed.Evictions);
            Assert.AreEqual(0, trimmed.LimitRefusals);
            Assert.AreSame(first, Buffers.TryGetWaitForSecondsPooled(0.25f));
            Assert.AreSame(fourth, Buffers.TryGetWaitForSecondsPooled(1f));
            Assert.IsTrue(Buffers.TryGetWaitForSecondsPooled(0.5f) == null);

            WaitForSeconds next = Buffers.GetWaitForSeconds(2f);
            WaitInstructionCacheDiagnostics after = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(2, after.DistinctEntries);
            Assert.AreEqual(useLru ? 3 : 2, after.Evictions);
            Assert.AreEqual(useLru ? 1 : 2, after.LimitRefusals);
            Assert.AreSame(fourth, Buffers.TryGetWaitForSecondsPooled(1f));
            if (useLru)
            {
                Assert.AreSame(next, Buffers.TryGetWaitForSecondsPooled(2f));
            }
            else
            {
                Assert.AreSame(first, Buffers.TryGetWaitForSecondsPooled(0.25f));
            }
        }

        [TestCase(0)]
        [TestCase(-1)]
        [TestCase(int.MinValue)]
        public void NonpositiveWaitLimitAllowsGrowthUntilNextPositiveLimit(int unlimited)
        {
            Buffers.WaitInstructionMaxDistinctEntries = 1;
            WaitForSeconds first = Buffers.GetWaitForSeconds(1f);
            Buffers.WaitInstructionMaxDistinctEntries = unlimited;
            Assert.AreEqual(0, Buffers.WaitInstructionMaxDistinctEntries);
            Buffers.GetWaitForSeconds(2f);
            Buffers.GetWaitForSeconds(3f);
            Assert.AreSame(first, Buffers.TryGetWaitForSecondsPooled(1f));

            Buffers.WaitInstructionMaxDistinctEntries = 1;
            Buffers.WaitInstructionMaxDistinctEntries = 1;
            Buffers.WaitInstructionMaxDistinctEntries = int.MaxValue;

            WaitInstructionCacheDiagnostics after = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, after.DistinctEntries);
            Assert.AreEqual(2, after.Evictions);
            Assert.AreEqual(0, after.LimitRefusals);
            Assert.AreSame(first, Buffers.TryGetWaitForSecondsPooled(1f));
            Assert.IsTrue(Buffers.TryGetWaitForSecondsPooled(2f) != null);
        }

#if !SINGLE_THREADED && (!UNITY_WEBGL || UNITY_EDITOR)
        [Test]
        public void ConcurrentWaitResizesKeepSnapshotsWithinTheLimit()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 32;
            int overLimit = 0;
            System.Threading.Tasks.Parallel.For(0, 1024, index =>
            {
                if (index % 3 == 0)
                {
                    Buffers.WaitInstructionMaxDistinctEntries = index % 2 == 0 ? 1 : 32;
                }
                else
                {
                    Buffers.GetWaitForSeconds(index);
                }
                WaitInstructionCacheDiagnostics snapshot = Buffers.WaitForSecondsCacheDiagnostics;
                if (snapshot.MaxDistinctEntries < snapshot.DistinctEntries)
                {
                    System.Threading.Interlocked.Increment(ref overLimit);
                }
            });

            Buffers.WaitInstructionMaxDistinctEntries = 1;
            Assert.AreEqual(0, overLimit);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }
#endif

        [Test]
        public void LruWithZeroMaxEntriesDisablesLimitEnforcement()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 0;

            for (int i = 0; i < 100; ++i)
            {
                WaitForSeconds instance = Buffers.GetWaitForSeconds(i * 0.01f);
                Assert.NotNull(instance);
            }

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(100, diagnostics.DistinctEntries);
            Assert.AreEqual(0, diagnostics.Evictions);
            Assert.AreEqual(0, diagnostics.LimitRefusals);
        }

        [Test]
        public void DiagnosticsReflectCacheStateAccurately()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 5;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.05f;

            WaitInstructionCacheDiagnostics initial = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual("WaitForSeconds", initial.CacheName);
            Assert.AreEqual(0, initial.DistinctEntries);
            Assert.AreEqual(5, initial.MaxDistinctEntries);
            Assert.AreEqual(0, initial.LimitRefusals);
            Assert.AreEqual(0, initial.Evictions);
            Assert.AreEqual(0.05f, initial.QuantizationStepSeconds, 0.001f);
            Assert.IsTrue(initial.IsQuantized);
            Assert.IsTrue(initial.IsLruEnabled);

            Buffers.GetWaitForSeconds(0.1f);
            Buffers.GetWaitForSeconds(0.2f);
            Buffers.GetWaitForSeconds(0.3f);

            WaitInstructionCacheDiagnostics afterInserts = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(3, afterInserts.DistinctEntries);
            Assert.AreEqual(0, afterInserts.Evictions);

            string toStringResult = afterInserts.ToString();
            Assert.IsTrue(toStringResult.Contains("WaitForSeconds"));
            Assert.IsTrue(toStringResult.Contains("entries=3"));
            Assert.IsTrue(toStringResult.Contains("max=5"));
        }

        [Test]
        public void RepeatedAccessToSameKeyDoesNotEvictOrIncreaseEntryCount()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 2;

            WaitForSeconds first = Buffers.GetWaitForSeconds(0.1f);
            for (int i = 0; i < 100; ++i)
            {
                WaitForSeconds same = Buffers.GetWaitForSeconds(0.1f);
                Assert.AreSame(first, same);
            }

            WaitInstructionCacheDiagnostics diagnostics = Buffers.WaitForSecondsCacheDiagnostics;
            Assert.AreEqual(1, diagnostics.DistinctEntries);
            Assert.AreEqual(0, diagnostics.Evictions);
        }

        [Test]
        public void LruEvictionMaintainsCorrectOrderAfterManyOperations()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 3;

            Buffers.GetWaitForSeconds(0.1f);
            Buffers.GetWaitForSeconds(0.2f);
            Buffers.GetWaitForSeconds(0.3f);

            Buffers.GetWaitForSeconds(0.1f);
            Buffers.GetWaitForSeconds(0.2f);

            Buffers.GetWaitForSeconds(0.4f);

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.3f) == null,
                "Entry 0.3f should have been evicted"
            );
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.1f));
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.2f));
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.4f));

            Buffers.GetWaitForSeconds(0.1f);

            Buffers.GetWaitForSeconds(0.5f);

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0.2f) == null,
                "Entry 0.2f should have been evicted"
            );
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.4f));
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.5f));
            Assert.NotNull(Buffers.TryGetWaitForSecondsPooled(0.1f));
        }

        [Test]
        public void LruEvictionHandlesEdgeCaseDurations()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 3;

            WaitForSeconds zero = Buffers.GetWaitForSeconds(0f);
            WaitForSeconds negative = Buffers.GetWaitForSeconds(-1f);
            WaitForSeconds large = Buffers.GetWaitForSeconds(1000f);

            Assert.NotNull(zero);
            Assert.NotNull(negative);
            Assert.NotNull(large);
            Assert.AreEqual(3, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);

            WaitForSeconds another = Buffers.GetWaitForSeconds(0.5f);
            Assert.NotNull(another);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.Evictions);

            Assert.IsTrue(
                Buffers.TryGetWaitForSecondsPooled(0f) == null,
                "Entry 0f should have been evicted"
            );
        }

        [Test]
        public void TestScopeRestoresPreviousState()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 10;
            Buffers.WaitInstructionQuantizationStepSeconds = 0.25f;

            WaitForSeconds outerInstance = Buffers.GetWaitForSeconds(0.5f);
            Assert.NotNull(outerInstance);

            using (IDisposable innerScope = new WaitInstructionCacheScope())
            {
                Assert.AreEqual(0, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
                Assert.AreEqual(
                    Buffers.WaitInstructionDefaultMaxDistinctEntries,
                    Buffers.WaitInstructionMaxDistinctEntries
                );
                Assert.AreEqual(0f, Buffers.WaitInstructionQuantizationStepSeconds);
                Assert.IsFalse(Buffers.WaitInstructionUseLruEviction);

                Buffers.WaitInstructionUseLruEviction = true;
                Buffers.WaitInstructionMaxDistinctEntries = 5;

                WaitForSeconds innerInstance = Buffers.GetWaitForSeconds(1f);
                Assert.NotNull(innerInstance);
                Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
            }

            Assert.IsTrue(Buffers.WaitInstructionUseLruEviction);
            Assert.AreEqual(10, Buffers.WaitInstructionMaxDistinctEntries);
            Assert.AreEqual(0.25f, Buffers.WaitInstructionQuantizationStepSeconds, 0.001f);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);

            WaitForSeconds restored = Buffers.TryGetWaitForSecondsPooled(0.5f);
            Assert.AreSame(outerInstance, restored);
        }

        [Test]
        public void LruEvictionCounterIncrementsCorrectly()
        {
            Buffers.WaitInstructionUseLruEviction = true;
            Buffers.WaitInstructionMaxDistinctEntries = 1;

            int expectedEvictions = 0;

            for (int i = 0; i < 10; ++i)
            {
                Buffers.GetWaitForSeconds(i * 0.1f);
                if (0 < i)
                {
                    ++expectedEvictions;
                }
                Assert.AreEqual(
                    expectedEvictions,
                    Buffers.WaitForSecondsCacheDiagnostics.Evictions
                );
            }

            Assert.AreEqual(9, Buffers.WaitForSecondsCacheDiagnostics.Evictions);
        }

        [Test]
        public void QuantizationUsesBankersRoundingAtHalfwayPoints()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            float[] halfwayInputs =
            {
                0.15f,
                0.25f,
                0.35f,
                0.45f,
                0.55f,
                0.65f,
                0.75f,
                0.85f,
                0.95f,
            };
            float[] expectedOutputs = { 0.2f, 0.2f, 0.4f, 0.4f, 0.6f, 0.6f, 0.8f, 0.8f, 1.0f };

            for (int i = 0; i < halfwayInputs.Length; ++i)
            {
                float input = halfwayInputs[i];
                float expected = expectedOutputs[i];

                WaitForSeconds baseline = Buffers.GetWaitForSeconds(expected);
                WaitForSeconds result = Buffers.GetWaitForSeconds(input);

                float normalized = input / 0.1f;
                float normalizedAsFloat32 = (float)normalized;

                Assert.AreSame(
                    baseline,
                    result,
                    $"Input {input}f: normalized={normalizedAsFloat32}f, expected to quantize to {expected}f (banker's rounding to even)"
                );
            }
        }

        [TestCase(0.05f, 0.0f)]
        [TestCase(0.15f, 0.2f)]
        [TestCase(0.25f, 0.2f)]
        [TestCase(0.35f, 0.4f)]
        [TestCase(0.45f, 0.4f)]
        [TestCase(0.55f, 0.6f)]
        [TestCase(0.65f, 0.6f)]
        [TestCase(0.75f, 0.8f)]
        [TestCase(0.85f, 0.8f)]
        [TestCase(0.95f, 1.0f)]
        public void QuantizationHalfwayPointsRoundToNearestEven(
            float inputValue,
            float expectedQuantized
        )
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds baseline = Buffers.GetWaitForSeconds(expectedQuantized);
            WaitForSeconds quantized = Buffers.GetWaitForSeconds(inputValue);

            float normalized = inputValue / 0.1f;
            int roundedMultiplier = Mathf.RoundToInt(normalized);

            Assert.AreSame(
                baseline,
                quantized,
                $"Input {inputValue}f: normalized={normalized}f, rounded multiplier={roundedMultiplier}, expected {expectedQuantized}f"
            );
        }

        [Test]
        public void QuantizationHandlesNaN()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds nanResult = Buffers.GetWaitForSeconds(float.NaN);

            Assert.IsTrue(
                nanResult != null,
                "GetWaitForSeconds should return non-null for NaN input"
            );
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void QuantizationHandlesPositiveInfinity()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds infResult = Buffers.GetWaitForSeconds(float.PositiveInfinity);

            Assert.IsTrue(
                infResult != null,
                "GetWaitForSeconds should return non-null for PositiveInfinity input"
            );
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void QuantizationHandlesNegativeInfinity()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds negInfResult = Buffers.GetWaitForSeconds(float.NegativeInfinity);

            Assert.IsTrue(
                negInfResult != null,
                "GetWaitForSeconds should return non-null for NegativeInfinity input"
            );
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void QuantizationHandlesNegativeValues()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds negResult = Buffers.GetWaitForSeconds(-0.14f);
            WaitForSeconds negBaseline = Buffers.GetWaitForSeconds(-0.1f);

            Assert.AreSame(negBaseline, negResult);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void QuantizationHandlesZero()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds zeroResult1 = Buffers.GetWaitForSeconds(0f);
            WaitForSeconds zeroResult2 = Buffers.GetWaitForSeconds(0.04f);

            Assert.AreSame(zeroResult1, zeroResult2);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [Test]
        public void QuantizationWithVerySmallStepPreservesPrecision()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.001f;

            WaitForSeconds result1 = Buffers.GetWaitForSeconds(0.0014f);
            WaitForSeconds result2 = Buffers.GetWaitForSeconds(0.001f);

            Assert.AreSame(result1, result2);
        }

        [Test]
        public void QuantizationWithLargeStepCollapsesValues()
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 1.0f;

            WaitForSeconds result1 = Buffers.GetWaitForSeconds(0.4f);
            WaitForSeconds result2 = Buffers.GetWaitForSeconds(0.0f);

            Assert.AreSame(result1, result2);
            Assert.AreEqual(1, Buffers.WaitForSecondsCacheDiagnostics.DistinctEntries);
        }

        [TestCase(0.1001f, 0.1f)]
        [TestCase(0.0999f, 0.1f)]
        [TestCase(0.1499f, 0.1f)]
        [TestCase(0.1501f, 0.2f)]
        public void QuantizationNearBoundaryValues(float inputValue, float expectedQuantized)
        {
            Buffers.WaitInstructionQuantizationStepSeconds = 0.1f;

            WaitForSeconds baseline = Buffers.GetWaitForSeconds(expectedQuantized);
            WaitForSeconds quantized = Buffers.GetWaitForSeconds(inputValue);

            Assert.AreSame(baseline, quantized);
        }
    }
}
