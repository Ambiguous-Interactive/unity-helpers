// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>Keeps one-shot coroutine handles only while their callbacks are pending.</summary>
    public static class TrackedDelayExtensions
    {
        /// <summary>Schedules an action and tracks its pending handle in the supplied owner list.</summary>
        /// <remarks>Inactive GameObjects do nothing. Nonpositive and nonfinite delays resume on the next frame, even while scaled time is frozen.</remarks>
        /// <exception cref="ArgumentNullException">The owner is missing or destroyed, or the pending list or action is null.</exception>
        public static void ExecuteTrackedAfterDelay(
            this MonoBehaviour owner,
            List<Coroutine> pending,
            Action action,
            float delay
        )
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }
            if (pending == null)
            {
                throw new ArgumentNullException(nameof(pending));
            }
            if (action == null)
            {
                throw new ArgumentNullException(nameof(action));
            }
            owner.TryExecuteTrackedAfterDelay(pending, action, delay);
        }

        /// <summary>Attempts to schedule an action and removes its handle before invoking the callback.</summary>
        /// <remarks>
        /// Returns false for a missing owner, inactive GameObject, missing list or missing action.
        /// Rejected arguments create no callback state. Each scheduled call allocates an iterator and a coroutine handle.
        /// Nonpositive and nonfinite delays resume on the next frame, even while scaled time is frozen. Call StopTrackedDelays from owner teardown;
        /// stopping coroutines through other APIs does not remove their handles from the list.
        /// </remarks>
        public static bool TryExecuteTrackedAfterDelay(
            this MonoBehaviour owner,
            List<Coroutine> pending,
            Action action,
            float delay
        )
        {
            if (
                owner == null
                || pending == null
                || action == null
                || !owner.gameObject.activeInHierarchy
            )
            {
                return false;
            }

            TrackedDelay tracked = new(pending, action, delay);
            return tracked.Start(owner);
        }

        /// <summary>Forgets and stops the handles currently pending, preserving work scheduled during cancellation.</summary>
        /// <remarks>A missing or destroyed owner still clears the list; this operation is safe to repeat.</remarks>
        public static void StopTrackedDelays(this MonoBehaviour owner, List<Coroutine> pending)
        {
            if (pending == null)
            {
                return;
            }

            int count = pending.Count;
            if (count == 0 || owner == null)
            {
                pending.Clear();
                return;
            }

            using PooledArray<Coroutine> lease = SystemArrayPool<Coroutine>.Get(
                count,
                out Coroutine[] snapshot
            );
            pending.CopyTo(snapshot);
            pending.Clear();
            for (int index = 0; index < count; ++index)
            {
                Coroutine handle = snapshot[index];
                if (handle != null && owner != null)
                {
                    owner.StopCoroutine(handle);
                }
            }
        }

        // Keep the handle on the iterator so scheduling needs no extra callback or captured state.
        private sealed class TrackedDelay : IEnumerator
        {
            object IEnumerator.Current => null;

            private readonly List<Coroutine> _pending;
            private readonly float _delay;
            private Action _action;
            private Coroutine _handle;
            private float _startTime;
            private bool _waiting;

            internal TrackedDelay(List<Coroutine> pending, Action action, float delay)
            {
                _pending = pending;
                _action = action;
                _delay = 0f < delay && delay.IsFinite() ? delay : 0f;
            }

            internal bool Start(MonoBehaviour owner)
            {
                _handle = owner.StartCoroutine(this);
                if (_handle == null)
                {
                    return false;
                }

                _pending.Add(_handle);
                return true;
            }

            bool IEnumerator.MoveNext()
            {
                // StartCoroutine runs this first step before returning the handle, even for zero delay.
                if (!_waiting)
                {
                    _startTime = Time.time;
                    _waiting = true;
                    return true;
                }

                if (_action == null)
                {
                    return false;
                }

                if (!Helpers.HasEnoughTimePassed(_startTime, _delay))
                {
                    return true;
                }

                Action action = _action;
                _action = null;
                _pending.Remove(_handle);
                action();
                return false;
            }

            void IEnumerator.Reset()
            {
                throw new NotSupportedException();
            }
        }
    }
}
