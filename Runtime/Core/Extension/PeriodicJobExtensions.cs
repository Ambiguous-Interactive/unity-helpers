// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections;
    using Unity.Profiling;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using Object = UnityEngine.Object;

    /// <summary>Runs named periodic work for the lifetime of a coroutine host.</summary>
    public static class PeriodicJobExtensions
    {
        /// <summary>Starts periodic work with a profiler marker and resilient failure reporting.</summary>
        /// <remarks>
        /// Uses scaled time and invokes at most once per frame, without catch-up ticks.
        /// Use <see cref="StartUnscaledPeriodicJob"/> for work that must continue while the game is paused.
        /// Nonpositive and nonfinite intervals run once per frame. Inactive GameObjects return null.
        /// The optional context names the work and receives its first failure report; the host owns its lifetime.
        /// Each job allocates on startup; scheduling and waits reuse that storage. Callback allocations are separate.
        /// </remarks>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the tick is null.</exception>
        public static Coroutine StartPeriodicJob(
            this MonoBehaviour owner,
            Action tick,
            float updateRate,
            bool useJitter = false,
            bool waitBefore = false,
            Object context = null
        )
        {
            return StartJob(
                owner,
                tick,
                updateRate,
                useJitter,
                waitBefore,
                context,
                useUnscaledTime: false
            );
        }

        /// <summary>Starts periodic work that keeps its interval while <c>Time.timeScale</c> is zero or slowed.</summary>
        /// <remarks>
        /// Uses <c>Time.unscaledTimeAsDouble</c> for the initial jitter, <paramref name="waitBefore"/> and every interval.
        /// Otherwise behaves like <see cref="StartPeriodicJob"/>: at most one tick per frame without catch-up,
        /// once per frame for nonpositive and nonfinite intervals, and null for inactive GameObjects.
        /// </remarks>
        /// <param name="owner">The component that hosts the job and owns its lifetime.</param>
        /// <param name="tick">The work to run.</param>
        /// <param name="updateRate">Interval in unscaled seconds.</param>
        /// <param name="useJitter">If true, adds one random initial delay of up to <paramref name="updateRate"/>.</param>
        /// <param name="waitBefore">If true, waits one interval before the first tick.</param>
        /// <param name="context">Names the work and receives its first failure report, or the owner when null.</param>
        /// <returns>The handle that stops the job, or null when the owner's GameObject is inactive.</returns>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the tick is null.</exception>
        /// <example>
        /// <code>
        /// // Refresh a pause menu four times per second while Time.timeScale is zero.
        /// _refresh = this.StartUnscaledPeriodicJob(RefreshMenu, 0.25f);
        /// </code>
        /// </example>
        public static Coroutine StartUnscaledPeriodicJob(
            this MonoBehaviour owner,
            Action tick,
            float updateRate,
            bool useJitter = false,
            bool waitBefore = false,
            Object context = null
        )
        {
            return StartJob(
                owner,
                tick,
                updateRate,
                useJitter,
                waitBefore,
                context,
                useUnscaledTime: true
            );
        }

        internal static IEnumerator CreateJobRoutine(
            Object reportingContext,
            Action tick,
            float updateRate,
            bool useJitter,
            bool waitBefore,
            bool useUnscaledTime
        )
        {
            ProfilerMarker marker = new(
                $"PeriodicJob.{reportingContext.GetType().Name}.{tick.Method.Name}"
            );
            return Helpers.FunctionAsCoroutine(
                reportingContext,
                () =>
                {
                    using (marker.Auto())
                    {
                        tick();
                    }
                },
                updateRate,
                useJitter,
                waitBefore,
                null,
                useUnscaledTime
            );
        }

        private static Coroutine StartJob(
            MonoBehaviour owner,
            Action tick,
            float updateRate,
            bool useJitter,
            bool waitBefore,
            Object context,
            bool useUnscaledTime
        )
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }
            if (tick == null)
            {
                throw new ArgumentNullException(nameof(tick));
            }
            if (!owner.gameObject.activeInHierarchy)
            {
                return null;
            }

            Object reportingContext = context != null ? context : owner;
            IEnumerator routine = CreateJobRoutine(
                reportingContext,
                tick,
                updateRate,
                useJitter,
                waitBefore,
                useUnscaledTime
            );
            return owner.StartCoroutine(routine);
        }
    }
}
