// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections;
    using System.Threading;
    using NUnit.Framework;
    using Unity.Profiling;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [Category("Fast")]
    public sealed class UnscaledPeriodicJobTests : CommonTestBase
    {
        private const float Interval = 0.05f;
        private const double TimeoutSeconds = 5d;
        private const int MeasuredSteps = 64;
        private const int RecorderCapacity = 4096;
        private const int JitterSamples = 8;

        private float _originalTimeScale;
        private byte[] _retained;
        private ErrorContextLogHandler _errorContexts;

        private static long CountMarkerSamples(ProfilerMarker marker, Action step)
        {
            using ProfilerRecorder recorder = ProfilerRecorder.StartNew(
                marker,
                RecorderCapacity,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread
                    | ProfilerRecorderOptions.WrapAroundWhenCapacityReached
            );
            if (!recorder.Valid)
            {
                Assert.Ignore("This runtime does not expose user profiler markers.");
            }

            for (int index = 0; index < MeasuredSteps; ++index)
            {
                step();
            }

            recorder.Stop();
            long count = 0;
            for (int index = 0; index < recorder.Count; ++index)
            {
                ProfilerRecorderSample sample = recorder.GetSample(index);
                count += sample.Count;
            }

            return count;
        }

        private static IEnumerator WaitForTicks(
            int additionalTicks,
            params PeriodicTickRecorder[] recorders
        )
        {
            int[] targets = new int[recorders.Length];
            for (int index = 0; index < recorders.Length; ++index)
            {
                targets[index] = recorders[index].Ticks + additionalTicks;
            }

            double deadline = Time.realtimeSinceStartupAsDouble + TimeoutSeconds;
            while (true)
            {
                bool reached = true;
                for (int index = 0; index < recorders.Length; ++index)
                {
                    PeriodicTickRecorder recorder = recorders[index];
                    recorder.ObserveFrame();
                    if (recorder.Ticks < targets[index])
                    {
                        reached = false;
                    }
                }

                if (reached)
                {
                    yield break;
                }

                if (deadline < Time.realtimeSinceStartupAsDouble)
                {
                    string progress = string.Join("; ", (object[])recorders);
                    Assert.Fail($"Expected {additionalTicks} more ticks. {progress}");
                }

                yield return null;
            }
        }

        private static void AssertKeptInterval(params PeriodicTickRecorder[] recorders)
        {
            foreach (PeriodicTickRecorder recorder in recorders)
            {
                Assert.That(recorder.KeptItsInterval, Is.True, recorder.ToString());
            }
        }

        private static PeriodicTickRecorder StartRecorded(
            CoroutineHost host,
            bool useJitter,
            bool waitBefore
        )
        {
            PeriodicTickRecorder recorder = new(Interval, useUnscaledTime: true);
            Coroutine job = host.StartUnscaledPeriodicJob(
                recorder.Tick,
                Interval,
                useJitter,
                waitBefore
            );
            Assert.That(job != null, Is.True);
            return recorder;
        }

        private static void AssertFirstTickWithin(
            PeriodicTickRecorder recorder,
            double startedAt,
            double minimumDelay,
            double maximumDelay
        )
        {
            const double tolerance = 1e-6;
            Assert.That(
                recorder.FirstTickAt - startedAt,
                Is.InRange(minimumDelay - tolerance, maximumDelay + tolerance),
                recorder.ToString()
            );
        }

        [SetUp]
        public override void BaseSetUp()
        {
            _originalTimeScale = Time.timeScale;
            Time.timeScale = 1f;
            base.BaseSetUp();
        }

        [TearDown]
        public override void TearDown()
        {
            Time.timeScale = _originalTimeScale;
            if (_errorContexts != null)
            {
                Debug.unityLogger.logHandler = _errorContexts.Inner;
                _errorContexts = null;
            }

            base.TearDown();
        }

        [Test]
        public void MissingOwnersAndCallbacksAreRefused()
        {
            Assert.Throws<ArgumentNullException>(() =>
                Assert.That(
                    ((MonoBehaviour)null).StartUnscaledPeriodicJob(() => { }, Interval),
                    Is.Null
                )
            );
            CoroutineHost host = CreateHost();
            Assert.Throws<ArgumentNullException>(() =>
                Assert.That(host.StartUnscaledPeriodicJob(null, Interval), Is.Null)
            );
        }

        [UnityTest]
        public IEnumerator UnscaledJobsKeepTheirIntervalWhileTheScaledControlHolds(
            [Values(0f, 0.001f)] float timeScale
        )
        {
            CoroutineHost host = CreateHost();
            PeriodicTickRecorder scaled = new(Interval, useUnscaledTime: false);
            PeriodicTickRecorder startedBefore = new(Interval, useUnscaledTime: true);
            PeriodicTickRecorder startedDuring = new(Interval, useUnscaledTime: true);
            Coroutine scaledJob = host.StartPeriodicJob(scaled.Tick, Interval, waitBefore: true);
            Coroutine beforeJob = host.StartUnscaledPeriodicJob(
                startedBefore.Tick,
                Interval,
                waitBefore: true
            );
            Assert.That(scaledJob != null && beforeJob != null, Is.True);
            yield return WaitForTicks(2, scaled, startedBefore);

            Time.timeScale = timeScale;
            yield return null;
            yield return null;
            int scaledTicksAtPause = scaled.Ticks;
            double scaledTimeAtPause = Time.timeAsDouble;
            Coroutine duringJob = host.StartUnscaledPeriodicJob(
                startedDuring.Tick,
                Interval,
                waitBefore: true
            );
            Assert.That(duringJob != null, Is.True);
            Assert.That(startedDuring.Ticks, Is.Zero);
            yield return WaitForTicks(3, startedBefore, startedDuring);

            int pendingScaledTicks = timeScale == 0f ? 0 : 1;
            Assert.That(Time.timeAsDouble - scaledTimeAtPause, Is.LessThan(Interval));
            Assert.That(
                scaled.Ticks - scaledTicksAtPause,
                Is.LessThanOrEqualTo(pendingScaledTicks),
                scaled.ToString()
            );

            Time.timeScale = 1f;
            yield return WaitForTicks(2, scaled, startedBefore, startedDuring);
            AssertKeptInterval(scaled, startedBefore, startedDuring);
        }

        [UnityTest]
        public IEnumerator LongFrameWhilePausedProducesOneTickWithoutCatchUp()
        {
            Time.timeScale = 0f;
            CoroutineHost host = CreateHost();
            PeriodicTickRecorder recorder = new(Interval, useUnscaledTime: true);
            Coroutine job = host.StartUnscaledPeriodicJob(recorder.Tick, Interval);
            Assert.That(job != null, Is.True);
            yield return null;

            const int skippedIntervals = 5;
            Thread.Sleep(TimeSpan.FromSeconds(Interval * skippedIntervals));
            yield return WaitForTicks(3, recorder);

            Assert.That(
                recorder.LongestGap,
                Is.GreaterThanOrEqualTo(Interval * (skippedIntervals - 1)),
                "The job never saw the long frame."
            );
            AssertKeptInterval(recorder);
        }

        [UnityTest]
        public IEnumerator NonpositiveAndNonfiniteIntervalsRunOncePerPausedFrame()
        {
            Time.timeScale = 0f;
            CoroutineHost host = CreateHost();
            float[] intervals =
            {
                0f,
                -1f,
                float.NaN,
                float.NegativeInfinity,
                float.PositiveInfinity,
            };
            PeriodicTickRecorder[] recorders = new PeriodicTickRecorder[intervals.Length];
            for (int index = 0; index < intervals.Length; ++index)
            {
                PeriodicTickRecorder recorder = new(0d, useUnscaledTime: true);
                recorders[index] = recorder;
                Coroutine job = host.StartUnscaledPeriodicJob(
                    recorder.Tick,
                    intervals[index],
                    useJitter: true,
                    waitBefore: true
                );
                Assert.That(job != null, Is.True);
                Assert.That(recorder.Ticks, Is.EqualTo(1), $"Interval {intervals[index]}");
            }

            yield return WaitForTicks(3, recorders);
            AssertKeptInterval(recorders);
        }

        [UnityTest]
        public IEnumerator InitialDelaysUseTheUnscaledClockWhilePaused()
        {
            Time.timeScale = 0f;
            CoroutineHost host = CreateHost();
            double startedAt = Time.unscaledTimeAsDouble;
            PeriodicTickRecorder immediate = StartRecorded(
                host,
                useJitter: false,
                waitBefore: false
            );
            PeriodicTickRecorder waited = StartRecorded(host, useJitter: false, waitBefore: true);
            PeriodicTickRecorder[] recorders = new PeriodicTickRecorder[2 + 2 * JitterSamples];
            recorders[0] = immediate;
            recorders[1] = waited;
            for (int index = 2; index < recorders.Length; index += 2)
            {
                recorders[index] = StartRecorded(host, useJitter: true, waitBefore: false);
                recorders[index + 1] = StartRecorded(host, useJitter: true, waitBefore: true);
            }

            Assert.That(immediate.Ticks, Is.EqualTo(1));
            for (int index = 1; index < recorders.Length; ++index)
            {
                Assert.That(recorders[index].Ticks, Is.Zero, $"Job {index} ticked at startup.");
            }

            immediate.ObserveFrame();
            yield return WaitForTicks(2, recorders);

            double longestFrame = immediate.LongestObservedFrame;
            double oneInterval = Interval + longestFrame;
            double twoIntervals = 2d * Interval + longestFrame;
            AssertFirstTickWithin(waited, startedAt, Interval, oneInterval);
            for (int index = 2; index < recorders.Length; index += 2)
            {
                AssertFirstTickWithin(recorders[index], startedAt, 0d, oneInterval);
                AssertFirstTickWithin(recorders[index + 1], startedAt, Interval, twoIntervals);
            }

            AssertKeptInterval(recorders);
        }

        [UnityTest]
        public IEnumerator JobsWithDifferentClocksOnOneHostCancelIndependently()
        {
            CoroutineHost host = CreateHost();
            PeriodicTickRecorder scaled = new(Interval, useUnscaledTime: false);
            PeriodicTickRecorder unscaled = new(Interval, useUnscaledTime: true);
            PeriodicTickRecorder replacement = new(Interval, useUnscaledTime: true);
            PeriodicTickRecorder witness = new(Interval, useUnscaledTime: true);
            Coroutine scaledJob = host.StartPeriodicJob(scaled.Tick, Interval);
            Coroutine unscaledJob = host.StartUnscaledPeriodicJob(unscaled.Tick, Interval);

            host.StopCoroutine(unscaledJob);
            yield return WaitForTicks(2, scaled);
            Assert.That(unscaled.Ticks, Is.EqualTo(1), unscaled.ToString());

            Coroutine replacementJob = host.StartUnscaledPeriodicJob(replacement.Tick, Interval);
            host.StopCoroutine(scaledJob);
            int scaledTicks = scaled.Ticks;
            yield return WaitForTicks(2, replacement);
            Assert.That(scaled.Ticks, Is.EqualTo(scaledTicks), scaled.ToString());

            Time.timeScale = 0f;
            Coroutine witnessJob = host.StartUnscaledPeriodicJob(witness.Tick, Interval);
            Assert.That(witnessJob != null, Is.True);
            host.StopCoroutine(replacementJob);
            int replacementTicks = replacement.Ticks;
            yield return WaitForTicks(2, witness);
            Assert.That(replacement.Ticks, Is.EqualTo(replacementTicks), replacement.ToString());
        }

        [UnityTest]
        public IEnumerator LosingTheHostStopsAPausedJobEvenWhenItsContextSurvives(
            [Values(false, true)] bool destroyHost
        )
        {
            Time.timeScale = 0f;
            CoroutineHost host = CreateHost();
            CoroutineHost witnessHost = CreateHost();
            GameObject context = Track(new GameObject("Surviving unscaled context"));
            PeriodicTickRecorder recorder = new(Interval, useUnscaledTime: true);
            PeriodicTickRecorder witness = new(Interval, useUnscaledTime: true);
            Coroutine job = host.StartUnscaledPeriodicJob(
                recorder.Tick,
                Interval,
                context: context
            );
            Coroutine witnessJob = witnessHost.StartUnscaledPeriodicJob(witness.Tick, Interval);
            Assert.That(job != null && witnessJob != null, Is.True);
            yield return WaitForTicks(1, recorder, witness);

            if (destroyHost)
            {
                UnityEngine.Object.DestroyImmediate(host.gameObject); // UNH-SUPPRESS: The context must survive host teardown.
                Assert.Throws<ArgumentNullException>(() =>
                    Assert.That(host.StartUnscaledPeriodicJob(recorder.Tick, Interval), Is.Null)
                );
            }
            else
            {
                host.gameObject.SetActive(false);
                Coroutine refused = host.StartUnscaledPeriodicJob(recorder.Tick, Interval);
                Assert.That(refused == null, Is.True);
            }

            int ticksAtLoss = recorder.Ticks;
            yield return WaitForTicks(2, witness);
            if (!destroyHost)
            {
                host.gameObject.SetActive(true);
                yield return WaitForTicks(2, witness);
            }

            Assert.That(context != null, Is.True);
            Assert.That(recorder.Ticks, Is.EqualTo(ticksAtLoss), recorder.ToString());
        }

        [UnityTest]
        public IEnumerator FirstFailureIsReportedAgainstItsContextAndLaterTicksSucceed(
            [Values(false, true)] bool provideContext
        )
        {
            Time.timeScale = 0f;
            CoroutineHost host = CreateHost();
            GameObject context = Track(new GameObject("Unscaled work context"));
            UnityEngine.Object expectedContext = provideContext ? context : host;
            PeriodicTickRecorder recorder = new(Interval, useUnscaledTime: true);
            int successes = 0;
            _errorContexts = new ErrorContextLogHandler(Debug.unityLogger.logHandler);
            Debug.unityLogger.logHandler = _errorContexts;
            Coroutine job = host.StartUnscaledPeriodicJob(
                () =>
                {
                    recorder.Tick();
                    if (recorder.Ticks == 1)
                    {
                        throw new InvalidOperationException("Controlled unscaled failure");
                    }

                    ++successes;
                },
                Interval,
                context: provideContext ? context : null
            );
            Assert.That(job != null, Is.True);
            yield return WaitForTicks(2, recorder);

            Assert.That(successes, Is.GreaterThanOrEqualTo(2));
            Assert.That(_errorContexts.ErrorContexts.Count, Is.EqualTo(1));
            Assert.That(_errorContexts.ErrorContexts[0] == expectedContext, Is.True);
            AssertKeptInterval(recorder);
        }

        [TestCase(0f, TestName = "Allocation.TickEveryStep.Zero")]
        [TestCase(float.MaxValue, TestName = "Allocation.WaitEveryStep.Zero")]
        public void WarmedUnscaledJobsDoNotAllocate(float interval)
        {
            CoroutineHost host = CreateHost();
            IEnumerator control = PeriodicJobExtensions.CreateJobRoutine(
                host,
                RetainAllocation,
                0f,
                useJitter: false,
                waitBefore: false,
                useUnscaledTime: true
            );
            long controlEvents = ProfilerAllocationCounter.Measure(
                () => control.MoveNext(),
                MeasuredSteps,
                RecorderCapacity
            );
            if (controlEvents < MeasuredSteps)
            {
                Assert.Ignore(
                    $"The recorder saw {controlEvents} of {MeasuredSteps} control allocations."
                );
            }

            IEnumerator job = PeriodicJobExtensions.CreateJobRoutine(
                host,
                host.Increment,
                interval,
                useJitter: false,
                waitBefore: false,
                useUnscaledTime: true
            );
            long events = ProfilerAllocationCounter.Measure(
                () => job.MoveNext(),
                MeasuredSteps,
                RecorderCapacity
            );
            Assert.That(events, Is.Zero);
            Assert.That(
                host.InvocationCount,
                interval == 0f ? Is.GreaterThan(MeasuredSteps) : Is.EqualTo(1)
            );
        }

        [Test]
        public void BothClocksUseTheSameNamedProfilerMarker()
        {
            CoroutineHost host = CreateHost();
            ProfilerMarker marker = new(
                $"PeriodicJob.{nameof(CoroutineHost)}.{nameof(CoroutineHost.Increment)}"
            );
            long controlSamples = CountMarkerSamples(marker, () =>
            {
                using (marker.Auto())
                {
                    host.ResetState();
                }
            });
            if (controlSamples != MeasuredSteps)
            {
                Assert.Ignore(
                    $"The recorder saw {controlSamples} of {MeasuredSteps} control samples."
                );
            }

            foreach (bool useUnscaledTime in new[] { false, true })
            {
                IEnumerator job = PeriodicJobExtensions.CreateJobRoutine(
                    host,
                    host.Increment,
                    0f,
                    useJitter: false,
                    waitBefore: false,
                    useUnscaledTime: useUnscaledTime
                );
                long samples = CountMarkerSamples(marker, () => job.MoveNext());
                Assert.That(
                    samples,
                    Is.EqualTo(MeasuredSteps),
                    $"Unscaled clock: {useUnscaledTime}"
                );
            }
        }

        private void RetainAllocation()
        {
            _retained = new byte[32];
        }

        private CoroutineHost CreateHost()
        {
            return Track(new GameObject(nameof(UnscaledPeriodicJobTests), typeof(CoroutineHost)))
                .GetComponent<CoroutineHost>();
        }
    }
}
