// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Runtime.CompilerServices;

    /// <summary>Frame-time summaries for the wall-clock, main-thread, render-thread and GPU series collected over one sampling window.</summary>
    /// <remarks>A series that was unavailable during the window is represented by a default summary with a zero count.</remarks>
    public readonly struct FrameBenchmarkReport : IEquatable<FrameBenchmarkReport>
    {
        /// <summary>Equality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator ==(FrameBenchmarkReport left, FrameBenchmarkReport right)
        {
            return left.Equals(right);
        }

        /// <summary>Inequality operator.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool operator !=(FrameBenchmarkReport left, FrameBenchmarkReport right)
        {
            return !left.Equals(right);
        }

        /// <summary>Gets the wall-clock frame-time summary.</summary>
        public FrameTimeSummary Wall { get; }

        /// <summary>Gets the main-thread frame-time summary.</summary>
        public FrameTimeSummary MainThread { get; }

        /// <summary>Gets the render-thread frame-time summary.</summary>
        public FrameTimeSummary RenderThread { get; }

        /// <summary>Gets the GPU frame-time summary.</summary>
        public FrameTimeSummary Gpu { get; }

        /// <summary>Gets the number of readings over 60 seconds rejected from each counter during the window.</summary>
        /// <remarks>Counts continue after storage fills. Missing and non-positive readings do not count.</remarks>
        public (long MainThread, long RenderThread, long Gpu) RejectedCounterSamples { get; }

        internal FrameBenchmarkReport(
            FrameTimeSummary wall,
            FrameTimeSummary mainThread,
            FrameTimeSummary renderThread,
            FrameTimeSummary gpu,
            (long MainThread, long RenderThread, long Gpu) rejectedCounterSamples
        )
        {
            Wall = wall;
            MainThread = mainThread;
            RenderThread = renderThread;
            Gpu = gpu;
            RejectedCounterSamples = rejectedCounterSamples;
        }

        /// <summary>Determines whether this report equals another report.</summary>
        /// <param name="other">The report to compare with.</param>
        /// <returns><see langword="true"/> when every series summary and rejection count matches exactly.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool Equals(FrameBenchmarkReport other)
        {
            return Wall.Equals(other.Wall)
                && MainThread.Equals(other.MainThread)
                && RenderThread.Equals(other.RenderThread)
                && Gpu.Equals(other.Gpu)
                && RejectedCounterSamples.Equals(other.RejectedCounterSamples);
        }

        /// <summary>Determines whether a boxed value equals this report.</summary>
        /// <param name="obj">The boxed value to compare with.</param>
        /// <returns><see langword="true"/> when the boxed value is an equal report.</returns>
        public override bool Equals(object obj)
        {
            return obj is FrameBenchmarkReport other && Equals(other);
        }

        /// <summary>Returns a hash code derived from exactly the members <see cref="Equals(FrameBenchmarkReport)"/> compares.</summary>
        /// <returns>A hash code for this report.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode()
        {
            return Objects.HashCode(Wall, MainThread, RenderThread, Gpu, RejectedCounterSamples);
        }
    }
}
