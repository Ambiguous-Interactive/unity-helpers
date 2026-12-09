// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System.Runtime.CompilerServices;

    /// <summary>
    /// Checks whether a duration has passed between two caller-supplied clock samples, such as
    /// <c>Time.unscaledTimeAsDouble</c> readings, without rounding error from the subtraction.
    /// </summary>
    /// <remarks>
    /// Pass <see langword="float"/> samples such as <c>Time.unscaledTime</c> to the
    /// <see langword="double"/> overload, which widens them exactly; <see langword="int"/> and
    /// <see langword="long"/> samples bind to the <see langword="long"/> overload.
    /// The result is the exact comparison <c>currentTime - startedAt &gt;= duration</c> over the real
    /// numbers, so an elapsed time exactly equal to the duration counts as elapsed. Any NaN returns
    /// <see langword="false"/>. Infinities follow the extended real comparison:
    /// <c>+inf - finite &gt;= finite</c> and any defined elapsed time against a duration of
    /// <c>-inf</c> return <see langword="true"/>, a finite elapsed time against a duration of
    /// <c>+inf</c> returns <see langword="false"/>, and undefined forms such as <c>+inf - +inf</c>
    /// return <see langword="false"/>. A negative elapsed time, from a clock that went backwards,
    /// compares like any other value.
    /// </remarks>
    public static class ElapsedTime
    {
        /// <summary>Reports whether at least <paramref name="duration"/> separates two floating-point clock samples.</summary>
        /// <param name="startedAt">The clock sample taken when the wait began.</param>
        /// <param name="currentTime">The clock sample to test.</param>
        /// <param name="duration">The wait duration, in the same units as the samples.</param>
        /// <returns><see langword="true"/> when the exact elapsed time is at least <paramref name="duration"/>.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasElapsed(double startedAt, double currentTime, double duration)
        {
            double negatedStart = -startedAt;
            CompensatedTime.Sum(
                currentTime,
                negatedStart,
                out double elapsed,
                out double elapsedRemainder
            );
            if (
                !double.IsNaN(duration)
                && !elapsed.IsFinite()
                && startedAt.IsFinite()
                && currentTime.IsFinite()
            )
            {
                return OutOfRangeElapsedReaches(elapsed, duration);
            }
            return CompensatedTime.Reaches(
                elapsed,
                elapsedRemainder,
                duration,
                0d,
                inclusive: true
            );
        }

        /// <summary>Reports whether at least <paramref name="duration"/> separates two integer clock samples, such as ticks or frame counts.</summary>
        /// <param name="startedAt">The clock sample taken when the wait began.</param>
        /// <param name="currentTime">The clock sample to test.</param>
        /// <param name="duration">The wait duration, in the same units as the samples.</param>
        /// <returns><see langword="true"/> when the exact elapsed count is at least <paramref name="duration"/>, even when it exceeds the <see langword="long"/> range.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasElapsed(long startedAt, long currentTime, long duration)
        {
            // The distance between two longs always fits in a ulong, so compare magnitudes there.
            if (startedAt <= currentTime)
            {
                ulong elapsed = unchecked((ulong)currentTime - (ulong)startedAt);
                return duration <= 0 || (ulong)duration <= elapsed;
            }
            /*
                The clock went backwards: elapsed is -shortfall, which reaches only a duration at
                or below it. Negating long.MinValue wraps to itself, whose ulong value is 2^63.
            */
            ulong shortfall = unchecked((ulong)startedAt - (ulong)currentTime);
            return duration < 0 && shortfall <= unchecked((ulong)-duration);
        }

        private static bool OutOfRangeElapsedReaches(double overflowedElapsed, double duration)
        {
            return double.IsPositiveInfinity(overflowedElapsed)
                ? !double.IsPositiveInfinity(duration)
                : double.IsNegativeInfinity(duration);
        }
    }
}
