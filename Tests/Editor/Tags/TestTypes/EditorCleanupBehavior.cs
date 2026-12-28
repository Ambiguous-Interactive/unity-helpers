// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags.TestTypes
{
#if UNITY_EDITOR
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tags;

    public sealed class EditorCleanupBehavior : EffectBehavior
    {
        internal EditorCleanupBehavior AppliedClone { get; private set; }
        internal int RemovalCount { get; private set; }
        internal GameObject RemovalTarget { get; private set; }

        public override void OnApply(EffectBehaviorContext context)
        {
            EditorCleanupBehavior template = (EditorCleanupBehavior)context.Effect.behaviors[0];
            template.AppliedClone = this;
        }

        public override void OnRemove(EffectBehaviorContext context)
        {
            EditorCleanupBehavior template = (EditorCleanupBehavior)context.Effect.behaviors[0];
            ++template.RemovalCount;
            template.RemovalTarget = context.Target;
        }
    }
#endif
}
