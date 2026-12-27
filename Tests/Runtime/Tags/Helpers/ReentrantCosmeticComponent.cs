// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags.Helpers
{
    using System;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tags;

    /// <summary>
    /// Cosmetic component whose apply and remove callbacks run a test-supplied hook, so a fixture
    /// can re-enter the handler, or throw, from the cosmetic phase of the effect lifecycle.
    /// </summary>
    public sealed class ReentrantCosmeticComponent : CosmeticEffectComponent
    {
        public static Action<ReentrantCosmeticComponent> EnableHook { get; set; }

        public static Action<ReentrantCosmeticComponent> ParentHook { get; set; }

        public static Action<GameObject> ApplyHook { get; set; }

        public static Action<GameObject> RemoveHook { get; set; }

        public static Action InstanceCheckHook { get; set; }

        public static Action CleanupCheckHook { get; set; }

        public static int AppliedCount { get; private set; }

        public static int RemovedCount { get; private set; }

        public int AppliedTargetCount => _appliedTargets.Count;

        public override bool RequiresInstance
        {
            get
            {
                InstanceCheckHook?.Invoke();
                return requireInstance;
            }
        }

        public override bool CleansUpSelf
        {
            get
            {
                CleanupCheckHook?.Invoke();
                return false;
            }
        }

        public bool requireInstance;

        public static void ResetForTests()
        {
            EnableHook = null;
            ParentHook = null;
            InstanceCheckHook = null;
            CleanupCheckHook = null;
            ApplyHook = null;
            RemoveHook = null;
            AppliedCount = 0;
            RemovedCount = 0;
        }

        public override void OnApplyEffect(GameObject target)
        {
            base.OnApplyEffect(target);
            ++AppliedCount;
            EffectLifecycleLog.Record(EffectLifecycleLog.CosmeticApplied);
            ApplyHook?.Invoke(target);
        }

        public override void OnRemoveEffect(GameObject target)
        {
            base.OnRemoveEffect(target);
            ++RemovedCount;
            EffectLifecycleLog.Record(EffectLifecycleLog.CosmeticRemoved);
            RemoveHook?.Invoke(target);
        }

        private void OnEnable()
        {
            EnableHook?.Invoke(this);
        }

        private void OnTransformParentChanged()
        {
            ParentHook?.Invoke(this);
        }
    }
}
