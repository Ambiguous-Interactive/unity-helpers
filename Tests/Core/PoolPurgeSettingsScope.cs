// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Core
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Utils;

    public sealed class PoolPurgeSettingsScope : IDisposable
    {
        private readonly bool _enabled;
        private readonly float? _idleTimeoutSeconds;
        private readonly int _minRetainCount;
        private readonly int _warmRetainCount;
        private readonly int _maxPoolSize;
        private readonly float _bufferMultiplier;
        private readonly float _rollingWindowSeconds;
        private readonly float _hysteresisSeconds;
        private readonly float _spikeThresholdMultiplier;
        private readonly int _maxPurgesPerOperation;
        private readonly bool _sizeAwarePoliciesEnabled;
        private readonly int _largeObjectThresholdBytes;
        private readonly float _largeObjectBufferMultiplier;
        private readonly float _largeObjectIdleTimeoutMultiplier;
        private readonly int _largeObjectWarmRetainCount;
        private readonly bool _purgeOnLowMemory;
        private readonly bool _purgeOnAppBackground;
        private readonly bool _purgeOnSceneUnload;
        private readonly bool _pressureEnabled;
        private readonly bool _budgetEnabled;
        private readonly Dictionary<Type, PoolPurgeTypeOptions> _types;
        private readonly Dictionary<Type, PoolPurgeTypeOptions> _genericTypes;
        private readonly HashSet<Type> _disabled;
        private readonly Dictionary<Type, PoolPurgeTypeOptions> _settingsTypes;
        private readonly Dictionary<Type, PoolPurgeTypeOptions> _settingsGenericTypes;
        private readonly HashSet<Type> _settingsDisabled;
        private bool _disposed;

        public PoolPurgeSettingsScope()
        {
            lock (PoolPurgeSettings.ConfigLock)
            {
                _enabled = PoolPurgeSettings.GlobalEnabled;
                _idleTimeoutSeconds = PoolPurgeSettings.ConfiguredGlobalIdleTimeoutSeconds;
                _minRetainCount = PoolPurgeSettings.DefaultGlobalMinRetainCount;
                _warmRetainCount = PoolPurgeSettings.DefaultGlobalWarmRetainCount;
                _maxPoolSize = PoolPurgeSettings.DefaultGlobalMaxPoolSize;
                _bufferMultiplier = PoolPurgeSettings.DefaultGlobalBufferMultiplier;
                _rollingWindowSeconds = PoolPurgeSettings.DefaultGlobalRollingWindowSeconds;
                _hysteresisSeconds = PoolPurgeSettings.DefaultGlobalHysteresisSeconds;
                _spikeThresholdMultiplier = PoolPurgeSettings.DefaultGlobalSpikeThresholdMultiplier;
                _maxPurgesPerOperation = PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation;
                _sizeAwarePoliciesEnabled = PoolPurgeSettings.SizeAwarePoliciesEnabled;
                _largeObjectThresholdBytes = PoolPurgeSettings.LargeObjectThresholdBytes;
                _largeObjectBufferMultiplier = PoolPurgeSettings.LargeObjectBufferMultiplier;
                _largeObjectIdleTimeoutMultiplier =
                    PoolPurgeSettings.LargeObjectIdleTimeoutMultiplier;
                _largeObjectWarmRetainCount = PoolPurgeSettings.LargeObjectWarmRetainCount;
                _purgeOnLowMemory = PoolPurgeSettings.PurgeOnLowMemory;
                _purgeOnAppBackground = PoolPurgeSettings.PurgeOnAppBackground;
                _purgeOnSceneUnload = PoolPurgeSettings.PurgeOnSceneUnload;
                _pressureEnabled = MemoryPressureMonitor.Enabled;
                _budgetEnabled = GlobalPoolRegistry.BudgetEnforcementEnabled;
                _types = new(PoolPurgeSettings.TypeConfigurations);
                _genericTypes = new(PoolPurgeSettings.GenericTypeConfigurations);
                _disabled = new(PoolPurgeSettings.DisabledTypes);
                _settingsTypes = new(PoolPurgeSettings.SettingsTypeConfigurations);
                _settingsGenericTypes = new(PoolPurgeSettings.SettingsGenericTypeConfigurations);
                _settingsDisabled = new(PoolPurgeSettings.SettingsDisabledTypes);
            }
        }

        private static void RestoreTypes(
            Dictionary<Type, PoolPurgeTypeOptions> target,
            Dictionary<Type, PoolPurgeTypeOptions> original
        )
        {
            target.Clear();
            foreach (KeyValuePair<Type, PoolPurgeTypeOptions> entry in original)
            {
                target.Add(entry.Key, entry.Value);
            }
        }

        public void Dispose()
        {
            lock (PoolPurgeSettings.ConfigLock)
            {
                if (_disposed)
                {
                    return;
                }

                PoolPurgeSettings.GlobalEnabled = _enabled;
                PoolPurgeSettings.ConfiguredGlobalIdleTimeoutSeconds = _idleTimeoutSeconds;
                PoolPurgeSettings.DefaultGlobalMinRetainCount = _minRetainCount;
                PoolPurgeSettings.DefaultGlobalWarmRetainCount = _warmRetainCount;
                PoolPurgeSettings.DefaultGlobalMaxPoolSize = _maxPoolSize;
                PoolPurgeSettings.DefaultGlobalBufferMultiplier = _bufferMultiplier;
                PoolPurgeSettings.DefaultGlobalRollingWindowSeconds = _rollingWindowSeconds;
                PoolPurgeSettings.DefaultGlobalHysteresisSeconds = _hysteresisSeconds;
                PoolPurgeSettings.DefaultGlobalSpikeThresholdMultiplier = _spikeThresholdMultiplier;
                PoolPurgeSettings.DefaultGlobalMaxPurgesPerOperation = _maxPurgesPerOperation;
                PoolPurgeSettings.SizeAwarePoliciesEnabled = _sizeAwarePoliciesEnabled;
                PoolPurgeSettings.LargeObjectThresholdBytes = _largeObjectThresholdBytes;
                PoolPurgeSettings.LargeObjectBufferMultiplier = _largeObjectBufferMultiplier;
                PoolPurgeSettings.LargeObjectIdleTimeoutMultiplier =
                    _largeObjectIdleTimeoutMultiplier;
                PoolPurgeSettings.LargeObjectWarmRetainCount = _largeObjectWarmRetainCount;
                PoolPurgeSettings.PurgeOnLowMemory = _purgeOnLowMemory;
                PoolPurgeSettings.PurgeOnAppBackground = _purgeOnAppBackground;
                PoolPurgeSettings.PurgeOnSceneUnload = _purgeOnSceneUnload;
                RestoreTypes(PoolPurgeSettings.TypeConfigurations, _types);
                RestoreTypes(PoolPurgeSettings.GenericTypeConfigurations, _genericTypes);
                PoolPurgeSettings.DisabledTypes.Clear();
                PoolPurgeSettings.DisabledTypes.UnionWith(_disabled);
                RestoreTypes(PoolPurgeSettings.SettingsTypeConfigurations, _settingsTypes);
                RestoreTypes(
                    PoolPurgeSettings.SettingsGenericTypeConfigurations,
                    _settingsGenericTypes
                );
                PoolPurgeSettings.SettingsDisabledTypes.Clear();
                PoolPurgeSettings.SettingsDisabledTypes.UnionWith(_settingsDisabled);
                MemoryPressureMonitor.Enabled = _pressureEnabled;
                GlobalPoolRegistry.BudgetEnforcementEnabled = _budgetEnabled;
                _disposed = true;
            }
        }
    }
}
