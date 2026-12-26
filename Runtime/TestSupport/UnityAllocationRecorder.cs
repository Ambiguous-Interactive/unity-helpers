// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;
    using Unity.Profiling;
    using UnityEngine;

    internal sealed class UnityAllocationRecorder : IAllocationRecorder
    {
        private const string AllocationMarker = "GC.Alloc";
        private const string FrameCounter = "GC Allocated In Frame";
        private const int Capacity = 16384;
        private const ProfilerRecorderOptions CaptureEvents =
            ProfilerRecorderOptions.WrapAroundWhenCapacityReached;

        public int Frame => Time.frameCount;
        public long ThreadBytes { get; private set; }
        public long FrameBytes { get; private set; }
        public long Events { get; private set; }
        public long AllEvents { get; private set; }

        private ProfilerRecorder _events;
        private ProfilerRecorder _allEvents;
        private ProfilerRecorder _frame;
        private long _threadStart;
        private long _frameStart;

        private static long ReadThreadBytes()
        {
#if ENABLE_IL2CPP && !UNITY_EDITOR
            // The IL2CPP internal call is unimplemented and can abort the player.
            return -1;
#else
            try
            {
                return GC.GetAllocatedBytesForCurrentThread();
            }
            catch (NotSupportedException)
            {
                return -1;
            }
            catch (NotImplementedException)
            {
                return -1;
            }
#endif
        }

        private static long CountEvents(ProfilerRecorder recorder)
        {
            if (!recorder.Valid || recorder.WrappedAround)
            {
                return -1;
            }

            long events = 0;
            int count = recorder.Count;
            for (int index = 0; index < count; ++index)
            {
                ProfilerRecorderSample sample = recorder.GetSample(index);
                events += sample.Count;
            }
            return events;
        }

        public bool TryStart()
        {
            if (!_events.Valid)
            {
                // An unsupported thread read can allocate an exception. Probe before opening either window.
                _threadStart = ReadThreadBytes();
                _events = new ProfilerRecorder(
                    ProfilerCategory.Memory,
                    AllocationMarker,
                    Capacity,
                    CaptureEvents | ProfilerRecorderOptions.CollectOnlyOnCurrentThread
                );
                if (!_events.Valid)
                {
                    return false;
                }
                _frame = ProfilerRecorder.StartNew(ProfilerCategory.Memory, FrameCounter);
                if (_frame.Valid && _frame.UnitType == ProfilerMarkerDataUnit.Bytes)
                {
                    /* Across threads Unity requires a frame sum for a marker. CountEvents
                       reads each sample's Count, including when Stop flushes a partial frame. */
                    _allEvents = new ProfilerRecorder(
                        ProfilerCategory.Memory,
                        AllocationMarker,
                        Capacity,
                        CaptureEvents | ProfilerRecorderOptions.SumAllSamplesInFrame
                    );
                }
            }

            if (_allEvents.Valid)
            {
                _allEvents.Reset();
                _allEvents.Start();
            }
            _events.Reset();
            _events.Start();
            if (!_events.IsRunning)
            {
                return false;
            }
            _frameStart =
                _allEvents.Valid && _allEvents.IsRunning && _frame.IsRunning
                    ? _frame.CurrentValue
                    : -1;
            if (0 <= _threadStart)
            {
                _threadStart = ReadThreadBytes();
            }
            return true;
        }

        public bool TryStop()
        {
            ThreadBytes = _threadStart < 0 ? -1 : ReadThreadBytes() - _threadStart;
            FrameBytes =
                _frameStart < 0 || !_frame.Valid || !_frame.IsRunning
                    ? -1
                    : _frame.CurrentValue - _frameStart;
            if (!_events.Valid || !_events.IsRunning)
            {
                return false;
            }
            _events.Stop();
            AllEvents = -1;
            if (_allEvents.Valid && _allEvents.IsRunning)
            {
                _allEvents.Stop();
                AllEvents = CountEvents(_allEvents);
            }
            Events = CountEvents(_events);
            return 0 <= Events;
        }

        public void Dispose()
        {
            _events.Dispose();
            _allEvents.Dispose();
            _frame.Dispose();
        }
    }
#endif
}
