// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using System;

    /// <summary>Preserves the package test assembly's profiler-counter entry point.</summary>
    public static class ProfilerAllocationCounter
    {
        /// <summary>Counts the recorder windows whose least event count a measurement returns.</summary>
        public const int MinimumSampleCount = TestSupport
            .ProfilerAllocationCounter
            .MinimumSampleCount;

        /// <summary>Measures the least allocation event count over the shared bounded recorder's windows.</summary>
        public static long Measure(
            Action action,
            int iterations,
            int capacity,
            int warmup = 64,
            int samples = MinimumSampleCount
        )
        {
            return TestSupport.ProfilerAllocationCounter.Measure(
                action,
                iterations,
                capacity,
                warmup,
                samples
            );
        }
    }
#endif
}
