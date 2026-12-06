// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.TestUtils
{
    using System;

    /// <summary>How a <see cref="ProgressJoin"/> wait ended, with the diagnostics a failure message needs.</summary>
    public sealed class ProgressJoinResult
    {
        public bool Completed { get; }

        public bool Stalled { get; }

        public bool HardCapExceeded { get; }

        public TimeSpan Elapsed { get; }

        public TimeSpan TimeSinceProgress { get; }

        public long LastProgress { get; }

        public int[] PendingWorkers { get; }

        public ProgressJoinResult(
            bool completed,
            bool stalled,
            bool hardCapExceeded,
            TimeSpan elapsed,
            TimeSpan timeSinceProgress,
            long lastProgress,
            int[] pendingWorkers
        )
        {
            Completed = completed;
            Stalled = stalled;
            HardCapExceeded = hardCapExceeded;
            Elapsed = elapsed;
            TimeSinceProgress = timeSinceProgress;
            LastProgress = lastProgress;
            PendingWorkers = pendingWorkers ?? Array.Empty<int>();
        }

        public override string ToString()
        {
            string stopReason =
                Completed ? "completed"
                : HardCapExceeded ? "hard cap exceeded"
                : Stalled ? "stalled"
                : "unknown";
            return $"{stopReason} after {Elapsed.TotalMilliseconds:F0} ms; "
                + $"last progress {LastProgress} seen {TimeSinceProgress.TotalMilliseconds:F0} ms before stopping; "
                + $"pending workers [{string.Join(", ", PendingWorkers)}]";
        }
    }
}
