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
