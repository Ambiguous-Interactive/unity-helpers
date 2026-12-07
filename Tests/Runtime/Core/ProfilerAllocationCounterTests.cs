// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using System;
    using NUnit.Framework;

    public sealed class ProfilerAllocationCounterTests
    {
        private const int Iterations = 32;
        private const int Capacity = 512;
        private const int Warmup = 8;

        private static void IgnoreUnlessPerCallAllocationsAreObserved()
        {
            object[] retained = new object[1];
            Action allocate = () => retained[0] = new object();
            if (ProfilerAllocationCounter.Measure(allocate, Iterations, Capacity, Warmup) == 0)
            {
                Assert.Ignore("The allocation recorder cannot observe fresh retained objects.");
            }
            GC.KeepAlive(retained);
        }

        [TestCase(1, TestName = "PerCallAllocation.SingleIteration.CountsEveryCall")]
        [TestCase(16, TestName = "PerCallAllocation.SixteenIterations.CountsEveryCall")]
        [TestCase(128, TestName = "PerCallAllocation.ManyIterations.CountsEveryCall")]
        public void PerCallAllocationIsReportedExactly(int iterations)
        {
            IgnoreUnlessPerCallAllocationsAreObserved();
            object[] retained = new object[1];
            Action allocate = () => retained[0] = new object();
            long events = ProfilerAllocationCounter.Measure(allocate, iterations, Capacity, Warmup);
            Assert.AreEqual(iterations, events);
            GC.KeepAlive(retained);
        }

        [TestCase(0, TestName = "OneOffAllocation.FirstWindow.IsFiltered")]
        [TestCase(1, TestName = "OneOffAllocation.SecondWindow.IsFiltered")]
        [TestCase(2, TestName = "OneOffAllocation.MiddleWindow.IsFiltered")]
        [TestCase(4, TestName = "OneOffAllocation.LastWindow.IsFiltered")]
        public void OneOffAllocationInOneWindowIsFiltered(int window)
        {
            IgnoreUnlessPerCallAllocationsAreObserved();
            object[] retained = new object[1];
            int allocatingCall = Warmup + window * Iterations + Iterations / 2;
            int calls = 0;
            Action noise = () =>
            {
                if (calls == allocatingCall)
                {
                    retained[0] = new object();
                }
                ++calls;
            };
            long events = ProfilerAllocationCounter.Measure(noise, Iterations, Capacity, Warmup);
            Assert.AreEqual(
                Warmup + Iterations * ProfilerAllocationCounter.MinimumSampleCount,
                calls
            );
            Assert.IsTrue(retained[0] != null, "The one-off allocation never ran.");
            Assert.AreEqual(0, events);
        }

        [Test]
        public void AllocationInEveryWindowIsReported()
        {
            IgnoreUnlessPerCallAllocationsAreObserved();
            object[] retained = new object[1];
            int calls = 0;
            Action oncePerWindow = () =>
            {
                if (Warmup <= calls && (calls - Warmup) % Iterations == Iterations / 2)
                {
                    retained[0] = new object();
                }
                ++calls;
            };
            long events = ProfilerAllocationCounter.Measure(
                oncePerWindow,
                Iterations,
                Capacity,
                Warmup
            );
            Assert.AreEqual(1, events);
            GC.KeepAlive(retained);
        }

        [Test]
        public void SingleWindowReportsAOneOffAllocation()
        {
            IgnoreUnlessPerCallAllocationsAreObserved();
            object[] retained = new object[1];
            int allocatingCall = Warmup + Iterations / 2;
            int calls = 0;
            Action oneOff = () =>
            {
                if (calls == allocatingCall)
                {
                    retained[0] = new object();
                }
                ++calls;
            };
            long events = ProfilerAllocationCounter.Measure(
                oneOff,
                Iterations,
                Capacity,
                Warmup,
                samples: 1
            );
            Assert.AreEqual(Warmup + Iterations, calls);
            Assert.AreEqual(1, events);
            GC.KeepAlive(retained);
        }

        [TestCase(0, TestName = "WindowCount.Zero.IsRefused")]
        [TestCase(-1, TestName = "WindowCount.Negative.IsRefused")]
        [TestCase(
            ProfilerAllocationCounter.MinimumSampleCount + 1,
            TestName = "WindowCount.AboveMaximum.IsRefused"
        )]
        public void OutOfRangeWindowCountIsRefused(int samples)
        {
            int calls = 0;
            Action count = () => ++calls;
            Assert.Throws<AssertionException>(() =>
                ProfilerAllocationCounter.Measure(count, Iterations, Capacity, Warmup, samples)
            );
            Assert.AreEqual(0, calls);
        }

        [Test]
        public void TruncatedWindowIsRefused()
        {
            IgnoreUnlessPerCallAllocationsAreObserved();
            object[] retained = new object[1];
            Action allocate = () => retained[0] = new object();
            Assert.Throws<AssertionException>(() =>
                ProfilerAllocationCounter.Measure(allocate, Iterations, 2, Warmup)
            );
            GC.KeepAlive(retained);
        }
    }
#endif
}
