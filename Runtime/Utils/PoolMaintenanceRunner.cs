// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using UnityEngine;

    [AddComponentMenu("")]
    internal sealed class PoolMaintenanceRunner : MonoBehaviour
    {
        // Share the existing player update. Lifecycle work is independent of pool policy.
        internal static event Action OnBeforeMaintenance;

        private static PoolMaintenanceRunner _instance;

        private float? _lastMaintenanceTime;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        internal static void Initialize()
        {
            if (_instance != null)
            {
                return;
            }
            GameObject owner = new GameObject(nameof(PoolMaintenanceRunner));
            owner.hideFlags = HideFlags.HideInHierarchy;
            DontDestroyOnLoad(owner);
            _instance = owner.AddComponent<PoolMaintenanceRunner>();
        }

        internal static void RequestPendingChecks()
        {
            if (OnBeforeMaintenance == null || _instance != null || !Application.isPlaying)
            {
                return;
            }

            // Defer creation until destruction has finished and recheck for a cancelled watch.
#if UNITY_EDITOR
            // A script reload during play can discard the captured Unity context.
            UnityEditor.EditorApplication.delayCall -= ResumePendingChecks;
            UnityEditor.EditorApplication.delayCall += ResumePendingChecks;
#endif
            Core.Helper.UnityMainThreadGuard.RunOnMainThread(ResumePendingChecks);
        }

        private static void ResumePendingChecks()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.delayCall -= ResumePendingChecks;
#endif
            if (
                OnBeforeMaintenance != null
                && Application.isPlaying
                && !RuntimeSingletonRegistry.IsApplicationQuitting
            )
            {
                Initialize();
            }
        }

        private void OnEnable()
        {
            // Script reload can clear the static reference while the runner survives.
            if (_instance == null)
            {
                _instance = this;
            }
        }

        private void OnDestroy()
        {
            if (ReferenceEquals(_instance, this))
            {
                _instance = null;
                RequestPendingChecks();
            }
        }

        private void Update()
        {
            OnBeforeMaintenance?.Invoke();
            if (!GlobalPoolRegistry.AutomaticMaintenanceEnabled)
            {
                return;
            }
            float now = Time.realtimeSinceStartup;
            if (
                _lastMaintenanceTime is float previous
                && now - previous < GlobalPoolRegistry.BudgetEnforcementIntervalSeconds
            )
            {
                return;
            }
            _lastMaintenanceTime = now;
            GlobalPoolRegistry.RunMaintenance();
        }
    }
}
