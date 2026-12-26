// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using UnityEngine;

    internal sealed class AutoRuntimeSingletonListener : MonoBehaviour
    {
        public AutoRuntimeSingleton found;

        private void Awake()
        {
            found = AutoRuntimeSingleton.Instance;
        }
    }
}
