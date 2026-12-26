// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
#if UNITY_5_3_OR_NEWER
    using System;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.TestSupport;

    public sealed class AllocationMeasurementTests
    {
        [TestCase(4128, 8000, 2, false, TestName = "Control.ThreadBytes.ExcludesBackgroundEvents")]
        [TestCase(4096, 0, 0, false, TestName = "Control.ExactPayload.IsSufficient")]
        [TestCase(0, 4128, 1, true, TestName = "Control.InertThreadCounter.UsesFrameBytes")]
        [TestCase(-1, 4128, 1, true, TestName = "Control.NoThreadCounter.UsesFrameBytes")]
        public void ControlAndSetupNeverContributeToTheWindow(
            long thread,
            long frame,
            long allEvents,
            bool useFrame
        )
        {
            ScriptedRecorder recorder = new()
            {
                Control = (thread, frame, 1, allEvents),
                Subject = useFrame ? (-1, 1096, 7, 7) : (1096, 9100, 7, 13),
            };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            measured.Stop();
            measured.Dispose();
            measured.Stop();
            Assert.IsTrue(measured.CanSee);
            Assert.AreEqual(useFrame, measured.UsesFrameCounter);
            Assert.AreEqual(1096, measured.Bytes);
            Assert.AreEqual(7, measured.Events);
            StringAssert.Contains("1,096 bytes in 7 allocations.", measured.Describe());
            Assert.AreEqual(2, recorder.Starts);
            Assert.AreEqual(2, recorder.Stops);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void EmptyWindowClosesOnDisposeAndRemainsReadable()
        {
            ScriptedRecorder recorder = new();
            AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            using (measured)
            {
                Assert.Throws<AssertionException>(() => _ = measured.Bytes);
                Assert.Throws<AssertionException>(() => _ = measured.Events);
                StringAssert.Contains("still running", measured.Describe());
            }
            measured.Dispose();
            Assert.AreEqual(0, measured.Bytes);
            Assert.AreEqual(0, measured.Events);
            StringAssert.Contains("The control of 4,096 bytes read as 4,128.", measured.Describe());
            Assert.AreEqual(1, recorder.Disposals);
        }

        [TestCase(0, 0, 1, 1, TestName = "Control.ZeroBytes.RefusesReading")]
        [TestCase(4095, 4095, 1, 1, TestName = "Control.ShortByOne.RefusesReading")]
        [TestCase(4128, 4128, 0, 0, TestName = "Control.NoEvents.RefusesReading")]
        [TestCase(-1, 4128, 1, 2, TestName = "Control.BackgroundAllocation.RefusesReading")]
        public void ReportExposesAMissedControlWithoutReturningZero(
            long thread,
            long frame,
            long events,
            long allEvents
        )
        {
            ScriptedRecorder recorder = new() { Control = (thread, frame, events, allEvents) };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Report
            );
            Assert.IsFalse(measured.CanSee);
            Assert.Throws<AssertionException>(() => _ = measured.Bytes);
            Assert.Throws<AssertionException>(() => _ = measured.Events);
            Assert.AreEqual(1, recorder.Starts);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [TestCase(
            BlindCounterPolicy.Fail,
            typeof(AssertionException),
            TestName = "BlindCounter.Fail.Fails"
        )]
        [TestCase(
            BlindCounterPolicy.Inconclusive,
            typeof(InconclusiveException),
            TestName = "BlindCounter.Inconclusive.ReportsInconclusive"
        )]
        [TestCase(
            BlindCounterPolicy.Ignore,
            typeof(IgnoreException),
            TestName = "BlindCounter.Ignore.ReportsIgnored"
        )]
        public void MissedControlReleasesBeforeSignaling(BlindCounterPolicy policy, Type signal)
        {
            ScriptedRecorder recorder = new() { Control = (0, 0, 1, 1) };
            Exception failure = Assert.Throws(signal, () =>
                AllocationMeasurement.Start(recorder, policy)
            );
            StringAssert.Contains("4,096", failure.Message);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [TestCase(1, 0, TestName = "Recorder.Unavailable.Releases")]
        [TestCase(0, 1, TestName = "Recorder.TruncatedControl.Releases")]
        [TestCase(2, 0, TestName = "Recorder.FailedRestart.Releases")]
        public void InvalidRecorderRefusesToStart(int failedStart, int failedStop)
        {
            ScriptedRecorder recorder = new()
            {
                FailedStart = failedStart,
                FailedStop = failedStop,
            };
            Assert.Throws<AssertionException>(() =>
                AllocationMeasurement.Start(recorder, BlindCounterPolicy.Fail)
            );
            Assert.AreEqual(1, recorder.Disposals);
        }

        [TestCase(-1, 1, 1, TestName = "Window.CounterReset.Refused")]
        [TestCase(24, 0, 0, TestName = "Window.MissingEvents.Refused")]
        [TestCase(0, 1, 1, TestName = "Window.MissingBytes.Refused")]
        [TestCase(64, 1, 2, TestName = "Window.BackgroundAllocation.Refused")]
        [TestCase(64, 1, -1, TestName = "Window.AllThreadOverflow.Refused")]
        public void InvalidFrameResultsCannotPassABudget(long bytes, long events, long allEvents)
        {
            ScriptedRecorder recorder = new()
            {
                Control = (-1, 4128, 1, 1),
                Subject = (-1, bytes, events, allEvents),
            };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            Assert.Throws<AssertionException>(measured.Stop);
            Assert.IsFalse(measured.CanSee);
            Assert.Throws<AssertionException>(() => _ = measured.Bytes);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void OverlapIsRefusedWithoutClosingTheFirstRecorder()
        {
            ScriptedRecorder recorder = new();
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            Assert.Throws<AssertionException>(() => AllocationMeasurement.Start());
            Assert.AreEqual(0, recorder.Disposals);
            measured.Stop();
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void FrameChangeInvalidatesEvenAPositiveReading()
        {
            ScriptedRecorder recorder = new() { Subject = (32, 32, 1, 1) };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            ++recorder.Frame;
            Assert.Throws<AssertionException>(measured.Stop);
            StringAssert.Contains("frame boundary", measured.Describe());
            Assert.IsFalse(measured.CanSee);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void TruncationRefusesPartialResultsAndReleasesTheRecorder()
        {
            ScriptedRecorder recorder = new() { FailedStop = 2 };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            Assert.Throws<AssertionException>(measured.Stop);
            Assert.IsFalse(measured.CanSee);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void UnsupportedRecorderUsesTheSelectedPolicy()
        {
            ScriptedRecorder recorder = new() { Unsupported = true };
            using AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Report
            );
            Assert.IsFalse(measured.CanSee);
            StringAssert.Contains("unavailable", measured.Describe());
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void LosingTheRecorderDoesNotMaskTheOriginalException()
        {
            ScriptedRecorder recorder = new() { LostDuringAction = true };
            AllocationMeasurement measured = AllocationMeasurement.Start(
                recorder,
                BlindCounterPolicy.Fail
            );
            InvalidOperationException original = new("Action failed.");
            InvalidOperationException caught = Assert.Throws<InvalidOperationException>(() =>
            {
                using (measured)
                {
                    throw original;
                }
            });
            Assert.AreSame(original, caught);
            Assert.IsFalse(measured.CanSee);
            Assert.AreEqual(1, recorder.Disposals);
        }

        [Test]
        public void InvalidInputsAreRefusedBeforeInvocation()
        {
            int calls = 0;
            Assert.Throws<AssertionException>(() => AllocationMeasurement.Of(null));
            Assert.Throws<AssertionException>(() =>
                AllocationMeasurement.Of(() => ++calls, default)
            );
            Assert.Throws<AssertionException>(() =>
                AllocationMeasurement.Of(() => ++calls, (BlindCounterPolicy)42)
            );
            Assert.AreEqual(0, calls);
        }

        private sealed class ScriptedRecorder : IAllocationRecorder
        {
            public int Frame { get; set; }
            public long ThreadBytes { get; private set; }
            public long FrameBytes { get; private set; }
            public long Events { get; private set; }
            public long AllEvents { get; private set; }

            public (long Thread, long Frame, long Events, long All) Control = (4128, 4128, 1, 1);
            public (long Thread, long Frame, long Events, long All) Subject;
            public bool Unsupported;
            public bool LostDuringAction;
            public int FailedStart;
            public int FailedStop;
            public int Starts;
            public int Stops;
            public int Disposals;

            public bool TryStart()
            {
                ++Starts;
                if (Unsupported)
                {
                    throw new NotSupportedException();
                }
                return Starts != FailedStart;
            }

            public bool TryStop()
            {
                ++Stops;
                if (LostDuringAction && Stops == 2)
                {
                    throw new InvalidOperationException();
                }
                (ThreadBytes, FrameBytes, Events, AllEvents) = Stops == 1 ? Control : Subject;
                return Stops != FailedStop;
            }

            public void Dispose()
            {
                ++Disposals;
            }
        }
    }
#endif
}
