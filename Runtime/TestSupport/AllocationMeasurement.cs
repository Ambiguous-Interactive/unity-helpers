// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;
    using System.Globalization;
    using System.Threading;
    using NUnit.Framework;

    /// <summary>Measures managed bytes and current-thread allocation events for one action in one Unity frame.</summary>
    /// <remarks>
    /// Start on Unity's main thread. Each measurement first checks both counters with a retained
    /// 4,096-byte array. Bytes use the current thread where available. The fallback uses the
    /// all-thread frame counter and rejects windows with extra allocation events on other threads.
    /// </remarks>
    public sealed class AllocationMeasurement : IDisposable
    {
        private const int ControlSize = 4096;
        private const string MissingEvents = "The GC.Alloc recorder is unavailable or truncated.";
        private const string FrameChanged = "The allocation measurement crossed a frame boundary.";
        private const string BackgroundEvents =
            "The all-thread byte counter could not isolate the current thread's allocations.";

        private static int _active;

        /// <summary>Gets the allocated bytes after a successful measurement.</summary>
        public long Bytes => ReadResult(_bytes);

        /// <summary>Gets the current thread's allocation event count after a successful measurement.</summary>
        public long Events => ReadResult(_events);

        /// <summary>Indicates that the counters saw the control and the window has no known error.</summary>
        public bool CanSee => _failure == null;

        /// <summary>Indicates that bytes use Unity's all-thread frame counter.</summary>
        public bool UsesFrameCounter { get; private set; }

        private readonly int _thread;
        private IAllocationRecorder _recorder;
        private int _frame;
        private long _controlBytes = -1;
        private long _bytes;
        private long _events;
        private string _failure;

        private AllocationMeasurement(IAllocationRecorder recorder)
        {
            _recorder = recorder;
            _thread = Thread.CurrentThread.ManagedThreadId;
        }

        /// <summary>Checks the counters and starts recording, failing the test by default if the control is missed.</summary>
        /// <remarks>Use a using block and call <see cref="Stop"/> before assertions. Measurements cannot overlap.</remarks>
        public static AllocationMeasurement Start(
            BlindCounterPolicy policy = BlindCounterPolicy.Fail
        )
        {
            return Start(new UnityAllocationRecorder(), policy);
        }

        /// <summary>Measures a single invocation without warmup or retries and releases the recorder even if the action throws.</summary>
        /// <remarks>Only <see cref="BlindCounterPolicy.Report"/> still runs the action if the control fails.</remarks>
        public static AllocationMeasurement Of(
            Action action,
            BlindCounterPolicy policy = BlindCounterPolicy.Fail
        )
        {
            if (action == null)
            {
                Assert.Fail("An allocation measurement requires an action.");
            }

            using AllocationMeasurement measured = Start(policy);
            action();
            measured.Stop();
            return measured;
        }

        internal static AllocationMeasurement Start(
            IAllocationRecorder recorder,
            BlindCounterPolicy policy
        )
        {
            if (policy < BlindCounterPolicy.Fail || BlindCounterPolicy.Report < policy)
            {
                Assert.Fail("Choose a valid blind counter policy.");
            }
            AllocationMeasurement measured = new(recorder);
            if (Interlocked.CompareExchange(ref _active, 1, 0) != 0)
            {
                Assert.Fail("Allocation measurements cannot overlap.");
            }

            bool started = false;
            try
            {
                measured._failure = measured.Begin();
                started = measured.CanSee;
            }
            catch (Exception failure)
                when (failure is NotSupportedException or NotImplementedException)
            {
                measured._failure = $"The allocation counters are unavailable. {failure.Message}";
            }
            finally
            {
                if (!started)
                {
                    measured.Release();
                }
            }

            if (!started && policy != BlindCounterPolicy.Report)
            {
                string reason = measured.Describe();
                switch (policy)
                {
                    case BlindCounterPolicy.Inconclusive:
                        Assert.Inconclusive(reason);
                        break;
                    case BlindCounterPolicy.Ignore:
                        Assert.Ignore(reason);
                        break;
                    default:
                        Assert.Fail(reason);
                        break;
                }
            }
            return measured;
        }

        /// <summary>Ends the window, releases the recorder and fails the test for an invalid reading.</summary>
        public void Stop()
        {
            Finish(true);
        }

        /// <summary>Ends an open window without masking an exception from the measured code.</summary>
        public void Dispose()
        {
            Finish(false);
        }

        /// <summary>Describes the result or error, the control reading and the scope of the byte counter.</summary>
        public string Describe()
        {
            string result = _failure;
            if (CanSee)
            {
                result =
                    _recorder == null
                        ? string.Format(
                            CultureInfo.InvariantCulture,
                            "{0:N0} bytes in {1:N0} {2}.",
                            _bytes,
                            _events,
                            _events == 1 ? "allocation" : "allocations"
                        )
                        : "The allocation measurement is still running.";
            }
            if (_controlBytes < 0)
            {
                return string.Format(
                    CultureInfo.InvariantCulture,
                    "{0} No byte reading was available for the {1:N0}-byte control.",
                    result,
                    ControlSize
                );
            }
            string scope = UsesFrameCounter ? "all threads" : "current thread";
            return string.Format(
                CultureInfo.InvariantCulture,
                "{0} The control of {1:N0} bytes read as {2:N0}. Byte counter scope is {3}.",
                result,
                ControlSize,
                _controlBytes,
                scope
            );
        }

        private string Begin()
        {
            _frame = _recorder.Frame;
            if (!_recorder.TryStart())
            {
                return MissingEvents;
            }
            byte[] control = new byte[ControlSize];
            control[0] = 1;
            bool stopped = _recorder.TryStop();
            GC.KeepAlive(control);

            UsesFrameCounter = _recorder.ThreadBytes < ControlSize;
            _controlBytes = UsesFrameCounter ? _recorder.FrameBytes : _recorder.ThreadBytes;
            if (!stopped || _recorder.Events < 1 || _controlBytes < ControlSize)
            {
                return "The allocation counters missed the retained control.";
            }
            if (UsesFrameCounter && _recorder.Events != _recorder.AllEvents)
            {
                return BackgroundEvents;
            }
            if (_frame != _recorder.Frame)
            {
                return FrameChanged;
            }
            return _recorder.TryStart() ? null : MissingEvents;
        }

        private void Finish(bool assertValid)
        {
            if (_recorder == null)
            {
                return;
            }
            try
            {
                // Mono can allocate diagnostic strings when it first compiles a method. Validate after stopping.
                bool onOwnerThread = _thread == Thread.CurrentThread.ManagedThreadId;
                bool stopped = onOwnerThread && _recorder.TryStop();
                _failure = ValidateWindow(onOwnerThread, stopped);
            }
            catch (Exception failure)
                when (failure
                        is NotSupportedException
                            or NotImplementedException
                            or InvalidOperationException
                )
            {
                _failure = failure.Message;
            }
            finally
            {
                Release();
            }
            if (assertValid && !CanSee)
            {
                Assert.Fail(Describe());
            }
        }

        private string ValidateWindow(bool onOwnerThread, bool stopped)
        {
            if (!onOwnerThread)
            {
                return "Stop the allocation measurement on the thread that started it.";
            }
            if (_frame != _recorder.Frame)
            {
                return FrameChanged;
            }
            if (!stopped)
            {
                return MissingEvents;
            }
            _events = _recorder.Events;
            if (UsesFrameCounter && _events != _recorder.AllEvents)
            {
                return BackgroundEvents;
            }
            _bytes = UsesFrameCounter ? _recorder.FrameBytes : _recorder.ThreadBytes;
            if (_bytes < 0 || (_events == 0) != (_bytes == 0))
            {
                return "The allocation counters reset or disagree about whether the action allocated.";
            }
            return null;
        }

        private long ReadResult(long value)
        {
            if (!CanSee || _recorder != null)
            {
                Assert.Fail(Describe());
            }
            return value;
        }

        private void Release()
        {
            try
            {
                _recorder.Dispose();
            }
            finally
            {
                _recorder = null;
                Interlocked.Exchange(ref _active, 0);
            }
        }
    }
#endif
}
