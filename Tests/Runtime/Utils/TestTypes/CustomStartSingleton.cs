// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// The fixture deliberately declares a shape Unity does not serialize.
#pragma warning disable WUH002

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using System;
    using WallstopStudios.UnityHelpers.Utils;

    internal sealed class CustomStartSingleton : RuntimeSingleton<CustomStartSingleton>
    {
        protected override bool Preserve => !stayInScene;

        public int startCallCount = 0;
        public bool stayInScene;
        public Action started;
        public Action beforeParentChange;
        public Action detached;

        public void RunStartForTesting()
        {
            Start();
        }

        protected override void Start()
        {
            base.Start();
            ++startCallCount;
            started?.Invoke();
        }

        private void OnBeforeTransformParentChanged()
        {
            beforeParentChange?.Invoke();
        }

        private void OnTransformParentChanged()
        {
            if (transform.parent == null)
            {
                detached?.Invoke();
            }
        }
    }
}
