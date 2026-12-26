// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using UnityEngine;

    internal sealed class AutoRuntimeSingletonListener : MonoBehaviour
    {
        public bool usesTryGetInstance;
        public AutoRuntimeSingleton found;

        private void Awake()
        {
            if (!usesTryGetInstance)
            {
                found = AutoRuntimeSingleton.Instance;
            }
            else if (AutoRuntimeSingleton.TryGetInstance(out AutoRuntimeSingleton instance))
            {
                found = instance;
            }
        }
    }
}
