// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using NUnit.Framework;
    using ThreadAllocationCounter = WallstopStudios.UnityHelpers.Tests.Core.ThreadAllocationCounter;

    /// <summary>Measures a body's thread allocation as the least of repeated samples.</summary>
    /// <remarks>
    /// Runtime bookkeeping on the measuring thread (JIT, tiering, type loading) only ever adds bytes
    /// to a sample, so the least sample is the body's own allocation and can be compared exactly.
    /// </remarks>
    internal static class AllocationSampling
    {
        internal const int DefaultRepeats = 5;

        internal static long MinimumAllocatedBytes(Action body)
        {
            return MinimumAllocatedBytes(body, new long[DefaultRepeats]);
        }

        internal static long MinimumAllocatedBytes(Action body, long[] samples)
        {
            Assert.IsNotNull(body);
            Assert.IsNotNull(samples);
            Assert.Greater(samples.Length, 0, "An allocation measurement needs one sample.");
            long minimum = long.MaxValue;
            for (int sample = 0; sample < samples.Length; ++sample)
            {
                long before = ThreadAllocationCounter.Read();
                body();
                long allocated = ThreadAllocationCounter.Read() - before;
                samples[sample] = allocated;
                if (allocated < minimum)
                {
                    minimum = allocated;
                }
            }

            return minimum;
        }
    }
}
