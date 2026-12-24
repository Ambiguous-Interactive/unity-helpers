// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using UnityEngine;

    internal sealed class PeriodicTickRecorder
    {
        private const double ToleranceSeconds = 1e-6;

        internal int Ticks { get; private set; }
        internal int SameFrameTicks { get; private set; }
        internal int MissedFrames { get; private set; }
        internal double FirstTickAt { get; private set; } = double.NaN;
        internal double ShortestGap { get; private set; } = double.PositiveInfinity;
        internal double LongestGap { get; private set; }
        internal double LongestObservedFrame { get; private set; }
        internal bool KeptItsInterval =>
            SameFrameTicks == 0 && MissedFrames == 0 && _interval - ToleranceSeconds <= ShortestGap;

        private double Now => _useUnscaledTime ? Time.unscaledTimeAsDouble : Time.time;

        private readonly double _interval;
        private readonly bool _useUnscaledTime;
        private int _lastTickFrame = -1;
        private int _observedFrame = -1;
        private double _lastTickAt;
        private double _previousFrameAt = double.NegativeInfinity;

        internal PeriodicTickRecorder(double interval, bool useUnscaledTime)
        {
            _interval = interval;
            _useUnscaledTime = useUnscaledTime;
        }

        public override string ToString()
        {
            string clock = _useUnscaledTime ? "unscaled" : "scaled";
            return $"{clock} job: {Ticks} ticks, {SameFrameTicks} in a repeated frame, "
                + $"{MissedFrames} missed frames, gaps {ShortestGap:R}..{LongestGap:R} for {_interval:R}";
        }

        internal void Tick()
        {
            double now = Now;
            int frame = Time.frameCount;
            if (0 < Ticks)
            {
                double gap = now - _lastTickAt;
                ShortestGap = Math.Min(ShortestGap, gap);
                LongestGap = Math.Max(LongestGap, gap);
                if (frame == _lastTickFrame)
                {
                    ++SameFrameTicks;
                }
            }
            else
            {
                FirstTickAt = now;
            }

            _lastTickAt = now;
            _lastTickFrame = frame;
            ++Ticks;
        }

        /// <summary>Counts a tick that was already due in the previously observed frame as missed.</summary>
        internal void ObserveFrame()
        {
            int frame = Time.frameCount;
            if (frame == _observedFrame)
            {
                return;
            }

            _observedFrame = frame;
            if (0 < Ticks && _lastTickAt + _interval + ToleranceSeconds <= _previousFrameAt)
            {
                ++MissedFrames;
            }

            double now = Now;
            if (!double.IsNegativeInfinity(_previousFrameAt))
            {
                LongestObservedFrame = Math.Max(LongestObservedFrame, now - _previousFrameAt);
            }

            _previousFrameAt = now;
        }
    }
}
