// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
#if UNITY_EDITOR
    using UnityEditor;
#endif

    /// <summary>
    /// Non-generic registry to manage RuntimeSingleton cache resets and explicit instance clearing.
    /// This class exists to work around Unity 6.3's restriction on
    /// [RuntimeInitializeOnLoadMethod] in generic classes.
    /// </summary>
    internal static class RuntimeSingletonRegistry
    {
        internal static bool IsClearingInstances => _isClearingInstances;

        /* Tells instances of this play session from older ones, which can exist without a domain reload. */
        internal static int PlaySession { get; private set; } = 1;

        /* From the start of play mode until Unity begins to load the first scene. */
        internal static bool IsStartingUp { get; private set; }

        /* From then on until the objects of the first scene are awake. */
        internal static bool IsFirstSceneLoading { get; private set; }

        internal static bool _isApplicationQuitting;

        private static readonly Dictionary<Type, RuntimeSingletonRegistration> _registrations =
            new();

        private static readonly Queue<Action> _pendingClears = new();
        private static readonly HashSet<Action> _clearingActions = new();
        private static bool _isClearingInstances;
#if UNITY_EDITOR
        internal static bool _isEditorQuitting;
#endif

        internal static bool IsApplicationQuitting
        {
            get
            {
#if UNITY_EDITOR
                return _isApplicationQuitting && (Application.isPlaying || _isEditorQuitting);
#else
                return _isApplicationQuitting;
#endif
            }
        }

        static RuntimeSingletonRegistry()
        {
            SubscribeToLifecycleEvents();
        }

        /// <summary>
        /// Registers cache-reset, session-start and destructive-clear actions for a singleton type.
        /// </summary>
        internal static void Register(
            Type type,
            Action resetCacheAction,
            Action startPlaySessionAction,
            Action clearAction,
            Func<UnityEngine.Object> getCachedInstance,
            Func<UnityEngine.Object[]> findLiveInstances
        )
        {
            if (
                type == null
                || resetCacheAction == null
                || startPlaySessionAction == null
                || clearAction == null
                || getCachedInstance == null
                || findLiveInstances == null
            )
            {
                return;
            }

            lock (_registrations)
            {
                _registrations[type] = new RuntimeSingletonRegistration(
                    type,
                    resetCacheAction,
                    startPlaySessionAction,
                    clearAction,
                    getCachedInstance,
                    findLiveInstances
                );
            }
        }

        /// <summary>
        /// Forgets the instances of an earlier play session. Instances of this session stay.
        /// </summary>
        /// <remarks>
        /// SingletonAutoLoader calls this before it loads anything. An own
        /// <see cref="RuntimeInitializeOnLoadMethodAttribute"/> could run after the first loaders, because
        /// Unity does not define an order inside a load type.
        /// </remarks>
        internal static void StartPlaySession()
        {
            OnSubsystemRegistration();
            IsStartingUp = true;
            IsFirstSceneLoading = false;
            foreach (RuntimeSingletonRegistration registration in GetRegistrationsSnapshot())
            {
                try
                {
                    registration.startPlaySessionAction.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        /// <summary>
        /// Lets copies in the first scene replace the instances that exist so far.
        /// </summary>
        internal static void BeginFirstSceneLoad()
        {
            IsStartingUp = false;
            IsFirstSceneLoading = true;
        }

        internal static void EndFirstSceneLoad()
        {
            IsFirstSceneLoading = false;
        }

        internal static void EndPlaySession()
        {
            ++PlaySession;
        }

        internal static void OnSubsystemRegistration()
        {
            _isApplicationQuitting = false;
#if UNITY_EDITOR
            _isEditorQuitting = false;
#endif
            SubscribeToLifecycleEvents();
        }

        internal static void OnApplicationQuitting()
        {
            _isApplicationQuitting = true;
        }

        private static void SubscribeToLifecycleEvents()
        {
            Application.quitting -= OnApplicationQuitting;
            Application.quitting += OnApplicationQuitting;
#if UNITY_EDITOR
            EditorApplication.playModeStateChanged -= OnPlayModeStateChanged;
            EditorApplication.playModeStateChanged += OnPlayModeStateChanged;
            EditorApplication.quitting -= OnEditorQuitting;
            EditorApplication.quitting += OnEditorQuitting;
#endif
        }

#if UNITY_EDITOR
        private static void OnEditorQuitting()
        {
            _isEditorQuitting = true;
            _isApplicationQuitting = true;
        }

        private static void OnPlayModeStateChanged(PlayModeStateChange state)
        {
            if (
                state == PlayModeStateChange.EnteredEditMode
                || state == PlayModeStateChange.ExitingEditMode
            )
            {
                _isApplicationQuitting = false;
                _isEditorQuitting = false;
            }

            if (state == PlayModeStateChange.EnteredEditMode)
            {
                EndPlaySession();
            }
        }
#endif

        /// <summary>
        /// Resets every registered singleton cache without destroying live instances.
        /// </summary>
        internal static void ResetAllRegisteredCaches()
        {
            foreach (RuntimeSingletonRegistration registration in GetRegistrationsSnapshot())
            {
                try
                {
                    registration.resetCacheAction.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        /// <summary>
        /// Clears every registered <see cref="RuntimeSingleton{T}"/> instance.
        /// Available for explicit test, editor, and runtime cleanup.
        /// </summary>
        internal static void ClearAllRegisteredInstances()
        {
            foreach (RuntimeSingletonRegistration registration in GetRegistrationsSnapshot())
            {
                try
                {
                    registration.clearAction.Invoke();
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
        }

        internal static void ClearInstances(Action clearAction)
        {
            if (!_clearingActions.Add(clearAction))
            {
                return;
            }

            _pendingClears.Enqueue(clearAction);
            bool wasClearingInstances = _isClearingInstances;
            if (wasClearingInstances)
            {
                return;
            }

            _isClearingInstances = true;
            try
            {
                while (_pendingClears.TryDequeue(out Action pendingClear))
                {
                    try
                    {
                        // Nested clears can otherwise destroy an object or its parent while Unity is deactivating it.
                        pendingClear();
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                    finally
                    {
                        _clearingActions.Remove(pendingClear);
                    }
                }
            }
            finally
            {
                _isClearingInstances = wasClearingInstances;
            }
        }

        internal static RuntimeSingletonRegistration[] GetRegistrationsSnapshot()
        {
            lock (_registrations)
            {
                RuntimeSingletonRegistration[] registrations = new RuntimeSingletonRegistration[
                    _registrations.Count
                ];
                _registrations.Values.CopyTo(registrations, 0);
                return registrations;
            }
        }

        internal sealed class RuntimeSingletonRegistration
        {
            internal readonly Type type;
            internal readonly Action resetCacheAction;
            internal readonly Action startPlaySessionAction;
            internal readonly Action clearAction;
            internal readonly Func<UnityEngine.Object> getCachedInstance;
            internal readonly Func<UnityEngine.Object[]> findLiveInstances;

            internal RuntimeSingletonRegistration(
                Type type,
                Action resetCacheAction,
                Action startPlaySessionAction,
                Action clearAction,
                Func<UnityEngine.Object> getCachedInstance,
                Func<UnityEngine.Object[]> findLiveInstances
            )
            {
                this.type = type;
                this.resetCacheAction = resetCacheAction;
                this.startPlaySessionAction = startPlaySessionAction;
                this.clearAction = clearAction;
                this.getCachedInstance = getCachedInstance;
                this.findLiveInstances = findLiveInstances;
            }
        }
    }
}
