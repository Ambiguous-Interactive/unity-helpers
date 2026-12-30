// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Utils
{
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Tests.Core.TestTypes;
    using WallstopStudios.UnityHelpers.Utils;

    internal sealed class CallbackRuntimeSingleton : RuntimeSingleton<CallbackRuntimeSingleton>
    {
        protected override bool Preserve
        {
            get
            {
                if (clearOwnerOnPreserve)
                {
                    RuntimeCleanupSingleton.ClearInstance();
                }
                return true;
            }
        }

        [SiblingComponent]
        public SpriteRenderer requiredRenderer;

        public bool clearOwnerOnPreserve;
    }
}
