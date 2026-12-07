// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;
    using NUnit.Framework;
    using Unity.Profiling;

    /// <summary>Counts current-thread allocation events after warming a test action.</summary>
    public static class ProfilerAllocationCounter
    {
        /// <summary>Counts the recorder windows whose least event count a measurement returns.</summary>
        public const int MinimumSampleCount = 5;

        private const string Marker = "GC.Alloc";
        private const int MaximumCapacity = 131072;
        private const int MaximumIterations = 20000;
        private const int MaximumWarmup = 1024;

        /// <summary>Returns the least event count over <see cref="MinimumSampleCount"/> windows, refusing unavailable or truncated recorder results.</summary>
        /// <remarks>Keeps the original signature for already-compiled callers; see the overload taking a window count.</remarks>
        public static long Measure(Action action, int iterations, int capacity, int warmup = 64)
        {
            return Measure(action, iterations, capacity, warmup, MinimumSampleCount);
        }

        /// <summary>Returns the least event count over <paramref name="samples"/> windows, refusing unavailable or truncated recorder results.</summary>
        /// <remarks>
        /// Accepts 1–20000 iterations, 1–131072 sample slots, 0–1024 warmup calls, and 1–5 windows.
        /// Each window invokes the action <paramref name="iterations"/> times, so the action runs
        /// <c>warmup + iterations * samples</c> times in all. Runtime bookkeeping on the measuring
        /// thread only adds events to a window, so the least window still reports an allocation
        /// every call makes exactly. Amortized growth that skips a window is not reported: assert
        /// the size of any state the action can grow, or pass one window when no size is observable.
        /// Run a retained-allocation positive control before interpreting zero events.
        /// </remarks>
        public static long Measure(
            Action action,
            int iterations,
            int capacity,
            int warmup,
            int samples
        )
        {
            if (
                action == null
                || iterations < 1
                || MaximumIterations < iterations
                || capacity < 1
                || MaximumCapacity < capacity
                || warmup < 0
                || MaximumWarmup < warmup
                || samples < 1
                || MinimumSampleCount < samples
            )
            {
                Assert.Fail("The profiler measurement requires bounded inputs and an action.");
            }
            for (int index = 0; index < warmup; ++index)
            {
                action();
            }
            long minimum = long.MaxValue;
            for (int window = 0; window < samples; ++window)
            {
                long count = MeasureWindow(action, iterations, capacity);
                if (count < minimum)
                {
                    minimum = count;
                }
            }
            return minimum;
        }

        private static long MeasureWindow(Action action, int iterations, int capacity)
        {
            using ProfilerRecorder recorder = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                Marker,
                capacity,
                ProfilerRecorderOptions.CollectOnlyOnCurrentThread
                    | ProfilerRecorderOptions.WrapAroundWhenCapacityReached
            );
            if (!recorder.Valid)
            {
                Assert.Ignore("This runtime does not expose the allocation marker.");
            }
            for (int index = 0; index < iterations; ++index)
            {
                action();
            }
            recorder.Stop();
            Assert.IsFalse(
                recorder.WrappedAround,
                "Allocation samples exceeded recorder capacity."
            );
            long count = 0;
            for (int index = 0; index < recorder.Count; ++index)
            {
                ProfilerRecorderSample sample = recorder.GetSample(index);
                count += sample.Count;
            }
            return count;
        }
    }
#endif
}
