// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.TestUtils
{
    using System;
    using System.Diagnostics;

    /// <summary>
    /// Expires when a progress probe stops advancing for a stall timeout, or when a hard cap elapses,
    /// so a deadline detects a hang without turning a slow host into a failure.
    /// </summary>
    /// <remarks>
    /// One watch belongs to one waiting thread. Polling reads the probe and a stopwatch and allocates
    /// nothing.
    /// </remarks>
    public sealed class ProgressStallWatch
    {
        public TimeSpan StallTimeout { get; }

        public TimeSpan HardCap { get; }

        public TimeSpan Elapsed => _clock.Elapsed;

        public TimeSpan TimeSinceProgress => _clock.Elapsed - _lastProgressAt;

        public long LastProgress => _lastProgress;

        public bool IsStalled => _stalled;

        public bool IsHardCapExceeded => _hardCapExceeded;

        private readonly Func<long> _progress;
        private readonly Stopwatch _clock;
        private long _lastProgress;
        private TimeSpan _lastProgressAt;
        private bool _stalled;
        private bool _hardCapExceeded;

        public ProgressStallWatch(Func<long> progress, TimeSpan stallTimeout, TimeSpan hardCap)
        {
            if (progress == null)
            {
                throw new ArgumentNullException(nameof(progress));
            }
            if (stallTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(stallTimeout));
            }
            if (hardCap < stallTimeout)
            {
                throw new ArgumentOutOfRangeException(nameof(hardCap));
            }

            _progress = progress;
            StallTimeout = stallTimeout;
            HardCap = hardCap;
            _clock = new Stopwatch();
            Restart();
        }

        /// <summary>Starts a new wait: the clock, the stall window and the baseline all reset.</summary>
        public void Restart()
        {
            _stalled = false;
            _hardCapExceeded = false;
            _lastProgress = _progress();
            _clock.Restart();
            _lastProgressAt = TimeSpan.Zero;
        }

        /// <summary>
        /// Counts any change in <paramref name="additionalProgress"/> plus the probe as progress and
        /// reports whether the wait should give up.
        /// </summary>
        public bool HasExpired(long additionalProgress = 0)
        {
            long observed = unchecked(_progress() + additionalProgress);
            TimeSpan now = _clock.Elapsed;
            if (observed != _lastProgress)
            {
                _lastProgress = observed;
                _lastProgressAt = now;
            }
            if (HardCap <= now)
            {
                _hardCapExceeded = true;
                return true;
            }
            if (StallTimeout <= now - _lastProgressAt)
            {
                _stalled = true;
                return true;
            }
            return false;
        }
    }
}
