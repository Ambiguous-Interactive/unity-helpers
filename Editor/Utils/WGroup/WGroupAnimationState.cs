// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Editor.Utils.WGroup
{
#if UNITY_EDITOR
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using UnityEditor.AnimatedValues;
    using UnityEditorInternal;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Editor.Settings;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Centralized animation state management for WGroup foldouts.
    /// Uses Unity's AnimBool for smooth expand/collapse transitions.
    /// </summary>
    internal static class WGroupAnimationState
    {
        /// <remarks>
        /// The key mixes a target instance id, so every inspected object a session touches adds an
        /// entry that nothing removes. Each value holds a <see cref="RequestRepaint"/> listener the
        /// clear path deliberately unsubscribes, so eviction has to do the same -- otherwise a
        /// dropped animation keeps repainting every view forever. A re-created animation starts at
        /// its target rather than resuming, so an eviction mid-tween SNAPS the foldout -- which
        /// needs the bound's worth of distinct keys touched inside one tween to reach, because the
        /// least recently used entry is by definition not the foldout being drawn.
        /// </remarks>
        internal const int MaxFoldoutAnimations = 256;

        internal static readonly Cache<(int Group, object Owner), AnimBool> FoldoutAnimations =
            CacheBuilder<(int Group, object Owner), AnimBool>
                .NewBuilder()
                .MaximumSize(MaxFoldoutAnimations)
                .InitialCapacity(16)
                .OnEviction(static (_, anim, _) => Unsubscribe(anim))
                .TransferOwnershipOnRemoval()
                .Build();

        // Opaque tokens distinguish Inspectors without retaining their dictionaries or targets.
        private static readonly ConditionalWeakTable<
            Dictionary<int, bool>,
            object
        > AnimationOwners = new();

        /// <summary>
        /// Gets or creates the shared animation for callers without an Inspector's foldout choices.
        /// The AnimBool is keyed by (Name, AnchorPropertyPath, targetInstanceId) hash.
        /// </summary>
        /// <param name="definition">The WGroup definition to get animation state for.</param>
        /// <param name="expanded">The current expanded state of the foldout.</param>
        /// <param name="targetInstanceId">The instance ID of the target object (0 if unknown).</param>
        /// <returns>The AnimBool instance for this definition, with target set to expanded.</returns>
        internal static AnimBool GetOrCreateAnim(
            WGroupDefinition definition,
            bool expanded,
            long targetInstanceId = 0
        )
        {
            int key = ComputeKey(definition, targetInstanceId);
            return GetOrCreateAnim(key, expanded, null);
        }

        internal static AnimBool GetOrCreateAnim(
            int key,
            bool expanded,
            Dictionary<int, bool> foldoutStates
        )
        {
            object owner =
                foldoutStates == null
                    ? null
                    : AnimationOwners.GetValue(foldoutStates, static _ => new object());
            (int Group, object Owner) animationKey = (key, owner);
            float speed = UnityHelpersSettings.GetWGroupFoldoutSpeed();

            if (!FoldoutAnimations.TryGet(animationKey, out AnimBool anim) || anim == null)
            {
                anim = new AnimBool(expanded) { speed = speed };
                anim.valueChanged.AddListener(RequestRepaint);
                FoldoutAnimations.Set(animationKey, anim);
            }

            anim.speed = speed;
            anim.target = expanded;
            return anim;
        }

        internal static void RemoveAnimation(int key, Dictionary<int, bool> foldoutStates)
        {
            if (
                foldoutStates != null
                && AnimationOwners.TryGetValue(foldoutStates, out object owner)
                && FoldoutAnimations.TryRemove((key, owner), out AnimBool anim)
            )
            {
                // Explicit removal transfers ownership and skips the eviction callback.
                Unsubscribe(anim);
            }
        }

        /// <summary>
        /// Gets the current fade progress for a WGroup foldout.
        /// </summary>
        /// <param name="definition">The WGroup definition.</param>
        /// <param name="expanded">The current expanded state.</param>
        /// <param name="targetInstanceId">The instance ID of the target object (0 if unknown).</param>
        /// <returns>
        /// A value between 0 and 1 representing the animation progress.
        /// Returns 0 or 1 immediately if tweening is disabled.
        /// </returns>
        internal static float GetFadeProgress(
            WGroupDefinition definition,
            bool expanded,
            long targetInstanceId = 0
        )
        {
            if (!UnityHelpersSettings.ShouldTweenWGroupFoldouts())
            {
                return expanded ? 1f : 0f;
            }

            AnimBool anim = GetOrCreateAnim(definition, expanded, targetInstanceId);
            return anim.faded;
        }

        internal static int ComputeKey(WGroupDefinition definition, long targetInstanceId)
        {
            return Objects.HashCode(
                definition.Name,
                definition.AnchorPropertyPath,
                targetInstanceId
            );
        }

        private static void Unsubscribe(AnimBool anim)
        {
            if (anim != null)
            {
                anim.valueChanged.RemoveListener(RequestRepaint);
            }
        }

        private static void RequestRepaint()
        {
            InternalEditorUtility.RepaintAllViews();
        }
    }
#endif
}
