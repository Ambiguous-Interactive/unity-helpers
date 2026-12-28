// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
#if UNITY_EDITOR
    using System.Collections;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Tags.TestTypes;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class InactiveEffectCleanupTests : CommonTestBase
    {
        [UnityTest]
        public IEnumerator DestroyedInactiveTargetReleasesOnlyItsBehaviorClone()
        {
            return CheckCleanup(destroyTarget: true);
        }

        [UnityTest]
        public IEnumerator DestroyedInactiveHandlerReportsTheSurvivingTargetOnce()
        {
            return CheckCleanup(destroyTarget: false);
        }

        [UnityTest]
        public IEnumerator ReplacingBothInactiveHandlersKeepsTheOriginalTarget()
        {
            return CheckCleanup(destroyTarget: false, replaceHandlers: true);
        }

        [UnityTest]
        public IEnumerator DirectTagCleanupLeavesTheSurvivingOwnerAlone()
        {
            const string ownedTag = "Owned";
            GameObject source = NewGameObject(nameof(DirectTagCleanupLeavesTheSurvivingOwnerAlone));
            source.SetActive(false);
            TagHandler lost = Track(Object.Instantiate(source)).AddComponent<TagHandler>();
            TagHandler kept = Track(Object.Instantiate(source)).AddComponent<TagHandler>();
            AttributeEffect effect = CreateScriptableObject<AttributeEffect>();
            effect.effectTags.Add(ownedTag);
            EffectHandle direct = EffectHandle.CreateInstance(effect);
            lost.ForceApplyTags(direct);
            kept.ForceApplyTags(direct);
            Assert.IsTrue(lost.HasTag(ownedTag));
            Object.DestroyImmediate(lost.gameObject); // UNH-SUPPRESS UNH001: test a missing tag owner before Awake
            Assert.IsTrue(lost == null);

            for (int update = 0; update < 30 && lost.HasTag(ownedTag); ++update)
            {
                yield return null;
            }

            Assert.IsFalse(lost.HasTag(ownedTag));
            Assert.IsTrue(kept.HasTag(ownedTag));
            Assert.IsTrue(kept.ForceRemoveTags(direct));
            Assert.IsFalse(kept.HasTag(ownedTag));
        }

        private IEnumerator CheckCleanup(bool destroyTarget, bool replaceHandlers = false)
        {
            GameObject source = NewGameObject(nameof(InactiveEffectCleanupTests));
            source.SetActive(false);
            GameObject target = Track(Object.Instantiate(source));
            EffectHandler handler = target.AddComponent<EffectHandler>();
            TagHandler tags = target.GetComponent<TagHandler>();
            AttributeEffect effect = CreateScriptableObject<AttributeEffect>();
            effect.durationType = ModifierDurationType.Infinite;
            const string effectTag = "Applied";
            effect.effectTags.Add(effectTag);
            EditorCleanupBehavior template = CreateScriptableObject<EditorCleanupBehavior>();
            effect.behaviors.Add(template);
            int removals = 0;
            handler.OnEffectRemoved += _ => ++removals;
            EffectHandle? applied = handler.ApplyEffect(effect);
            Assert.IsTrue(applied.HasValue);
            Assert.IsTrue(applied.Value.IsActive);
            Assert.IsTrue(tags.HasTag(effectTag));
            EditorCleanupBehavior clone = Track(template.AppliedClone);
            Assert.IsTrue(clone != null);
            Assert.AreNotSame(template, clone);

            Object owner = destroyTarget ? (Object)target : handler;
            Object.DestroyImmediate(owner); // UNH-SUPPRESS: exercise editor cleanup without an OnDestroy callback.
            EffectHandle replacement = default;
            TagHandler replacementTags = null;
            if (replaceHandlers)
            {
                Object.DestroyImmediate(tags); // UNH-SUPPRESS UNH001: replace both handlers before the next editor update
                replacementTags = target.AddComponent<TagHandler>();
                EffectHandler replacementHandler = target.AddComponent<EffectHandler>();
                AttributeEffect other = CreateScriptableObject<AttributeEffect>();
                other.durationType = ModifierDurationType.Infinite;
                other.effectTags.Add(effectTag);
                replacement = replacementHandler.ApplyEffect(other).Value;
            }
            yield return WaitUntilDestroyed(clone);

            Assert.IsTrue(clone == null);
            Assert.IsTrue(template != null);
            Assert.IsFalse(applied.Value.IsActive);
            Assert.AreEqual(destroyTarget ? 0 : 1, template.RemovalCount);
            Assert.AreEqual(template.RemovalCount, removals);
            if (!destroyTarget)
            {
                Assert.AreSame(target, template.RemovalTarget);
                Assert.IsFalse(tags.HasTag(effectTag));
                if (replaceHandlers)
                {
                    Assert.IsTrue(replacement.IsActive);
                    Assert.IsTrue(replacementTags.HasTag(effectTag));
                    replacement.Remove();
                    Assert.IsFalse(replacementTags.HasTag(effectTag));
                }
            }
        }
    }
#endif
}
