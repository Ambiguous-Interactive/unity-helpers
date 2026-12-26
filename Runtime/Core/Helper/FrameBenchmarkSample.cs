// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Runtime.CompilerServices;

    /// <summary>One interval read by <see cref="FrameBenchmark.TrySample"/>, with the delayed profiler counters that arrived in it.</summary>
    /// <remarks>
    /// The counters describe the frame in which the earlier interval <see cref="CounterIndex"/>
    /// started, not this one. A counter is <see langword="null"/> when Unity supplied no new
    /// positive value for it, when the value was collected before the window, or when it exceeded
    /// 60 seconds. See <see cref="FrameBenchmarkReport.RejectedCounterSamples"/>.
    /// </remarks>
    public readonly struct FrameBenchmarkSample : IEquatable<FrameBenchmarkSample>
    {
        /// <summary>Equality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(FrameBenchmarkSample left, FrameBenchmarkSample right)
        {
            return left.Equals(right);
        }

        /// <summary>Inequality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(FrameBenchmarkSample left, FrameBenchmarkSample right)
        {
            return !left.Equals(right);
        }

        /// <summary>Gets the zero-based index of this interval within its window.</summary>
        public long Index { get; }

        /// <summary>Gets the <see cref="System.Diagnostics.Stopwatch"/> timestamp at which this interval started.</summary>
        public long StartTimestamp { get; }

        /// <summary>Gets the <see cref="System.Diagnostics.Stopwatch"/> timestamp at which this interval ended and the next one started.</summary>
        public long EndTimestamp { get; }

        /// <summary>Gets the length of this interval in seconds.</summary>
        public double Seconds => StopwatchTimestamp.ToSeconds(EndTimestamp - StartTimestamp);

        /// <summary>Gets the index of the interval that started in the frame the counters measure, or <see langword="null"/> for the first four intervals; work in that frame before the call is in the previous interval's <see cref="Seconds"/>.</summary>
        /// <remarks>
        /// Unity measures a frame from its start, but an interval runs from one call to the next.
        /// Call <see cref="FrameBenchmark.TrySample"/> as early in the frame as possible, so that
        /// little work, such as <c>FixedUpdate</c>, comes before it.
        /// </remarks>
        public long? CounterIndex =>
            FrameBenchmark.CounterDelayFrames <= Index
                ? Index - FrameBenchmark.CounterDelayFrames
                : (long?)null;

        /// <summary>Gets the main thread time in seconds of the frame in which interval <see cref="CounterIndex"/> started, or <see langword="null"/> when there is no new value from the window.</summary>
        public double? MainThreadSeconds { get; }

        /// <summary>Gets the render thread time in seconds of the frame in which interval <see cref="CounterIndex"/> started, or <see langword="null"/> when there is no new value from the window.</summary>
        public double? RenderThreadSeconds { get; }

        /// <summary>Gets the GPU time in seconds of the frame in which interval <see cref="CounterIndex"/> started, or <see langword="null"/> when there is no new value from the window.</summary>
        public double? GpuSeconds { get; }

        internal FrameBenchmarkSample(
            long index,
            long startTimestamp,
            long endTimestamp,
            double? mainThreadSeconds,
            double? renderThreadSeconds,
            double? gpuSeconds
        )
        {
            Index = index;
            StartTimestamp = startTimestamp;
            EndTimestamp = endTimestamp;
            MainThreadSeconds = mainThreadSeconds;
            RenderThreadSeconds = renderThreadSeconds;
            GpuSeconds = gpuSeconds;
        }

        /// <summary>Determines whether this sample equals another sample.</summary>
        /// <param name="other">The sample to compare with.</param>
        /// <returns><see langword="true"/> when the interval and every counter match exactly.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(FrameBenchmarkSample other)
        {
            return Index == other.Index
                && StartTimestamp == other.StartTimestamp
                && EndTimestamp == other.EndTimestamp
                && Nullable.Equals(MainThreadSeconds, other.MainThreadSeconds)
                && Nullable.Equals(RenderThreadSeconds, other.RenderThreadSeconds)
                && Nullable.Equals(GpuSeconds, other.GpuSeconds);
        }

        /// <summary>Determines whether a boxed value equals this sample.</summary>
        /// <param name="obj">The boxed value to compare with.</param>
        /// <returns><see langword="true"/> when the boxed value is an equal sample.</returns>
        public override bool Equals(object obj)
        {
            return obj is FrameBenchmarkSample other && Equals(other);
        }

        /// <summary>Returns a hash code derived from exactly the members <see cref="Equals(FrameBenchmarkSample)"/> compares.</summary>
        /// <returns>A hash code for this sample.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode()
        {
            return Objects.HashCode(
                Index,
                StartTimestamp,
                EndTimestamp,
                MainThreadSeconds,
                RenderThreadSeconds,
                GpuSeconds
            );
        }
    }
}
