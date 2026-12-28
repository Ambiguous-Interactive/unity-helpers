// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags.Helpers
{
    using UnityEngine;

    /// <summary>Records native messages independently of effect callbacks.</summary>
    internal sealed class EffectLifetimeObserver : MonoBehaviour
    {
        internal int AwakeCount { get; private set; }

        internal int DestroyCount { get; private set; }

        private void Awake()
        {
            ++AwakeCount;
        }

        private void OnDestroy()
        {
            ++DestroyCount;
        }
    }
}
