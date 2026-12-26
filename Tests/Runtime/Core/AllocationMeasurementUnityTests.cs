// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using System;
    using System.Collections;
    using NUnit.Framework;
    using Unity.Profiling;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.TestSupport;

    public sealed class AllocationMeasurementUnityTests
    {
        private const int Payload = 16384;
        private const int MaximumHeader = 128;

        private static bool CountersObserveAnArray()
        {
            if (!AllocationProbe.RecorderCanSeeAnAllocation())
            {
                return false;
            }
            if (ThreadAllocationCounter.IsAvailable)
            {
                return true;
            }

            using ProfilerRecorder frame = ProfilerRecorder.StartNew(
                ProfilerCategory.Memory,
                "GC Allocated In Frame"
            );
            if (!frame.Valid || frame.UnitType != ProfilerMarkerDataUnit.Bytes)
            {
                return false;
            }
            long before = frame.CurrentValue;
            byte[] retained = new byte[Payload];
            retained[0] = 1;
            long bytes = frame.CurrentValue - before;
            GC.KeepAlive(retained);
            return Payload <= bytes && bytes <= Payload + MaximumHeader;
        }

        [TestCase(0, TestName = "UnityRecorder.Empty.ExcludesControlAndSetup")]
        [TestCase(Payload, TestName = "UnityRecorder.OneArray.CountsPayloadAndHeader")]
        public void OneShotWindowsAgreeWithTheKnownWorkload(int size)
        {
            bool available = CountersObserveAnArray();
            int expectedEvents = size == 0 ? 0 : 1;
            int maximumBytes = size == 0 ? 0 : size + MaximumHeader;
            bool sawReading = false;
            string diagnostic = null;
            // Independent windows separate JIT and runner noise from the cost of the instrument.
            for (int window = 0; window < ThreadAllocationCounter.MinimumSampleCount; ++window)
            {
                byte[] retained = null;
                AllocationMeasurement measured = AllocationMeasurement.Start(
                    BlindCounterPolicy.Report
                );
                using (measured)
                {
                    if (size != 0)
                    {
                        retained = new byte[size];
                        retained[0] = 1;
                    }
                }
                GC.KeepAlive(retained);
                diagnostic = measured.Describe();
                if (!measured.CanSee)
                {
                    Assert.Throws<AssertionException>(() => _ = measured.Bytes);
                    continue;
                }
                sawReading = true;
                Assert.LessOrEqual(size, measured.Bytes, diagnostic);
                Assert.LessOrEqual(expectedEvents, measured.Events, diagnostic);
                if (measured.Events == expectedEvents && measured.Bytes <= maximumBytes)
                {
                    return;
                }
            }

            Assert.IsFalse(sawReading, diagnostic);
            Assert.IsFalse(available, diagnostic);
        }

        [Test]
        public void ThrowingActionRunsOnceAndReleasesItsWindow()
        {
            InvalidOperationException expected = new("Measured action failed.");
            int calls = 0;
            InvalidOperationException actual = Assert.Throws<InvalidOperationException>(() =>
                AllocationMeasurement.Of(
                    () =>
                    {
                        ++calls;
                        throw expected;
                    },
                    BlindCounterPolicy.Report
                )
            );
            Assert.AreSame(expected, actual);
            Assert.AreEqual(1, calls);
            using AllocationMeasurement next = AllocationMeasurement.Start(
                BlindCounterPolicy.Report
            );
            next.Dispose();
            Assert.DoesNotThrow(next.Dispose);
        }

        [UnityTest]
        public IEnumerator RecordingAcrossUnityFramesIsRefused()
        {
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                BlindCounterPolicy.Report
            );
            if (measured.CanSee)
            {
                yield return null;
                Assert.Throws<AssertionException>(measured.Stop);
                StringAssert.Contains("frame boundary", measured.Describe());
            }
            Assert.IsFalse(measured.CanSee);
            Assert.Throws<AssertionException>(() => _ = measured.Events);
        }
    }
#endif
}
