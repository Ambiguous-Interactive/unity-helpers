// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;
    using NUnit.Framework;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.TestUtils;

    // UNH-SUPPRESS UNH008: FrameBenchmark is the sampler under test, not a performance benchmark fixture.
    [TestFixture]
    [Category("Fast")]
    public sealed class FrameBenchmarkTests
    {
        private static int GenerationZeroCount(bool collect = false)
        {
            try
            {
                if (collect)
                {
                    GC.Collect(0);
                }
                return GC.CollectionCount(0);
            }
            catch (Exception exception)
                when (exception is NotSupportedException || exception is NotImplementedException)
            {
                Assert.Ignore("The runtime has no generation-zero collection control.");
                return 0;
            }
        }

        private static void AssertSeries(List<double> readings, FrameTimeSummary actual)
        {
            double[] samples = readings.ToArray();
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary expected);
            Assert.That(created, Is.EqualTo(0 < readings.Count));
            Assert.That(actual, Is.EqualTo(expected));
        }

        [Test]
        public void TryCreateReturnsFalseForEmptySamples()
        {
            double[] samples = Array.Empty<double>();
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsFalse(created);
            Assert.That(summary.Count, Is.EqualTo(0));
            Assert.That(summary, Is.EqualTo(default(FrameTimeSummary)));
            Assert.IsTrue(summary == default(FrameTimeSummary));
        }

        [Test]
        public void TryCreateReturnsFalseForNegativeSample()
        {
            double[] samples = { 0.016d, -0.001d, 0.02d };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsFalse(created);
            Assert.That(summary.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryCreateReturnsFalseForNanSample()
        {
            double[] samples = { 0.016d, double.NaN };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsFalse(created);
            Assert.That(summary.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryCreateReturnsFalseForInfinitySample()
        {
            double[] positiveSamples = { 0.016d, double.PositiveInfinity };
            double[] negativeSamples = { 0.016d, double.NegativeInfinity };
            Assert.IsFalse(
                FrameTimeSummary.TryCreate(positiveSamples, out FrameTimeSummary positiveSummary)
            );
            Assert.That(positiveSummary.Count, Is.EqualTo(0));
            Assert.IsFalse(
                FrameTimeSummary.TryCreate(negativeSamples, out FrameTimeSummary negativeSummary)
            );
            Assert.That(negativeSummary.Count, Is.EqualTo(0));
        }

        [Test]
        public void TryCreateComputesAllStatisticsForSingleSample()
        {
            double[] samples = { 2d };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsTrue(created);
            Assert.That(summary.Count, Is.EqualTo(1));
            Assert.That(summary.MeanSeconds, Is.EqualTo(2d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(2d));
            Assert.That(summary.P99Seconds, Is.EqualTo(2d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(2d));
        }

        [Test]
        public void TryCreateComputesStatisticsForFourSamples()
        {
            double[] samples = { 1d, 2d, 3d, 4d };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsTrue(created);
            Assert.That(summary.Count, Is.EqualTo(4));
            Assert.That(summary.MeanSeconds, Is.EqualTo(2.5d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(2.5d));
            Assert.That(summary.P99Seconds, Is.EqualTo(4d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(4d));
        }

        [Test]
        public void TryCreateComputesStatisticsAndLeavesInputUnchangedForUnsortedSamples()
        {
            double[] samples = { 4d, 1d, 3d, 2d };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsTrue(created);
            Assert.That(summary.Count, Is.EqualTo(4));
            Assert.That(summary.MeanSeconds, Is.EqualTo(2.5d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(2.5d));
            Assert.That(summary.P99Seconds, Is.EqualTo(4d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(4d));
            Assert.That(samples, Is.EqualTo(new[] { 4d, 1d, 3d, 2d }));
        }

        [Test]
        public void TryCreateComputesPercentileAndMedianForHundredSamples()
        {
            double[] samples = new double[100];
            for (int index = 0; index < samples.Length; ++index)
            {
                samples[index] = index + 1;
            }
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsTrue(created);
            Assert.That(summary.Count, Is.EqualTo(100));
            Assert.That(summary.MeanSeconds, Is.EqualTo(50.5d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(50.5d));
            Assert.That(summary.P99Seconds, Is.EqualTo(99d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(100d));
        }

        [Test]
        public void TryCreateKeepsMeanFiniteForOverflowingSum()
        {
            double[] samples = { 1e308d, 1e308d };
            bool created = FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary);
            Assert.IsTrue(created);
            Assert.That(summary.Count, Is.EqualTo(2));
            Assert.That(summary.MeanSeconds, Is.EqualTo(1e308d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(1e308d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(1e308d));
        }

        [Test]
        public void SummaryEqualityComparesEveryStatistic()
        {
            double[] samples = { 1d, 2d, 3d, 4d };
            double[] otherSamples = { 1d, 2d, 3d, 5d };
            Assert.IsTrue(FrameTimeSummary.TryCreate(samples, out FrameTimeSummary summary));
            Assert.IsTrue(FrameTimeSummary.TryCreate(samples, out FrameTimeSummary sameSummary));
            Assert.IsTrue(
                FrameTimeSummary.TryCreate(otherSamples, out FrameTimeSummary differentSummary)
            );
            Assert.IsTrue(summary.Equals(sameSummary));
            Assert.IsTrue(summary.Equals((object)sameSummary));
            Assert.IsTrue(summary == sameSummary);
            Assert.IsFalse(summary != sameSummary);
            Assert.That(summary.GetHashCode(), Is.EqualTo(sameSummary.GetHashCode()));
            Assert.IsFalse(summary.Equals(differentSummary));
            Assert.IsFalse(summary.Equals((object)differentSummary));
            Assert.IsFalse(summary.Equals(null));
            Assert.IsFalse(summary == differentSummary);
            Assert.IsTrue(summary != differentSummary);
        }

        [Test]
        public void DefaultSummaryHasZeroCount()
        {
            FrameTimeSummary summary = default;
            Assert.That(summary.Count, Is.EqualTo(0));
            Assert.That(summary.MeanSeconds, Is.EqualTo(0d));
            Assert.That(summary.MedianSeconds, Is.EqualTo(0d));
            Assert.That(summary.P99Seconds, Is.EqualTo(0d));
            Assert.That(summary.LongestSeconds, Is.EqualTo(0d));
            FrameBenchmarkReport report = default;
            Assert.That(report.Wall.Count, Is.EqualTo(0));
            Assert.That(report.MainThread.Count, Is.EqualTo(0));
            Assert.That(report.RenderThread.Count, Is.EqualTo(0));
            Assert.That(report.Gpu.Count, Is.EqualTo(0));
            Assert.That(report.RejectedCounterSamples.MainThread, Is.Zero);
            Assert.That(report.RejectedCounterSamples.RenderThread, Is.Zero);
            Assert.That(report.RejectedCounterSamples.Gpu, Is.Zero);
            Assert.IsTrue(report == default(FrameBenchmarkReport));
            Assert.IsFalse(report != default(FrameBenchmarkReport));
        }

        [TestCase(long.MinValue, false, 0d)]
        [TestCase(-1L, false, 0d)]
        [TestCase(0L, false, 0d)]
        [TestCase(1L, true, 1e-9d)]
        [TestCase(16_600_000L, true, 0.0166d)]
        [TestCase(60_000_000_000L, true, 60d)]
        [TestCase(60_000_000_001L, false, 0d)]
        [TestCase(1_798_224_755_706_100_000L, false, 0d)]
        [TestCase(long.MaxValue, false, 0d)]
        public void CounterSecondsAcceptsOnlyPlausibleFrameDurations(
            long nanoseconds,
            bool expectedAccepted,
            double expectedSeconds
        )
        {
            bool accepted = FrameBenchmark.TryGetCounterSeconds(nanoseconds, out double seconds);
            Assert.That(accepted, Is.EqualTo(expectedAccepted));
            Assert.That(seconds, Is.EqualTo(expectedSeconds).Within(1e-12d));
        }

        [Test]
        public void TryStopWithoutStartReturnsFalse()
        {
            using FrameBenchmark benchmark = new FrameBenchmark();
            Assert.IsFalse(benchmark.Running);
            bool stopped = benchmark.TryStop(out FrameBenchmarkReport report);
            Assert.IsFalse(stopped);
            Assert.That(report, Is.EqualTo(default(FrameBenchmarkReport)));
            Assert.That(report.Wall.Count, Is.EqualTo(0));
        }

        [Test]
        public void SampleBeforeStartDoesNotThrowAndDoesNotStart()
        {
            using FrameBenchmark benchmark = new FrameBenchmark();
            Assert.DoesNotThrow(() => benchmark.Sample());
            Assert.IsFalse(benchmark.Running);
            Assert.IsFalse(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(0));
        }

        [Test]
        public void CapacityBelowOneIsClampedToOneFrame()
        {
            using FrameBenchmark benchmark = new FrameBenchmark(0);
            benchmark.Start();
            Assert.IsTrue(benchmark.Running);
            benchmark.Sample();
            benchmark.Sample();
            benchmark.Sample();
            bool stopped = benchmark.TryStop(out FrameBenchmarkReport report);
            Assert.IsTrue(stopped);
            Assert.IsFalse(benchmark.Running);
            Assert.That(report.Wall.Count, Is.EqualTo(1));
        }

        [Test]
        public void TrySampleReturnsDefaultWhenNotRunning()
        {
            using FrameBenchmark benchmark = new FrameBenchmark();
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample beforeStart));
            Assert.IsTrue(beforeStart == default(FrameBenchmarkSample));
            benchmark.Start();
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample _));
            benchmark.Dispose();
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample disposed));
            Assert.IsTrue(disposed == default(FrameBenchmarkSample));
        }

        [Test]
        public void TrySampleReturnsContiguousIntervalsPastCapacity()
        {
            using FrameBenchmark benchmark = new FrameBenchmark(2);
            long beforeStart = Stopwatch.GetTimestamp();
            benchmark.Start();
            long previousEnd = Stopwatch.GetTimestamp();
            for (int index = 0; index < 9; ++index)
            {
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(sample.Index, Is.EqualTo(index));
                if (index == 0)
                {
                    Assert.That(sample.StartTimestamp, Is.InRange(beforeStart, previousEnd));
                }
                else
                {
                    Assert.That(sample.StartTimestamp, Is.EqualTo(previousEnd));
                }
                previousEnd = sample.EndTimestamp;
                Assert.That(previousEnd, Is.GreaterThanOrEqualTo(sample.StartTimestamp));
                Assert.That(
                    sample.Seconds,
                    Is.EqualTo(StopwatchTimestamp.ToSeconds(previousEnd - sample.StartTimestamp))
                );
                Assert.That(sample.CounterIndex.HasValue, Is.EqualTo(4 <= index));
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(2));
        }

        [Test]
        public void CollectionDeltaMatchesTheRuntimeCounter()
        {
            using FrameBenchmark benchmark = new FrameBenchmark(1);
            benchmark.Start();
            int beforeFirst = GenerationZeroCount();
            bool readFirst = benchmark.TrySample(out FrameBenchmarkSample first);
            int afterFirst = GenerationZeroCount();
            byte[] retained = new byte[4096];
            int beforeSecond = GenerationZeroCount(collect: true);
            GC.KeepAlive(retained);
            if (beforeSecond <= afterFirst)
            {
                Assert.Ignore("GC.Collect(0) did not advance GC.CollectionCount(0).");
            }
            bool readSecond = benchmark.TrySample(out FrameBenchmarkSample second);
            int afterSecond = GenerationZeroCount();
            Assert.IsTrue(readFirst);
            Assert.IsTrue(readSecond);
            // Other threads can collect between the control and each sample.
            Assert.That(
                second.GarbageCollections,
                Is.InRange(beforeSecond - afterFirst, afterSecond - beforeFirst)
            );
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(
                report.GarbageCollections,
                Is.EqualTo(first.GarbageCollections + second.GarbageCollections)
            );
        }

        [UnityTest]
        public IEnumerator FreshReportMatchesTheStreamOnEveryAvailableCounter()
        {
            const int intervals = 20;
            using FrameBenchmark benchmark = new FrameBenchmark(
                intervals,
                FrameCounterPolicy.FreshOnly
            );
            List<double> mainThread = new(intervals);
            List<double> renderThread = new(intervals);
            List<double> gpu = new(intervals);
            int collections = 0;
            benchmark.Start();
            for (int index = 0; index < intervals; ++index)
            {
                yield return null;
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                if (sample.MainThreadSeconds.HasValue)
                {
                    mainThread.Add(sample.MainThreadSeconds.Value);
                }
                if (sample.RenderThreadSeconds.HasValue)
                {
                    renderThread.Add(sample.RenderThreadSeconds.Value);
                }
                if (sample.GpuSeconds.HasValue)
                {
                    gpu.Add(sample.GpuSeconds.Value);
                }
                collections += sample.GarbageCollections;
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(intervals - 1));
            Assert.That(report.GarbageCollections, Is.EqualTo(collections));
            AssertSeries(mainThread, report.MainThread);
            AssertSeries(renderThread, report.RenderThread);
            AssertSeries(gpu, report.Gpu);
        }

        [UnityTest]
        public IEnumerator TrySampleDoesNotAllocate()
        {
            using FrameBenchmark benchmark = new FrameBenchmark(4);
            int mainThreadValues = 0;
            benchmark.Start();
            for (int index = 0; index < 12; ++index)
            {
                yield return null;
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                if (sample.MainThreadSeconds.HasValue)
                {
                    ++mainThreadValues;
                }
            }
            TestContext.WriteLine($"Main thread values read before measuring: {mainThreadValues}.");
            GCAssert.DoesNotAllocate(() => benchmark.TrySample(out FrameBenchmarkSample _));
        }

        [UnityTest]
        public IEnumerator DelayedMainThreadTimeJoinsTheSlowFrame()
        {
            const int intervals = 20;
            const int slowIndex = 8;
            const double sleepSeconds = 0.5d;
            const double slowSeconds = 0.4d;
            const double shortSeconds = 0.1d;
            double[] wall = new double[intervals];
            double?[] mainThread = new double?[intervals];
            using FrameBenchmark benchmark = new FrameBenchmark(1);
            benchmark.Start();
            for (int index = 0; index < intervals; ++index)
            {
                yield return null;
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                wall[index] = sample.Seconds;
                if (sample.CounterIndex.HasValue)
                {
                    mainThread[sample.CounterIndex.Value] = sample.MainThreadSeconds;
                }
                if (index + 1 == slowIndex)
                {
                    // Sleeping after the call keeps the time in this Unity frame and in the interval that starts here.
                    Thread.Sleep(TimeSpan.FromSeconds(sleepSeconds));
                }
            }
            for (int index = 0; index < intervals; ++index)
            {
                string joined = mainThread[index]?.ToString("F4") ?? "none";
                TestContext.WriteLine(
                    $"Interval {index}: wall {wall[index]:F4}, main thread {joined}"
                );
            }
            if (slowSeconds <= wall[slowIndex] && slowSeconds <= mainThread[slowIndex])
            {
                yield break;
            }
            // Setup before Start counts only in the main thread time of interval 0, so that one proves nothing.
            for (int index = 1; index < intervals; ++index)
            {
                // A frame also holds the work before its call, which is in the previous interval.
                double longestFrame = wall[index - 1] + wall[index];
                if (index - 1 == slowIndex)
                {
                    longestFrame -= sleepSeconds;
                }
                bool wrongInterval =
                    slowSeconds <= mainThread[index]
                    && wall[index] < shortSeconds
                    && longestFrame < mainThread[index];
                Assert.IsFalse(
                    wrongInterval,
                    $"Interval {index} took {wall[index]}s but has a main thread time of {mainThread[index]}s, which belongs to interval {slowIndex}."
                );
            }
            Assert.Ignore(
                $"Unity gave no usable main thread time for interval {slowIndex}: wall {wall[slowIndex]}s, main thread {mainThread[slowIndex]?.ToString("F4") ?? "none"}. No other interval proves a wrong offset."
            );
        }

        [UnityTest]
        public IEnumerator SamplerRecordsWallAndCounterSeries()
        {
            FrameBenchmark benchmark = new FrameBenchmark(128);
            try
            {
                benchmark.Start();
                for (int iteration = 0; iteration < 30; ++iteration)
                {
                    yield return null;
                    benchmark.Sample();
                }
                bool stopped = benchmark.TryStop(out FrameBenchmarkReport report);
                Assert.IsTrue(stopped);
                Assert.That(report.Wall.Count, Is.EqualTo(29));
                Assert.That(report.Wall.MeanSeconds, Is.GreaterThan(0d));
                Assert.That(
                    report.Wall.LongestSeconds,
                    Is.GreaterThanOrEqualTo(report.Wall.MedianSeconds)
                );
                Assert.That(report.MainThread.Count, Is.LessThanOrEqualTo(26));
                if (0 < report.MainThread.Count)
                {
                    Assert.That(report.MainThread.LongestSeconds, Is.GreaterThanOrEqualTo(0d));
                    Assert.That(report.MainThread.MeanSeconds, Is.GreaterThanOrEqualTo(0d));
                }
            }
            finally
            {
                benchmark.Dispose();
            }
        }
    }
}
