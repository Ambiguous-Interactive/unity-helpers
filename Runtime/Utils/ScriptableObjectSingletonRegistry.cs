// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>
    /// Non-generic registry to manage ScriptableObjectSingleton instance clearing.
    /// This class exists to work around Unity 6.3's restriction on
    /// [RuntimeInitializeOnLoadMethod] in generic classes.
    /// </summary>
    internal static class ScriptableObjectSingletonRegistry
    {
        internal static bool IsClearingInstances { get; private set; }

        private static readonly HashSet<Action> _clearActions = new();

        /// <summary>
        /// Registers a clear action for a singleton type.
        /// </summary>
        internal static void Register(Action clearAction)
        {
            if (clearAction == null)
            {
                return;
            }

            lock (_clearActions)
            {
                _clearActions.Add(clearAction);
            }
        }

        /// <summary>
        /// Removes a previously registered clear action.
        /// </summary>
        /// <param name="clearAction">The action to remove.</param>
        /// <returns><c>true</c> when the action was registered; otherwise, <c>false</c>.</returns>
        /// <remarks>
        /// The registry is process-wide and every entry is invoked whenever play mode starts, so anything
        /// that registers for a bounded lifetime -- a test, a tool that installs a singleton and
        /// tears it down again -- must be able to leave. Without this, such a caller silently adds
        /// work to every later start for the life of the domain.
        /// </remarks>
        internal static bool Unregister(Action clearAction)
        {
            if (clearAction == null)
            {
                return false;
            }

            lock (_clearActions)
            {
                return _clearActions.Remove(clearAction);
            }
        }

        /// <summary>
        /// Clears every registered singleton cache. SingletonAutoLoader calls this when play mode starts,
        /// before it loads anything.
        /// </summary>
        internal static void ClearAllInstances()
        {
            bool wasClearingInstances = IsClearingInstances;
            if (wasClearingInstances)
            {
                return;
            }

            IsClearingInstances = true;
            try
            {
                Action[] snapshot;
                lock (_clearActions)
                {
                    snapshot = new Action[_clearActions.Count];
                    _clearActions.CopyTo(snapshot, 0);
                }

                foreach (Action clearAction in snapshot)
                {
                    try
                    {
                        clearAction.Invoke();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
            }
            finally
            {
                IsClearingInstances = wasClearingInstances;
            }
        }
    }
}
