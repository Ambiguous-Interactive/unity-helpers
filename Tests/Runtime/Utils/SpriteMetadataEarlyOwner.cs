// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using UnityEngine;

    [DefaultExecutionOrder(-1)]
    public sealed class SpriteMetadataEarlyOwner : MonoBehaviour
    {
        internal Action onNextAwake;
        internal Action onNextEnable;
        internal Action onNextDisable;

        private void Awake()
        {
            Action callback = onNextAwake;
            onNextAwake = null;
            callback?.Invoke();
        }

        private void OnEnable()
        {
            Action callback = onNextEnable;
            onNextEnable = null;
            callback?.Invoke();
        }

        private void OnDisable()
        {
            Action callback = onNextDisable;
            onNextDisable = null;
            callback?.Invoke();
        }
    }
}
