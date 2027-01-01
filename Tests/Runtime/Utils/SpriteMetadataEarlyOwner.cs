// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using UnityEngine;

    [DefaultExecutionOrder(-1)]
    public sealed class SpriteMetadataEarlyOwner : MonoBehaviour
    {
        internal Action OnNextAwake;
        internal Action OnNextEnable;
        internal Action OnNextDisable;

        private void Awake()
        {
            Action callback = OnNextAwake;
            OnNextAwake = null;
            callback?.Invoke();
        }

        private void OnEnable()
        {
            Action callback = OnNextEnable;
            OnNextEnable = null;
            callback?.Invoke();
        }

        private void OnDisable()
        {
            Action callback = OnNextDisable;
            OnNextDisable = null;
            callback?.Invoke();
        }
    }
}
