// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>
    /// Runtime tracking for a single <see cref="PeriodicEffectDefinition"/> instance.
    /// Maintains timing and execution counters for periodic ticks while an effect handle is active.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Each effect handle owns its own runtime states, so multiple handles can execute the same
    /// periodic definition independently (with unique timers and tick counts).
    /// </para>
    /// <para>
    /// Intervals are clamped to a minimum of 0.01 seconds. Finite timing retains the initial delay
    /// and cadence independently of absolute float clock precision. Refreshing the owning handle
    /// preserves the periodic phase; creating a new handle starts a new schedule.
    /// </para>
    /// </remarks>
    internal sealed class PeriodicEffectRuntimeState
    {
        private const long OrdinalLimbMask = (1L << 24) - 1L;
        private const double OrdinalMiddleScale = 1L << 24;
        private const double OrdinalHighScale = 1L << 48;

        /* Twice the largest relative error of a delay, an interval or a duration that was rounded to float. */
        private const double RoundingTolerance = 1d / (1L << 23);

        /* A tick this close to the end ran only when a frame happened to fall between the tick and the end. */
        private const double LongestEndWindow = 1d / 60d;
        private const double EndWindowPerInterval = 0.05d;

        /// <summary>
        /// Indicates whether the runtime has executed the maximum allowed ticks for the definition.
        /// </summary>
        internal bool IsComplete => 0 < definition.maxTicks && definition.maxTicks <= ExecutedTicks;

        /// <summary>
        /// The number of ticks that have successfully executed so far.
        /// </summary>
        internal int ExecutedTicks { get; set; }

        internal readonly PeriodicEffectDefinition definition;
        internal readonly float interval;

        internal long _scheduleOrdinal;

        private readonly float _initialDelay;
        private readonly double _origin;
        private readonly double _originRemainder;
        private readonly bool _usesNonfiniteTiming;
        private float _legacyNextTickTime;

        /// <summary>
        /// Creates runtime tracking for a periodic definition, clamping invalid authoring values.
        /// </summary>
        /// <param name="definition">The authoring data that describes cadence and modifications.</param>
        /// <param name="startTime">The current time (in seconds) to seed the next tick timestamp.</param>
        internal PeriodicEffectRuntimeState(PeriodicEffectDefinition definition, float startTime)
        {
            this.definition = definition;
            ExecutedTicks = 0;
            float clampedInterval = Mathf.Max(0.01f, definition.interval);
            interval = clampedInterval;
            float initialDelay = Mathf.Max(0f, definition.initialDelay);
            _initialDelay = initialDelay;
            _legacyNextTickTime = (float)((double)startTime + initialDelay);
            _usesNonfiniteTiming =
                !float.IsFinite(startTime)
                || !float.IsFinite(initialDelay)
                || !float.IsFinite(interval);
            TwoSum(startTime, initialDelay, out _origin, out _originRemainder);
        }

        private static void TwoSum(double left, double right, out double sum, out double remainder)
        {
            double total = left + right;
            double roundedRight = total - left;
            double error = (left - (total - roundedRight)) + (right - roundedRight);
            sum = total;
            remainder = error;
        }

        /// <summary>
        /// Attempts to advance the runtime to the next tick if the current time has passed the scheduled timestamp.
        /// </summary>
        /// <param name="currentTime">The current time (in seconds).</param>
        /// <returns><c>true</c> when a tick was consumed and <see cref="ExecutedTicks"/> incremented; otherwise, <c>false</c>.</returns>
        internal bool TryConsumeTick(float currentTime)
        {
            if (!IsNextTickDue(currentTime))
            {
                return false;
            }

            ConsumeTick();
            return true;
        }

        /// <summary>
        /// Indicates whether the schedule has reached the next tick and the tick limit allows it.
        /// </summary>
        /// <param name="currentTime">The current time (in seconds).</param>
        /// <returns><c>true</c> when <see cref="ConsumeTick"/> may run the next tick.</returns>
        internal bool IsNextTickDue(float currentTime)
        {
            if (IsComplete)
            {
                return false;
            }

            return _usesNonfiniteTiming || !float.IsFinite(currentTime)
                ? !(currentTime < _legacyNextTickTime)
                : IsTickDue(currentTime);
        }

        /// <summary>
        /// Indicates whether the next tick belongs to an effect that starts and lasts as given.
        /// </summary>
        /// <param name="startTime">The time (in seconds) at which the duration started.</param>
        /// <param name="duration">The duration (in seconds) of the owning effect.</param>
        /// <returns>
        /// <c>true</c> when the tick is due before the end, or at the end and it is the last one that
        /// <c>maxTicks</c> allows.
        /// </returns>
        /// <remarks>
        /// A tick is at the end when it is due less than 1/60 second and less than 5% of the interval before
        /// the end, such as the fourth tick of a 0.333 second interval in a 1 second effect. It is also at the
        /// end when the float clock has no value from the tick up to the end, so no frame could run it.
        /// </remarks>
        internal bool IsNextTickWithin(float startTime, float duration)
        {
            int maxTicks = definition.maxTicks;
            bool isLastAllowedTick = 0 < maxTicks && ExecutedTicks == maxTicks - 1;
            double endTime = (double)startTime + duration;
            if (_usesNonfiniteTiming || !double.IsFinite(endTime))
            {
                return _legacyNextTickTime < endTime
                    || (isLastAllowedTick && _legacyNextTickTime <= endTime);
            }

            double offset = (double)_scheduleOrdinal * interval;
            double untilEnd = endTime - _origin - _originRemainder - offset;
            /* Together with the window less than half an interval, so that at most one tick is at the end. */
            double tolerance = Math.Min(
                (_initialDelay + offset + Math.Abs((double)duration)) * RoundingTolerance,
                interval * 0.25d
            );
            if (untilEnd < -tolerance)
            {
                return false;
            }

            if (isLastAllowedTick)
            {
                return true;
            }

            double endWindow = Math.Min(LongestEndWindow, interval * EndWindowPerInterval);
            if (untilEnd <= Math.Max(endWindow, tolerance))
            {
                return false;
            }

            float roundedEnd = (float)endTime;
            float lastClockValue =
                roundedEnd < endTime ? roundedEnd : WallMath.BoundedFloat(roundedEnd, roundedEnd);
            return IsTickDue(lastClockValue);
        }

        /// <summary>
        /// Counts the next tick as executed and schedules the one after it.
        /// </summary>
        internal void ConsumeTick()
        {
            ++ExecutedTicks;
            ++_scheduleOrdinal;
            _legacyNextTickTime = (float)((double)_legacyNextTickTime + interval);
        }

        private bool IsTickDue(float currentTime)
        {
            TwoSum(currentTime, -_origin, out double elapsed, out double elapsedError);
            TwoSum(
                elapsed,
                -_originRemainder,
                out double adjustedElapsed,
                out double adjustmentError
            );
            TwoSum(
                adjustedElapsed,
                elapsedError + adjustmentError,
                out double elapsedHigh,
                out double elapsedLow
            );
            GetCadenceOffset(out double scheduledHigh, out double scheduledLow);
            if (elapsedHigh < scheduledHigh)
            {
                return false;
            }
            if (scheduledHigh < elapsedHigh)
            {
                return true;
            }
            return scheduledLow <= elapsedLow;
        }

        private void GetCadenceOffset(out double offset, out double remainder)
        {
            double ordinalHigh = _scheduleOrdinal >> 48;
            double ordinalMiddle = (_scheduleOrdinal >> 24) & OrdinalLimbMask;
            double ordinalLow = _scheduleOrdinal & OrdinalLimbMask;
            double highProduct = interval * ordinalHigh * OrdinalHighScale;
            double middleProduct = interval * ordinalMiddle * OrdinalMiddleScale;
            double lowProduct = interval * ordinalLow;
            TwoSum(highProduct, middleProduct, out double combined, out double combinationError);
            TwoSum(combined, lowProduct, out double total, out double additionError);
            TwoSum(
                total,
                combinationError + additionError,
                out double normalizedOffset,
                out double normalizedRemainder
            );
            offset = normalizedOffset;
            remainder = normalizedRemainder;
        }
    }
}
