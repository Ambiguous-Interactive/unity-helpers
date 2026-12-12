// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Buffers;
    using System.Runtime.CompilerServices;

    /// <summary>Summary statistics over a set of frame-time samples in seconds.</summary>
    /// <remarks>
    /// The default value has a <see cref="Count"/> of zero and all-zero statistics, which is how an
    /// unavailable series is represented.
    /// </remarks>
    public readonly struct FrameTimeSummary : IEquatable<FrameTimeSummary>
    {
        /// <summary>Equality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(FrameTimeSummary left, FrameTimeSummary right)
        {
            return left.Equals(right);
        }

        /// <summary>Inequality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(FrameTimeSummary left, FrameTimeSummary right)
        {
            return !left.Equals(right);
        }

        /// <summary>Gets the number of samples the statistics were computed from.</summary>
        public int Count { get; }

        /// <summary>Gets the arithmetic mean frame time in seconds.</summary>
        public double MeanSeconds { get; }

        /// <summary>Gets the median frame time in seconds.</summary>
        public double MedianSeconds { get; }

        /// <summary>Gets the 99th-percentile frame time in seconds by the nearest-rank method.</summary>
        public double P99Seconds { get; }

        /// <summary>Gets the longest frame time in seconds.</summary>
        public double LongestSeconds { get; }

        internal FrameTimeSummary(
            int count,
            double meanSeconds,
            double medianSeconds,
            double p99Seconds,
            double longestSeconds
        )
        {
            Count = count;
            MeanSeconds = meanSeconds;
            MedianSeconds = medianSeconds;
            P99Seconds = p99Seconds;
            LongestSeconds = longestSeconds;
        }

        /// <summary>Computes summary statistics from frame-time samples in seconds.</summary>
        /// <param name="samplesSeconds">The frame-time samples in seconds.</param>
        /// <param name="summary">The computed summary, or <see langword="default"/> when creation fails.</param>
        /// <returns>
        /// <see langword="true"/> when the samples are non-empty and every sample is finite and
        /// non-negative.
        /// </returns>
        /// <remarks>
        /// The median averages the two middle values of the sorted samples when the count is even.
        /// The 99th percentile uses the nearest-rank method, so it is the sample at rank
        /// <c>ceil(0.99 * count)</c> in ascending order. The caller's span is never modified.
        /// </remarks>
        public static bool TryCreate(
            ReadOnlySpan<double> samplesSeconds,
            out FrameTimeSummary summary
        )
        {
            int count = samplesSeconds.Length;
            if (count == 0)
            {
                summary = default;
                return false;
            }
            double sum = 0d;
            foreach (double sample in samplesSeconds)
            {
                if (double.IsNaN(sample) || double.IsInfinity(sample) || sample < 0d)
                {
                    summary = default;
                    return false;
                }
                sum += sample;
            }
            double meanSeconds = sum / count;
            // Finite samples can still overflow the sum, so fall back to an incremental mean that stays finite.
            if (double.IsInfinity(meanSeconds))
            {
                meanSeconds = 0d;
                for (int index = 0; index < count; ++index)
                {
                    meanSeconds += (samplesSeconds[index] - meanSeconds) / (index + 1);
                }
            }
            double[] rented = ArrayPool<double>.Shared.Rent(count);
            try
            {
                samplesSeconds.CopyTo(new Span<double>(rented, 0, count));
                Array.Sort(rented, 0, count);
                double medianSeconds;
                int middleIndex = count / 2;
                if (count % 2 == 1)
                {
                    medianSeconds = rented[middleIndex];
                }
                else
                {
                    medianSeconds = rented[middleIndex - 1] * 0.5d + rented[middleIndex] * 0.5d;
                }
                long p99Rank = (99L * count + 99L) / 100L;
                int p99Index = (int)p99Rank - 1;
                if (p99Index < 0)
                {
                    p99Index = 0;
                }
                if (count - 1 < p99Index)
                {
                    p99Index = count - 1;
                }
                summary = new FrameTimeSummary(
                    count,
                    meanSeconds,
                    medianSeconds,
                    rented[p99Index],
                    rented[count - 1]
                );
                return true;
            }
            finally
            {
                ArrayPool<double>.Shared.Return(rented);
            }
        }

        /// <summary>Determines whether this summary equals another summary.</summary>
        /// <param name="other">The summary to compare with.</param>
        /// <returns><see langword="true"/> when every statistic matches exactly.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(FrameTimeSummary other)
        {
            return Count == other.Count
                && MeanSeconds.Equals(other.MeanSeconds)
                && MedianSeconds.Equals(other.MedianSeconds)
                && P99Seconds.Equals(other.P99Seconds)
                && LongestSeconds.Equals(other.LongestSeconds);
        }

        /// <summary>Determines whether a boxed value equals this summary.</summary>
        /// <param name="obj">The boxed value to compare with.</param>
        /// <returns><see langword="true"/> when the boxed value is an equal summary.</returns>
        public override bool Equals(object obj)
        {
            return obj is FrameTimeSummary other && Equals(other);
        }

        /// <summary>Returns a hash code derived from exactly the members <see cref="Equals(FrameTimeSummary)"/> compares.</summary>
        /// <returns>A hash code for this summary.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode()
        {
            return Objects.HashCode(Count, MeanSeconds, MedianSeconds, P99Seconds, LongestSeconds);
        }
    }
}
