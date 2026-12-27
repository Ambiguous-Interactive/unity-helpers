// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using NUnit.Framework;
    using Unity.Profiling;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using CollectionCounter = WallstopStudios.UnityHelpers.Core.Helper.GC;

    [TestFixture]
    [NonParallelizable]
    public sealed class FrameBenchmarkSampleTests
    {
        private const string MainThread = "CPU Main Thread Frame Time";
        private const string RenderThread = "CPU Render Thread Frame Time";
        private const string Gpu = "GPU Frame Time";
        private const long TicksPerMillisecond = Stopwatch.Frequency / 1000;
        private const long TimestampNanoseconds = 1_798_224_755_706_100_000L;
        private const double Tolerance = 1e-12;

        private static readonly long[] IssueFrames = { 130, 12, 8, 12, 16, 32, 8, 14, 200 };

        private int _liveBefore;

        private static void EndFrame(long wallMilliseconds, long counterMilliseconds)
        {
            Stopwatch.Now += wallMilliseconds * TicksPerMillisecond;
            ProfilerRecorder.Collect(MainThread, counterMilliseconds * 1000000);
        }

        private static (FrameBenchmarkSample sample, FrameBenchmarkReport report) ReadGpuWindow(
            long middleNanoseconds
        )
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            for (int index = 0; index <= FrameBenchmark.CounterDelayFrames; ++index)
            {
                EndFrame(16, 5);
                ProfilerRecorder.Collect(Gpu, 32_000);
                benchmark.Sample();
            }
            EndFrame(16, 5);
            ProfilerRecorder.Collect(Gpu, middleNanoseconds);
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample middle));
            EndFrame(16, 5);
            ProfilerRecorder.Collect(Gpu, 42_000);
            benchmark.Sample();
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            return (middle, report);
        }

        private static List<FrameBenchmarkSample> ReadIssueFrames(FrameBenchmark benchmark)
        {
            List<FrameBenchmarkSample> samples = new();
            foreach (long frame in IssueFrames)
            {
                EndFrame(frame, samples.Count + 1);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                samples.Add(sample);
            }
            return samples;
        }

        private static void AssertSamplingDoesNotAllocate(FrameBenchmark benchmark)
        {
            benchmark.Start();
            long total = 0;
            Action body = () =>
            {
                for (int index = 0; index < 100; ++index)
                {
                    EndFrame(16, 1);
                    ProfilerRecorder.Collect(Gpu, TimestampNanoseconds);
                    if (benchmark.TrySample(out FrameBenchmarkSample sample))
                    {
                        total += sample.Index;
                    }
                }
            };
            Assert.That(ThreadAllocationCounter.MinimumAllocatedBytes(body), Is.Zero);
            Assert.That(total, Is.GreaterThan(400));
        }

        [SetUp]
        public void SetUp()
        {
            CollectionCounter.Reset();
            Stopwatch.Now = 5000000;
            _liveBefore = ProfilerRecorder.LiveCount;
        }

        [TearDown]
        public void TearDown()
        {
            CollectionCounter.Reset();
            ProfilerRecorder.AbsentCounters.Clear();
            Assert.That(ProfilerRecorder.LiveCount, Is.EqualTo(_liveBefore), "A recorder leaked.");
        }

        // The numbers are what version 3.8.0 returned for these frames, as listed in issue #1629.
        [TestCase(9, false, 8, 5, 7d, 200d)]
        [TestCase(9, true, 9, 6, 6.5d, 200d)]
        [TestCase(4, false, 4, 4, 6.5d, 16d)]
        [TestCase(4, true, 4, 4, 5.5d, 130d)]
        public void SampleKeepsTheReleasedNumbers(
            int capacity,
            bool sampleAtStart,
            int wallCount,
            int mainThreadCount,
            double mainThreadMean,
            double longestWall
        )
        {
            using FrameBenchmark benchmark = new(capacity);
            benchmark.Start();
            if (sampleAtStart)
            {
                benchmark.Sample();
            }
            for (int index = 0; index < IssueFrames.Length; ++index)
            {
                EndFrame(IssueFrames[index], index + 1);
                benchmark.Sample();
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(wallCount));
            Assert.That(
                report.Wall.LongestSeconds,
                Is.EqualTo(longestWall / 1000d).Within(Tolerance)
            );
            Assert.That(report.MainThread.Count, Is.EqualTo(mainThreadCount));
            Assert.That(
                report.MainThread.MeanSeconds,
                Is.EqualTo(mainThreadMean / 1000d).Within(Tolerance)
            );
        }

        [TestCase(null, false, 4, 8.75d)]
        [TestCase(FrameCounterPolicy.Latest, false, 4, 8.75d)]
        [TestCase((FrameCounterPolicy)99, false, 4, 8.75d)]
        [TestCase(FrameCounterPolicy.FreshOnly, false, 2, 12.5d)]
        [TestCase(FrameCounterPolicy.FreshOnly, true, 3, 10d)]
        public void CounterPolicyOnlyChangesReportRetention(
            FrameCounterPolicy? policy,
            bool repeatFive,
            int expectedCount,
            double expectedMean
        )
        {
            using FrameBenchmark benchmark = policy.HasValue
                ? new FrameBenchmark(16, policy.Value)
                : new FrameBenchmark(16);
            int?[] readings = { 1, 2, 3, 4, 5, null, repeatFive ? 5 : null, 20 };
            for (int mix = 0; mix < 3; ++mix)
            {
                benchmark.Start();
                for (int index = 0; index < readings.Length; ++index)
                {
                    int? value = readings[index];
                    Stopwatch.Now += 10 * TicksPerMillisecond;
                    if (value.HasValue)
                    {
                        ProfilerRecorder.Collect(MainThread, value.Value * 1_000_000L);
                    }
                    if (mix == 1 || (mix == 2 && index % 2 == 0))
                    {
                        benchmark.Sample();
                        continue;
                    }
                    Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                    double? expected = index < 4 ? null : value / 1000d;
                    Assert.That(sample.MainThreadSeconds, Is.EqualTo(expected));
                    Assert.That(sample.GarbageCollections, Is.Zero);
                }
                Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
                Assert.That(report.Wall.Count, Is.EqualTo(7));
                Assert.That(report.MainThread.Count, Is.EqualTo(expectedCount));
                Assert.That(
                    report.MainThread.MeanSeconds,
                    Is.EqualTo(expectedMean / 1000d).Within(Tolerance)
                );
                Assert.That(report.GarbageCollections, Is.Zero);
            }
        }

        [TestCase(1)]
        [TestCase(16)]
        public void FreshCountersWrapAndFillIndependently(int capacity)
        {
            using FrameBenchmark benchmark = new(capacity, FrameCounterPolicy.FreshOnly);
            benchmark.Start();
            benchmark.Sample();
            for (int index = 0; index < FrameBenchmark.CounterDelayFrames; ++index)
            {
                EndFrame(10, 1);
                ProfilerRecorder.Collect(RenderThread, 1_000_000);
                ProfilerRecorder.Collect(Gpu, 1_000_000);
                benchmark.Sample();
            }
            for (int frame = 1; frame <= 48; ++frame)
            {
                Stopwatch.Now += 10 * TicksPerMillisecond;
                bool reject = frame == 24;
                if (frame % 2 == 0)
                {
                    ProfilerRecorder.Collect(MainThread, reject ? TimestampNanoseconds : 5_000_000);
                }
                if (frame % 3 == 0)
                {
                    ProfilerRecorder.Collect(
                        RenderThread,
                        reject ? TimestampNanoseconds : 7_000_000
                    );
                }
                if (frame % 4 == 0)
                {
                    ProfilerRecorder.Collect(Gpu, reject ? TimestampNanoseconds : 11_000_000);
                }
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                double? main = !reject && frame % 2 == 0 ? 0.005d : null;
                double? render = !reject && frame % 3 == 0 ? 0.007d : null;
                double? gpu = !reject && frame % 4 == 0 ? 0.011d : null;
                Assert.That(sample.MainThreadSeconds, Is.EqualTo(main));
                Assert.That(sample.RenderThreadSeconds, Is.EqualTo(render));
                Assert.That(sample.GpuSeconds, Is.EqualTo(gpu));
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(capacity));
            Assert.That(report.MainThread.Count, Is.EqualTo(capacity));
            Assert.That(report.RenderThread.Count, Is.EqualTo(Math.Min(capacity, 15)));
            Assert.That(report.Gpu.Count, Is.EqualTo(Math.Min(capacity, 11)));
            Assert.That(report.MainThread.MeanSeconds, Is.EqualTo(0.005d).Within(Tolerance));
            Assert.That(report.RenderThread.MeanSeconds, Is.EqualTo(0.007d).Within(Tolerance));
            Assert.That(report.Gpu.MeanSeconds, Is.EqualTo(0.011d).Within(Tolerance));
            Assert.That(report.RejectedCounterSamples, Is.EqualTo((1L, 1L, 1L)));
        }

        [Test]
        public void FreshReportDiscardsThePriorWindowAndWaitsForNewReadings()
        {
            using FrameBenchmark benchmark = new(1, FrameCounterPolicy.FreshOnly);
            benchmark.Start();
            ReadIssueFrames(benchmark);
            ProfilerRecorder.AbsentCounters.Add(Gpu);
            benchmark.Start();
            for (int frame = 0; frame < 10; ++frame)
            {
                Stopwatch.Now += TicksPerMillisecond;
                if (frame < FrameBenchmark.CounterDelayFrames)
                {
                    ProfilerRecorder.Collect(MainThread, 5_000_000);
                }
                benchmark.Sample();
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(1));
            Assert.That(report.MainThread.Count, Is.Zero);
            Assert.That(report.RenderThread.Count, Is.Zero);
            Assert.That(report.Gpu.Count, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CollectionDeltasIncludeTheFirstIntervalAndContinuePastCapacity(bool mixed)
        {
            using FrameBenchmark benchmark = new(1, FrameCounterPolicy.FreshOnly);
            Assert.IsFalse(benchmark.TrySample(out _));
            Assert.IsFalse(benchmark.TryStop(out _));
            Assert.That(CollectionCounter.Reads, Is.Zero);
            CollectionCounter.Count = 9;
            benchmark.Start();
            int[] deltas = { 2, 1, 0, 3, 1, 0 };
            int total = 0;
            for (int index = 0; index < deltas.Length; ++index)
            {
                int delta = deltas[index];
                total += delta;
                CollectionCounter.Count += delta;
                EndFrame(10, 1);
                if (mixed && index % 2 == 0)
                {
                    benchmark.Sample();
                }
                else
                {
                    Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                    Assert.That(sample.GarbageCollections, Is.EqualTo(delta));
                }
            }
            ++CollectionCounter.Count;
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(1));
            Assert.That(report.GarbageCollections, Is.EqualTo(total));
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample stopped));
            Assert.That(stopped.GarbageCollections, Is.Zero);
            Assert.That(CollectionCounter.Reads, Is.EqualTo(1 + deltas.Length));
        }

        [Test]
        public void StartResetsTheCollectionBaselineAndTotal()
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            CollectionCounter.Count = 14;
            benchmark.Sample();
            CollectionCounter.Count = 20;
            benchmark.Start();
            CollectionCounter.Count = 23;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample first));
            Assert.That(first.GarbageCollections, Is.EqualTo(3));
            Assert.IsFalse(benchmark.TryStop(out FrameBenchmarkReport shortWindow));
            Assert.That(shortWindow.GarbageCollections, Is.EqualTo(3));
            CollectionCounter.Count = 37;
            benchmark.Start();
            benchmark.Sample();
            benchmark.Sample();
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport next));
            Assert.That(next.GarbageCollections, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UnsupportedCollectionCounterIsTriedOncePerWindow(bool missing)
        {
            using FrameBenchmark benchmark = new(1);
            CollectionCounter.Failure = missing
                ? new NotImplementedException()
                : new PlatformNotSupportedException();
            benchmark.Start();
            benchmark.Sample();
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
            Assert.That(sample.GarbageCollections, Is.Zero);
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.GarbageCollections, Is.Zero);
            Assert.That(CollectionCounter.Reads, Is.EqualTo(1));
            CollectionCounter.Failure = null;
            benchmark.Start();
            ++CollectionCounter.Count;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample available));
            Assert.That(available.GarbageCollections, Is.EqualTo(1));
        }

        [Test]
        public void FailedBaselineReleasesTheRecordersBeforeRetry()
        {
            using FrameBenchmark benchmark = new(1);
            benchmark.Start();
            InvalidOperationException failure = new();
            CollectionCounter.Failure = failure;
            Assert.That(
                Assert.Throws<InvalidOperationException>(benchmark.Start),
                Is.SameAs(failure)
            );
            Assert.IsFalse(benchmark.Running);
            Assert.That(ProfilerRecorder.LiveCount, Is.EqualTo(_liveBefore));
            CollectionCounter.Failure = null;
            benchmark.Start();
            Assert.That(ProfilerRecorder.LiveCount, Is.EqualTo(_liveBefore + 3));
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample first));
            Assert.That(first.Index, Is.Zero);
        }

        [Test]
        public void AFailedCounterReadKeepsThePreviousIntervalBoundary()
        {
            using FrameBenchmark benchmark = new(1);
            benchmark.Start();
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample first));
            EndFrame(3, 1);
            CollectionCounter.Failure = new InvalidOperationException();
            Assert.Throws<InvalidOperationException>(benchmark.Sample);
            CollectionCounter.Failure = null;
            EndFrame(7, 1);
            ++CollectionCounter.Count;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample next));
            Assert.That(next.Index, Is.EqualTo(1));
            Assert.That(next.StartTimestamp, Is.EqualTo(first.EndTimestamp));
            Assert.That(next.Seconds, Is.EqualTo(0.010d).Within(Tolerance));
            Assert.That(next.GarbageCollections, Is.EqualTo(1));
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.Wall.Count, Is.EqualTo(1));
            Assert.That(report.Wall.MeanSeconds, Is.EqualTo(next.Seconds));
        }

        [Test]
        public void LosingTheCounterKeepsPastCollectionsAndFrameTimes()
        {
            using FrameBenchmark benchmark = new(4, FrameCounterPolicy.FreshOnly);
            benchmark.Start();
            CollectionCounter.Count = 2;
            benchmark.Sample();
            CollectionCounter.Failure = new NotSupportedException();
            EndFrame(3, 1);
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample missing));
            Assert.That(missing.GarbageCollections, Is.Zero);
            CollectionCounter.Failure = null;
            CollectionCounter.Count = 8;
            EndFrame(7, 1);
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample later));
            Assert.That(later.GarbageCollections, Is.Zero);
            Assert.That(CollectionCounter.Reads, Is.EqualTo(3));
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.GarbageCollections, Is.EqualTo(2));
            Assert.That(report.Wall.Count, Is.EqualTo(2));
            Assert.That(report.Wall.MeanSeconds, Is.EqualTo(0.005d).Within(Tolerance));
        }

        [Test]
        public void ACounterResetUsesTheNextBaselineAndAnUnavailableReadingEndsCounting()
        {
            using FrameBenchmark benchmark = new(1);
            CollectionCounter.Count = 100;
            benchmark.Start();
            CollectionCounter.Count = 5;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample reset));
            Assert.That(reset.GarbageCollections, Is.Zero);
            CollectionCounter.Count = 8;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample next));
            Assert.That(next.GarbageCollections, Is.EqualTo(3));
            CollectionCounter.Count = -1;
            benchmark.Sample();
            CollectionCounter.Count = 11;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample unavailable));
            Assert.That(unavailable.GarbageCollections, Is.Zero);
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.GarbageCollections, Is.EqualTo(3));
        }

        [Test]
        public void ACollectionCounterResetCannotMakeTheTotalOverflow()
        {
            using FrameBenchmark benchmark = new(1);
            benchmark.Start();
            CollectionCounter.Count = int.MaxValue;
            benchmark.Sample();
            CollectionCounter.Count = 0;
            benchmark.Sample();
            CollectionCounter.Count = 1;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
            Assert.That(sample.GarbageCollections, Is.EqualTo(1));
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.GarbageCollections, Is.EqualTo(int.MaxValue));
        }

        [Test]
        public void CollectionCountsParticipateInSampleAndReportEqualityAndHashing()
        {
            FrameBenchmarkSample sample = new(4, 10, 20, null, null, null);
            FrameBenchmarkSample changedSample = new(4, 10, 20, null, null, null, 1);
            Assert.That(sample.GarbageCollections, Is.Zero);
            Assert.IsTrue(sample != changedSample);
            Assert.IsFalse(sample.Equals((object)changedSample));
            Assert.That(sample.GetHashCode(), Is.Not.EqualTo(changedSample.GetHashCode()));
            FrameBenchmarkReport report = new(default, default, default, default, default);
            FrameBenchmarkReport changedReport = new(
                default,
                default,
                default,
                default,
                default,
                1
            );
            Assert.That(report.GarbageCollections, Is.Zero);
            Assert.IsTrue(report != changedReport);
            Assert.IsFalse(report.Equals((object)changedReport));
            Assert.That(report.GetHashCode(), Is.Not.EqualTo(changedReport.GetHashCode()));
        }

        [TestCase(1)]
        [TestCase(4)]
        [TestCase(9)]
        public void TrySampleReturnsEveryIntervalAndJoinsTheDelayedCounters(int capacity)
        {
            using FrameBenchmark benchmark = new(capacity);
            benchmark.Start();
            long expectedStart = Stopwatch.Now;
            List<FrameBenchmarkSample> samples = ReadIssueFrames(benchmark);
            for (int index = 0; index < IssueFrames.Length; ++index)
            {
                FrameBenchmarkSample sample = samples[index];
                Assert.That(sample.Index, Is.EqualTo(index));
                Assert.That(sample.StartTimestamp, Is.EqualTo(expectedStart));
                expectedStart += IssueFrames[index] * TicksPerMillisecond;
                Assert.That(sample.EndTimestamp, Is.EqualTo(expectedStart));
                Assert.That(
                    sample.Seconds,
                    Is.EqualTo(IssueFrames[index] / 1000d).Within(Tolerance)
                );
            }
            long?[] noCounters = { null, null, null, null };
            Assert.That(
                samples.Select(sample => sample.CounterIndex),
                Is.EqualTo(noCounters.Concat(new long?[] { 0, 1, 2, 3, 4 }))
            );
            Assert.That(
                samples.Select(sample => sample.MainThreadSeconds),
                Is.EqualTo(
                    new double?[] { null, null, null, null, 0.005d, 0.006d, 0.007d, 0.008d, 0.009d }
                )
            );
            Assert.That(
                samples
                    .OrderByDescending(sample => sample.Seconds)
                    .Take(2)
                    .Select(sample => sample.Index),
                Is.EqualTo(new long[] { 8, 0 })
            );
        }

        [Test]
        public void TimestampDoesNotChangeGpuStatistics()
        {
            FrameBenchmarkReport clean = ReadGpuWindow(0).report;
            FrameBenchmarkReport report = ReadGpuWindow(TimestampNanoseconds).report;
            Assert.That(clean.Gpu.Count, Is.EqualTo(2));
            Assert.That(report.Gpu.LongestSeconds, Is.EqualTo(clean.Gpu.LongestSeconds));
            Assert.That(report.Gpu.MeanSeconds, Is.EqualTo(clean.Gpu.MeanSeconds));
            Assert.That(report.Gpu, Is.EqualTo(clean.Gpu));
            Assert.That(report.MainThread, Is.EqualTo(clean.MainThread));
            Assert.That(report.Wall, Is.EqualTo(clean.Wall));
            Assert.That(report.RejectedCounterSamples.Gpu, Is.EqualTo(1));
            Assert.That(report.RejectedCounterSamples.MainThread, Is.Zero);
            Assert.That(report.RejectedCounterSamples.RenderThread, Is.Zero);
            Assert.That(clean.RejectedCounterSamples, Is.EqualTo((0L, 0L, 0L)));
            Assert.IsTrue(clean != report);
            Assert.IsFalse(clean.Equals((object)report));
            FrameBenchmarkReport same = ReadGpuWindow(long.MaxValue).report;
            Assert.IsTrue(report == same);
            Assert.That(report.GetHashCode(), Is.EqualTo(same.GetHashCode()));
        }

        [Test]
        public void TrySampleOmitsOnlyTheBrokenCounter()
        {
            FrameBenchmarkSample sample = ReadGpuWindow(TimestampNanoseconds).sample;
            Assert.That(sample.GpuSeconds, Is.Null);
            Assert.That(sample.MainThreadSeconds, Is.EqualTo(0.005d));
            Assert.That(sample.CounterIndex, Is.EqualTo(1));
        }

        [TestCase(long.MinValue, false, 0)]
        [TestCase(-1L, false, 0)]
        [TestCase(0L, false, 0)]
        [TestCase(1L, true, 0)]
        [TestCase(16_600_000L, true, 0)]
        [TestCase(60_000_000_000L, true, 0)]
        [TestCase(60_000_000_001L, false, 1)]
        [TestCase(TimestampNanoseconds, false, 1)]
        [TestCase(long.MaxValue, false, 1)]
        public void CounterLimitsApplyToTheSampleAndTheReport(
            long nanoseconds,
            bool accepted,
            int rejected
        )
        {
            (FrameBenchmarkSample sample, FrameBenchmarkReport report) = ReadGpuWindow(nanoseconds);
            double? expected = accepted ? nanoseconds / 1e9d : null;
            Assert.That(sample.GpuSeconds, Is.EqualTo(expected));
            Assert.That(report.Gpu.Count, Is.EqualTo(accepted ? 3 : 2));
            Assert.That(report.RejectedCounterSamples.Gpu, Is.EqualTo(rejected));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public void RejectionsExcludeReadingsFromBeforeStart(int inWindow)
        {
            using FrameBenchmark benchmark = new(1);
            benchmark.Start();
            benchmark.Sample();
            for (int frame = 0; frame < FrameBenchmark.CounterDelayFrames + inWindow; ++frame)
            {
                Stopwatch.Now += TicksPerMillisecond;
                ProfilerRecorder.Collect(MainThread, TimestampNanoseconds);
                ProfilerRecorder.Collect(RenderThread, TimestampNanoseconds);
                ProfilerRecorder.Collect(Gpu, TimestampNanoseconds);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(sample.MainThreadSeconds, Is.Null);
                Assert.That(sample.RenderThreadSeconds, Is.Null);
                Assert.That(sample.GpuSeconds, Is.Null);
            }
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.RejectedCounterSamples.MainThread, Is.EqualTo(inWindow));
            Assert.That(report.RejectedCounterSamples.RenderThread, Is.EqualTo(inWindow));
            Assert.That(report.RejectedCounterSamples.Gpu, Is.EqualTo(inWindow));
        }

        [Test]
        public void EachCounterCountsNewRejectionsEvenPastCapacity()
        {
            using FrameBenchmark benchmark = new(1);
            benchmark.Start();
            for (int index = 0; index < FrameBenchmark.CounterDelayFrames; ++index)
            {
                EndFrame(16, 1);
                ProfilerRecorder.Collect(RenderThread, 1);
                ProfilerRecorder.Collect(Gpu, 1);
                benchmark.Sample();
            }
            for (int index = 0; index < 3; ++index)
            {
                Stopwatch.Now += TicksPerMillisecond;
                ProfilerRecorder.Collect(MainThread, index == 0 ? TimestampNanoseconds : 1);
                ProfilerRecorder.Collect(RenderThread, index < 2 ? TimestampNanoseconds : 1);
                ProfilerRecorder.Collect(Gpu, TimestampNanoseconds);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(sample.MainThreadSeconds.HasValue, Is.EqualTo(0 < index));
                Assert.That(sample.RenderThreadSeconds.HasValue, Is.EqualTo(1 < index));
                Assert.That(sample.GpuSeconds, Is.Null);
                benchmark.Sample();
            }
            ProfilerRecorder.Collect(MainThread, TimestampNanoseconds);
            ProfilerRecorder.Collect(RenderThread, TimestampNanoseconds);
            ProfilerRecorder.Collect(Gpu, TimestampNanoseconds);
            benchmark.Sample();
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport report));
            Assert.That(report.MainThread.LongestSeconds, Is.EqualTo(1e-9d));
            Assert.That(report.RenderThread.LongestSeconds, Is.EqualTo(1e-9d));
            Assert.That(report.Gpu.Count, Is.Zero);
            Assert.That(report.RejectedCounterSamples, Is.EqualTo((2L, 3L, 4L)));
            benchmark.Start();
            benchmark.Sample();
            benchmark.Sample();
            Assert.IsTrue(benchmark.TryStop(out FrameBenchmarkReport restarted));
            Assert.That(restarted.RejectedCounterSamples, Is.EqualTo((0L, 0L, 0L)));
        }

        [Test]
        public void EveryCounterKeepsItsOwnValue()
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            FrameBenchmarkSample sample = default;
            for (int index = 0; index < 5; ++index)
            {
                EndFrame(16, 5);
                ProfilerRecorder.Collect(RenderThread, 6000000);
                ProfilerRecorder.Collect(Gpu, 7000000);
                Assert.IsTrue(benchmark.TrySample(out sample));
            }
            Assert.That(sample.MainThreadSeconds, Is.EqualTo(0.005d));
            Assert.That(sample.RenderThreadSeconds, Is.EqualTo(0.006d));
            Assert.That(sample.GpuSeconds, Is.EqualTo(0.007d));
        }

        [Test]
        public void CallsBuildTheSameReportInAnyMix([Values(1, 4, 5, 64)] int capacity)
        {
            FrameBenchmarkReport[] reports = new FrameBenchmarkReport[3];
            for (int mix = 0; mix < reports.Length; ++mix)
            {
                using FrameBenchmark benchmark = new(capacity);
                benchmark.Start();
                for (int index = 0; index < 23; ++index)
                {
                    EndFrame(index * 37 % 11, index * 53 % 17);
                    if (mix == 0 || (mix == 2 && index % 3 != 0))
                    {
                        benchmark.Sample();
                        continue;
                    }
                    Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                    Assert.That(sample.Index, Is.EqualTo(index));
                }
                Assert.IsTrue(benchmark.TryStop(out reports[mix]));
            }
            Assert.That(reports[1], Is.EqualTo(reports[0]));
            Assert.That(reports[2], Is.EqualTo(reports[0]));
        }

        [Test]
        public void SampleEndsTheIntervalThatTrySampleContinuesFrom()
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            for (int index = 0; index < 5; ++index)
            {
                EndFrame(16, index + 1);
                benchmark.Sample();
            }
            long sampled = Stopwatch.Now;
            Stopwatch.Now += TicksPerMillisecond;
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sameFrame));
            Assert.That(sameFrame.Index, Is.EqualTo(5));
            Assert.That(sameFrame.StartTimestamp, Is.EqualTo(sampled));
            Assert.That(sameFrame.MainThreadSeconds, Is.Null, "Sample already read this value.");
            EndFrame(16, 6);
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample nextFrame));
            Assert.That(nextFrame.MainThreadSeconds, Is.EqualTo(0.006d));
        }

        [Test]
        public void EachCollectedValueIsReportedOnce([Range(1, 20)] int capacity)
        {
            using FrameBenchmark benchmark = new(capacity);
            benchmark.Start();
            for (int index = 0; index < 100; ++index)
            {
                EndFrame(16, index + 1);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(
                    sample.MainThreadSeconds,
                    Is.EqualTo(index < 4 ? (double?)null : (index + 1) / 1000d)
                );
            }
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample repeated));
            Assert.That(repeated.Index, Is.EqualTo(100));
            Assert.That(repeated.Seconds, Is.Zero);
            Assert.That(repeated.MainThreadSeconds, Is.Null);
            EndFrame(16, 100);
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample equalValue));
            Assert.That(equalValue.MainThreadSeconds, Is.EqualTo(0.1d));
        }

        [Test]
        public void CallInTheStartFrameReportsNoValueFromBeforeTheWindow()
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample startFrame));
            Assert.That(startFrame.Seconds, Is.Zero);
            List<FrameBenchmarkSample> samples = ReadIssueFrames(benchmark);
            Assert.That(samples[3].Index, Is.EqualTo(4));
            Assert.That(samples[3].MainThreadSeconds, Is.Null, "The value predates Start.");
            Assert.That(samples[4].CounterIndex, Is.EqualTo(1));
            Assert.That(samples[4].MainThreadSeconds, Is.EqualTo(0.005d));
        }

        // Sixteen collected values fill the smallest recorder, so its position is back at zero.
        [TestCase(5)]
        [TestCase(16)]
        public void FirstCounterOfEachWindowIsNew(int collectedFrames)
        {
            using FrameBenchmark benchmark = new(1);
            for (int window = 0; window < 2; ++window)
            {
                benchmark.Start();
                for (int frame = 5; frame < collectedFrames; ++frame)
                {
                    EndFrame(16, 1);
                }
                FrameBenchmarkSample sample = default;
                for (int index = 0; index < 5; ++index)
                {
                    EndFrame(16, index + 1);
                    Assert.IsTrue(benchmark.TrySample(out sample));
                }
                Assert.That(sample.MainThreadSeconds, Is.EqualTo(0.005d));
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RestartBeginsANewWindow(bool stopFirst)
        {
            using FrameBenchmark benchmark = new(4);
            benchmark.Start();
            ReadIssueFrames(benchmark);
            if (stopFirst)
            {
                Assert.IsTrue(benchmark.TryStop(out _));
            }
            Stopwatch.Now += TicksPerMillisecond;
            benchmark.Start();
            Assert.That(ProfilerRecorder.LiveCount, Is.EqualTo(_liveBefore + 3));
            long started = Stopwatch.Now;
            List<FrameBenchmarkSample> samples = ReadIssueFrames(benchmark);
            Assert.That(samples[0].Index, Is.Zero);
            Assert.That(samples[0].StartTimestamp, Is.EqualTo(started));
            Assert.That(
                samples.Take(4).Select(sample => sample.MainThreadSeconds),
                Is.All.Null,
                "A value from before the restart was reported."
            );
            Assert.That(samples[4].CounterIndex, Is.Zero);
            Assert.That(samples[4].MainThreadSeconds, Is.EqualTo(0.005d));
        }

        [Test]
        public void NotRunningReturnsFalseAndTheDefaultSample()
        {
            FrameBenchmark benchmark = new();
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample beforeStart));
            Assert.That(beforeStart, Is.EqualTo(default(FrameBenchmarkSample)));
            benchmark.Start();
            Assert.IsTrue(benchmark.TrySample(out _));
            benchmark.TryStop(out _);
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample stopped));
            Assert.That(stopped, Is.EqualTo(default(FrameBenchmarkSample)));
            benchmark.Start();
            benchmark.Dispose();
            Assert.IsFalse(benchmark.TrySample(out FrameBenchmarkSample disposed));
            Assert.That(disposed, Is.EqualTo(default(FrameBenchmarkSample)));
            Assert.That(disposed.CounterIndex, Is.Null);
        }

        [TestCase(1, false)]
        [TestCase(2, true)]
        [TestCase(4, true)]
        public void WindowShorterThanTheDelayHasNoCounters(int frames, bool reported)
        {
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            for (int index = 0; index < frames; ++index)
            {
                EndFrame(16, 5);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(sample.Seconds, Is.EqualTo(0.016d).Within(Tolerance));
                Assert.That(sample.CounterIndex, Is.Null);
                Assert.That(sample.MainThreadSeconds, Is.Null);
            }
            Assert.That(benchmark.TryStop(out FrameBenchmarkReport report), Is.EqualTo(reported));
            Assert.That(report.Wall.Count, Is.EqualTo(frames - 1));
            Assert.That(report.MainThread.Count, Is.Zero);
        }

        [Test]
        public void AbsentAndEmptyCountersHaveNoValue()
        {
            ProfilerRecorder.AbsentCounters.Add(Gpu);
            using FrameBenchmark benchmark = new();
            benchmark.Start();
            for (int index = 0; index < 9; ++index)
            {
                EndFrame(16, 0);
                Assert.IsTrue(benchmark.TrySample(out FrameBenchmarkSample sample));
                Assert.That(sample.CounterIndex, Is.EqualTo(index < 4 ? (long?)null : index - 4));
                Assert.That(sample.MainThreadSeconds, Is.Null, "A zero counter has no value.");
                Assert.That(sample.RenderThreadSeconds, Is.Null, "Nothing was collected.");
                Assert.That(sample.GpuSeconds, Is.Null, "The counter does not exist.");
            }
        }

        [Test]
        public void SamplesCompareEveryMember()
        {
            using FrameBenchmark benchmark = new();
            HashSet<FrameBenchmarkSample> distinct = new();
            foreach (long milliseconds in new long[] { 5, 6 })
            {
                foreach (string counter in new[] { MainThread, RenderThread, Gpu })
                {
                    Stopwatch.Now = 0;
                    benchmark.Start();
                    FrameBenchmarkSample sample = default;
                    for (int index = 0; index < 5; ++index)
                    {
                        Stopwatch.Now += TicksPerMillisecond;
                        ProfilerRecorder.Collect(counter, milliseconds * 1000000);
                        Assert.IsTrue(benchmark.TrySample(out sample));
                    }
                    FrameBenchmarkSample copy = sample;
                    Assert.IsTrue(sample == copy);
                    Assert.IsFalse(sample != copy);
                    Assert.IsTrue(sample.Equals((object)copy));
                    Assert.IsFalse(sample.Equals(null));
                    Assert.That(copy.GetHashCode(), Is.EqualTo(sample.GetHashCode()));
                    Assert.IsTrue(distinct.Add(sample), "Samples with other values were equal.");
                }
            }
        }

        [Test]
        public void SamplesWithAnyDifferentMemberAreNotEqual()
        {
            FrameBenchmarkSample sample = new(4, 10, 20, 0.1d, 0.2d, 0.3d);
            FrameBenchmarkSample[] others =
            {
                new(5, 10, 20, 0.1d, 0.2d, 0.3d),
                new(4, 11, 20, 0.1d, 0.2d, 0.3d),
                new(4, 10, 21, 0.1d, 0.2d, 0.3d),
                new(4, 10, 20, null, 0.2d, 0.3d),
                new(4, 10, 20, 0.1d, null, 0.3d),
                new(4, 10, 20, 0.1d, 0.2d, null),
            };
            Assert.IsTrue(sample == new FrameBenchmarkSample(4, 10, 20, 0.1d, 0.2d, 0.3d));
            for (int index = 0; index < others.Length; ++index)
            {
                Assert.IsTrue(sample != others[index], $"Member {index}");
                Assert.IsFalse(sample.Equals(others[index]), $"Member {index}");
            }
        }

        [Test]
        public void SamplingDoesNotAllocate()
        {
            using FrameBenchmark benchmark = new(4);
            AssertSamplingDoesNotAllocate(benchmark);
        }

        [Test]
        public void FreshSamplingDoesNotAllocate()
        {
            using FrameBenchmark benchmark = new(4, FrameCounterPolicy.FreshOnly);
            AssertSamplingDoesNotAllocate(benchmark);
        }
    }
}
