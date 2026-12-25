// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Runtime.CompilerServices;

    /// <summary>One interval read by <see cref="FrameBenchmark.TrySample"/>, with the delayed profiler counters that arrived in it.</summary>
    /// <remarks>
    /// The counters describe the earlier interval <see cref="CounterIndex"/>, not this one. A
    /// counter is <see langword="null"/> when Unity supplied no new positive value for it.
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

        /// <summary>Gets the index of the interval the counters belong to, or <see langword="null"/> while they would belong to a frame before the window.</summary>
        public long? CounterIndex =>
            FrameBenchmark.CounterDelayFrames <= Index
                ? Index - FrameBenchmark.CounterDelayFrames
                : (long?)null;

        /// <summary>Gets the main thread time of interval <see cref="CounterIndex"/> in seconds, or <see langword="null"/> when there is no new value.</summary>
        public double? MainThreadSeconds { get; }

        /// <summary>Gets the render thread time of interval <see cref="CounterIndex"/> in seconds, or <see langword="null"/> when there is no new value.</summary>
        public double? RenderThreadSeconds { get; }

        /// <summary>Gets the GPU time of interval <see cref="CounterIndex"/> in seconds, or <see langword="null"/> when there is no new value.</summary>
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
