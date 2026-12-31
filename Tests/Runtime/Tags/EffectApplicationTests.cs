// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Attributes;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Helper;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;
    using WallstopStudios.UnityHelpers.Utils;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class EffectApplicationTests : TagsTestBase
    {
        private const string SharedTag = "Paused";
        private const float AuthoredSeconds = 9f;
        private const int CleanupUpdateLimit = 30;

        private static void AssertCount(TagHandler tags, int expected)
        {
            Assert.AreEqual(0 < expected, tags.TryGetTagCount(SharedTag, out int actual));
            Assert.AreEqual(expected, actual);
        }

        private static void AssertCosmeticInterruption(
            EffectHandler target,
            AttributeEffect effect,
            InvalidOperationException failure
        )
        {
            if (failure != null)
            {
                Assert.AreSame(
                    failure,
                    Assert.Throws<InvalidOperationException>(() =>
                        target.TryApplyEffect(effect, out _)
                    )
                );
                return;
            }

            EffectHandle interrupted = target.ApplyEffect(effect).Value;
            Assert.IsFalse(interrupted.IsActive);
        }

        private static void ResetCosmeticCounters()
        {
            ReentrantCosmeticComponent.ResetForTests();
            RecordingCosmeticComponent.ResetCounters();
            EffectLifecycleLog.ResetForTests();
        }

        [TestCase(false, false, false, false, TestName = "ReplaceCallback.SameDefinition")]
        [TestCase(true, true, false, false, TestName = "ReplaceCallback.SharedKeyTwoPriorHolds")]
        [TestCase(false, false, true, false, TestName = "ReplaceCallback.IndependentGroup")]
        [TestCase(false, false, false, true, TestName = "ReplaceCallback.GroupEmptied")]
        public void ReplacementKeepsTheApplicationMadeByARemovalCallback(
            bool sharedKey,
            bool twoPriorHolds,
            bool independent,
            bool releaseNested
        )
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateEffect("Original");
            effect.durationType = ModifierDurationType.Infinite;
            effect.stackingMode = EffectStackingMode.Stack;
            effect.effectTags.Add(SharedTag);
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    5f
                )
            );
            AttributeEffect incoming = effect;
            if (sharedKey || independent)
            {
                incoming = CreateEffect("Incoming");
                incoming.durationType = ModifierDurationType.Infinite;
                incoming.stackingMode = EffectStackingMode.Replace;
                incoming.effectTags.Add(SharedTag);
                incoming.modifications.Add(
                    new AttributeModification(
                        nameof(TestAttributesComponent.health),
                        ModificationAction.Addition,
                        7f
                    )
                );
                if (sharedKey)
                {
                    effect.stackGroup = EffectStackGroup.CustomKey;
                    incoming.stackGroup = EffectStackGroup.CustomKey;
                    effect.stackGroupKey = SharedTag;
                    incoming.stackGroupKey = SharedTag;
                }
            }

            EffectHandle first = handler.ApplyEffect(effect).Value;
            EffectHandle second = twoPriorHolds ? handler.ApplyEffect(effect).Value : default;
            AssertCount(tags, twoPriorHolds ? 2 : 1);
            Assert.AreEqual(twoPriorHolds ? 110f : 105f, stats.health.CurrentValue);
            effect.stackingMode = EffectStackingMode.Replace;
            int removed = 0;
            EffectHandle nested = default;
            void Reapply(EffectHandle _)
            {
                ++removed;
                if (removed != 1)
                {
                    return;
                }

                nested = handler.ApplyEffect(incoming).Value;
                if (releaseNested)
                {
                    nested.Remove();
                }
            }

            handler.OnEffectRemoved += Reapply;
            bool accepted;
            EffectHandle outer;
            try
            {
                accepted = handler.TryApplyEffect(effect, out outer);
            }
            finally
            {
                handler.OnEffectRemoved -= Reapply;
            }

            Assert.IsFalse(first.IsActive);
            Assert.IsFalse(second.IsActive);
            Assert.AreEqual(twoPriorHolds || releaseNested ? 2 : 1, removed);
            Assert.AreEqual(independent || releaseNested, accepted);
            Assert.AreEqual(accepted, outer.IsActive);
            Assert.AreEqual(!releaseNested, nested.IsActive);
            if (!accepted)
            {
                Assert.IsTrue(default(EffectHandle).Equals(outer));
            }

            int expectedHolds = independent ? 2 : 1;
            Assert.AreEqual(expectedHolds, handler.GetActiveEffects().Count);
            AssertCount(tags, expectedHolds);
            Assert.AreEqual(
                independent ? 112f
                    : sharedKey ? 107f
                    : 105f,
                stats.health.CurrentValue
            );
            outer.Remove();
            nested.Remove();
            AssertCount(tags, 0);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.IsEmpty(handler.GetActiveEffects());
        }

        [Test]
        public void ReplacementStopsWhenEveryRemovalReappliesTheEffect()
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateEffect("AlwaysReplace");
            effect.durationType = ModifierDurationType.Infinite;
            effect.stackingMode = EffectStackingMode.Replace;
            effect.effectTags.Add(SharedTag);
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    5f
                )
            );

            int applications = 0;
            int removals = 0;
            handler.OnEffectApplied += _ => ++applications;
            EffectHandle current = handler.ApplyEffect(effect).Value;
            void Reapply(EffectHandle removed)
            {
                ++removals;
                Assert.LessOrEqual(removals, 2);
                Assert.IsTrue(current.Equals(removed));
                Assert.IsFalse(removed.IsActive);
                Assert.IsEmpty(handler.GetActiveEffects());
                AssertCount(tags, 0);
                Assert.AreEqual(100f, stats.health.CurrentValue);
                current = handler.ApplyEffect(effect).Value;
            }

            handler.OnEffectRemoved += Reapply;
            try
            {
                for (int attempt = 1; attempt <= 2; ++attempt)
                {
                    EffectHandle prior = current;
                    Assert.IsFalse(handler.TryApplyEffect(effect, out EffectHandle superseded));
                    Assert.IsTrue(default(EffectHandle).Equals(superseded));
                    Assert.IsFalse(prior.IsActive);
                    Assert.AreEqual(attempt, removals);
                    Assert.AreEqual(attempt + 1, applications);
                    Assert.IsTrue(current.IsActive);
                    CollectionAssert.AreEqual(new[] { current }, handler.GetActiveEffects());
                    CollectionAssert.AreEqual(new[] { current }, tags.GetHandlesWithTag(SharedTag));
                    AssertCount(tags, 1);
                    Assert.AreEqual(105f, stats.health.CurrentValue);
                }
            }
            finally
            {
                handler.OnEffectRemoved -= Reapply;
            }

            current.Remove();
            AssertCount(tags, 0);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.IsEmpty(handler.GetActiveEffects());
        }

        [Test]
        public void SharedDefinitionCopiesTagsAndExpiresIndependentHolds()
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            List<string> source = new() { SharedTag, " Extra ", SharedTag };
            AttributeEffect definition = handler.CreateTransientEffect(
                "Pause",
                ModifierDurationType.Duration,
                source,
                EffectStackingMode.Stack,
                duration: AuthoredSeconds
            );
            source.Clear();
            Assert.IsTrue(definition != null);
            Assert.AreEqual(HideFlags.HideAndDontSave, definition.hideFlags);
            Assert.AreEqual("Pause", definition.name);
            Assert.AreEqual(0, definition.maximumStacks);

            float start = Time.time;
            EffectHandle shortHold = handler.gameObject.ApplyEffect(definition, 1f).Value;
            Assert.IsTrue(tags.TryApplyEffect(definition, 5f, out EffectHandle longHold));
            Assert.AreSame(definition, shortHold.effect);
            Assert.AreSame(definition, longHold.effect);
            Assert.IsFalse(shortHold.Equals(longHold));
            Assert.AreEqual(AuthoredSeconds, definition.duration);
            Assert.IsTrue(tags.HasTag(" Extra "));
            AssertCount(tags, 4);
            Assert.IsTrue(handler.TryGetRemainingDuration(shortHold, out float first));
            Assert.IsTrue(handler.TryGetRemainingDuration(longHold, out float second));
            Assert.AreEqual(1f, first);
            Assert.AreEqual(5f, second);
            handler.ProcessEffectExpirations(start + 1.25f);
            Assert.IsFalse(shortHold.IsActive);
            shortHold.Dispose();
            Assert.IsTrue(longHold.IsActive);
            AssertCount(tags, 2);
            handler.ProcessEffectExpirations(start + 4.75f);
            Assert.IsTrue(longHold.IsActive);
            handler.ProcessEffectExpirations(start + 5.25f);
            longHold.Remove();
            Assert.IsFalse(longHold.IsActive);
            AssertCount(tags, 0);
        }

        [TestCase(
            EffectStackingMode.Refresh,
            true,
            5f,
            TestName = "TimedReapplication.Refresh.ReusesAndRestarts"
        )]
        [TestCase(
            EffectStackingMode.Refresh,
            false,
            1f,
            TestName = "TimedReapplication.Refresh.HonorsDisabledReset"
        )]
        [TestCase(
            EffectStackingMode.Ignore,
            true,
            1f,
            TestName = "TimedReapplication.Ignore.KeepsTimer"
        )]
        [TestCase(
            EffectStackingMode.Replace,
            true,
            5f,
            TestName = "TimedReapplication.Replace.DetachesOldHandle"
        )]
        [TestCase(
            EffectStackingMode.Stack,
            true,
            5f,
            TestName = "TimedReapplication.Stack.KeepsBothTimers"
        )]
        public void TimedReapplicationFollowsStackingPolicy(
            EffectStackingMode mode,
            bool reset,
            float expected
        )
        {
            EffectHandler handler = CreateHandler();
            AttributeEffect effect = CreateEffect("Timed", definition =>
            {
                definition.stackingMode = mode;
                definition.duration = AuthoredSeconds;
                definition.resetDurationOnReapplication = reset;
            });
            EffectHandle first = handler.ApplyEffect(effect, 1f).Value;
            Assert.IsTrue(handler.TryApplyEffect(effect, 5f, out EffectHandle second));
            Assert.AreEqual(
                mode is EffectStackingMode.Refresh or EffectStackingMode.Ignore,
                first.Equals(second)
            );
            Assert.AreEqual(mode != EffectStackingMode.Replace, first.IsActive);
            Assert.AreEqual(
                mode == EffectStackingMode.Stack ? 2 : 1,
                handler.GetEffectStackCount(effect)
            );
            Assert.IsTrue(handler.TryGetRemainingDuration(second, out float remaining));
            Assert.AreEqual(expected, remaining);
            Assert.AreEqual(AuthoredSeconds, effect.duration);

            Assert.AreEqual(reset, handler.RefreshEffect(second, false, 20f));
            Assert.IsTrue(handler.RefreshEffect(second, true, 30f));
            Assert.IsTrue(handler.TryGetRemainingDuration(second, 30f, out float afterRefresh));
            Assert.AreEqual(expected, afterRefresh);
            handler.ProcessEffectExpirations(30f + expected);
            Assert.IsFalse(second.IsActive);
        }

        [Test]
        public void ExplicitRefreshKeepsOverrideAndNewDefaultApplicationUsesAuthoredSeconds()
        {
            EffectHandler handler = CreateHandler();
            AttributeEffect effect = CreateEffect("Reusable", definition =>
                definition.resetDurationOnReapplication = true
            );
            EffectHandle hold = handler.ApplyEffectAtTime(effect, 10f, 3f).Value;
            effect.duration = AuthoredSeconds;
            Assert.IsTrue(hold.Equals(handler.EnsureHandle(effect, true, 12f).Value));
            Assert.IsTrue(handler.TryGetRemainingDuration(hold, 12f, out float retained));
            Assert.AreEqual(3f, retained);
            Assert.IsTrue(hold.Equals(handler.ApplyEffectAtTime(effect, 14f).Value));
            Assert.IsTrue(handler.TryGetRemainingDuration(hold, 14f, out float fromAsset));
            Assert.AreEqual(AuthoredSeconds, fromAsset);
            effect.duration = 4f;
            Assert.IsTrue(handler.RefreshEffect(hold, false, 15f));
            Assert.IsTrue(handler.TryGetRemainingDuration(hold, 15f, out float updated));
            Assert.AreEqual(4f, updated);
        }

        [Test]
        public void PerApplicationTimerAlsoLimitsThePeriodicSchedule()
        {
            EffectHandler handler = CreateHandler();
            AttributeEffect effect = CreateEffect("Interval", definition =>
            {
                definition.stackingMode = EffectStackingMode.Stack;
                definition.duration = AuthoredSeconds;
                definition.periodicEffects.Add(
                    new PeriodicEffectDefinition { interval = 0.5f, initialDelay = 0.25f }
                );
            });
            EffectHandle first = handler.ApplyEffectAtTime(effect, 10f, 1.5f).Value;
            EffectHandle second = handler.ApplyEffectAtTime(effect, 10f, 2.5f).Value;
            Assert.AreEqual(8, handler.ProcessPeriodicEffects(15f, 5f));
            handler.ProcessEffectExpirations(15f);
            Assert.IsFalse(first.IsActive);
            Assert.IsFalse(second.IsActive);
        }

        [Test]
        public void InstantChangeAndRefusedStackHaveDifferentResults()
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect instant = handler.CreateTransientEffect(
                "Flash",
                ModifierDurationType.Instant,
                new[] { SharedTag }
            );
            Assert.IsTrue(handler.gameObject.TryApplyEffect(instant, out EffectHandle none));
            Assert.IsTrue(none.Equals(default(EffectHandle)));
            none.Dispose();
            Assert.IsFalse(none.IsActive);
            Assert.IsFalse(handler.ApplyEffect(instant).HasValue);
            AssertCount(tags, 2);

            AttributeEffect effect = handler.CreateTransientEffect(
                "Capped",
                ModifierDurationType.Infinite,
                new[] { SharedTag },
                EffectStackingMode.Stack,
                maximumStacks: 1
            );
            Assert.IsTrue(handler.TryApplyEffect(effect, out EffectHandle first));
            EffectHandle replacement = default;
            handler.OnEffectRemoved += removed =>
            {
                if (removed.Equals(first))
                {
                    replacement = handler.ApplyEffect(effect).Value;
                }
            };
            ExpectWallstopLog(
                LogType.Warning,
                new Regex("made no progress because a removal callback re-applied it")
            );
            Assert.IsFalse(handler.TryApplyEffect(effect, out EffectHandle refused));
            Assert.IsTrue(refused.Equals(default(EffectHandle)));
            Assert.IsFalse(first.IsActive);
            Assert.IsTrue(replacement.IsActive);
            AssertCount(tags, 3);
            replacement.Remove();
            AssertCount(tags, 2);
        }

        [Test]
        public void InvalidRequestsReturnNoHandleAndLeaveTheTargetAlone()
        {
            GameObject target = CreateTrackedGameObject("Bare");
            AttributeEffect timed = CreateEffect("Timed");
            Object missing = null;
            Assert.IsFalse(missing.TryApplyEffect(timed, out EffectHandle absent));
            Assert.IsFalse(absent.IsActive);
            Assert.IsFalse(target.TryApplyEffect(null, out EffectHandle invalid));
            Assert.IsTrue(invalid.Equals(default(EffectHandle)));
            foreach (
                float seconds in new[]
                {
                    float.NaN,
                    float.PositiveInfinity,
                    float.NegativeInfinity,
                    -1f,
                }
            )
            {
                Assert.IsFalse(target.TryApplyEffect(timed, seconds, out EffectHandle refused));
                Assert.IsTrue(refused.Equals(default(EffectHandle)));
                Assert.IsFalse(target.ApplyEffect(timed, seconds).HasValue);
            }
            timed.durationType = ModifierDurationType.Instant;
            timed.effectTags.Add(SharedTag);
            Assert.IsFalse(target.TryApplyEffect(timed, 1f, out _));
            timed.durationType = ModifierDurationType.Infinite;
            Assert.IsFalse(target.ApplyEffect(timed, 1f).HasValue);
            Assert.IsFalse(target.TryGetComponent<EffectHandler>(out _));
            timed.durationType = ModifierDurationType.Duration;
            Assert.IsTrue(target.TryApplyEffect(timed, 0f, out EffectHandle zero));
            Assert.IsTrue(zero.IsActive);
            target.GetComponent<EffectHandler>().ProcessEffectExpirations(Time.time);
            Assert.IsFalse(zero.IsActive);
        }

        [Test]
        public void CopiesAndTagLookupsReleaseExactlyOnceEvenInsideRemoval()
        {
            EffectHandler handler = CreateHandler();
            EffectHandler other = CreateHandler();
            AttributeEffect effect = CreateEffect("Copy", definition =>
                definition.effectTags.Add(SharedTag)
            );
            EffectHandle first = handler.ApplyEffect(effect).Value;
            EffectHandle second = other.ApplyEffect(effect).Value;
            EffectHandle copy = handler.GetHandlesWithTag(SharedTag)[0];
            EffectHandle detached = EffectHandle.CreateInstance(effect);
            detached.Remove();
            Assert.IsFalse(detached.IsActive);
            other.RemoveEffect(copy);
            Assert.IsFalse(other.IsHandleActive(copy));
            Assert.IsFalse(other.TryGetRemainingDuration(copy, out _));
            Assert.IsFalse(other.RefreshEffect(copy, true));
            Assert.IsTrue(handler.IsHandleActive(first));
            Assert.IsTrue(first.IsActive);
            int removals = 0;
            bool activeDuringRemoval = true;
            EffectHandle replacement = default;
            handler.OnEffectRemoved += removed =>
            {
                ++removals;
                if (removed.Equals(first))
                {
                    activeDuringRemoval = removed.IsActive;
                    removed.Dispose();
                    copy.Remove();
                    replacement = handler.ApplyEffect(effect).Value;
                }
            };
            using (EffectHandle scope = copy)
            {
                Assert.IsTrue(scope.IsActive);
            }
            copy.Dispose();
            first.Remove();
            Assert.AreEqual(1, removals);
            Assert.IsFalse(activeDuringRemoval);
            Assert.IsFalse(first.IsActive);
            Assert.IsTrue(replacement.IsActive);
            Assert.IsTrue(second.IsActive);
            replacement.Dispose();
            Assert.AreEqual(2, removals);
        }

        [TestCase(false, TestName = "EffectDestruction.ReapplyDuringRemoval.KeepsOtherTagCounts")]
        [TestCase(true, TestName = "EffectDestruction.DestroyDuringReplace.KeepsOtherTagCounts")]
        public void DestroyingOnlyTheHandlerCannotStrandAnApplication(bool replace)
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            tags.ApplyTag(SharedTag);
            tags.ApplyTag("Unrelated");
            AttributeEffect effect = CreateEffect("Removing", definition =>
            {
                definition.stackingMode = replace
                    ? EffectStackingMode.Replace
                    : EffectStackingMode.Stack;
                definition.effectTags.Add(SharedTag);
            });
            EffectHandle old = handler.ApplyEffect(effect).Value;
            AssertCount(tags, 2);
            int removedCount = 0;
            EffectHandle? attempted = null;
            handler.OnEffectRemoved += removed =>
            {
                ++removedCount;
                if (replace)
                {
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: replacement destroys its target inside the callback
                }
                else
                {
                    attempted = handler.ApplyEffect(effect);
                }
            };
            if (replace)
            {
                attempted = handler.ApplyEffect(effect);
            }
            else
            {
                Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: observe a surviving sibling when only the handler is destroyed
            }
            Assert.IsTrue(handler == null);
            Assert.AreEqual(1, removedCount);
            Assert.IsFalse(attempted.HasValue);
            old.Dispose();
            Assert.IsFalse(old.IsActive);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 1);
            Assert.IsTrue(tags.HasTag("Unrelated"));
        }

        [UnityTest]
        public IEnumerator DestroyingTheDefinitionOwnerReleasesEveryTargetBeforeTheAsset()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler first = CreateHandler();
            EffectHandler second = CreateHandler();
            AttributeEffect effect = owner.CreateTransientEffect(
                "Shared",
                ModifierDurationType.Infinite,
                new[] { SharedTag }
            );
            AttributeEffect authored = CreateEffect("Survivor", definition =>
                definition.effectTags.Add(SharedTag)
            );
            EffectHandle own = owner.ApplyEffect(effect).Value;
            EffectHandle remote = first.ApplyEffect(effect).Value;
            EffectHandle other = second.ApplyEffect(effect).Value;
            EffectHandle survivor = first.ApplyEffect(authored).Value;
            int removals = 0;
            bool reapplied = false;
            bool definitionAlive = true;
            void Observe(EffectHandle removed)
            {
                if (removed.effect != effect)
                {
                    return;
                }
                ++removals;
                definitionAlive = definitionAlive && effect != null;
                removed.Dispose();
                reapplied = second.TryApplyEffect(effect, out _) || reapplied;
            }

            owner.OnEffectRemoved += Observe;
            first.OnEffectRemoved += Observe;
            second.OnEffectRemoved += Observe;
            Object.DestroyImmediate(owner.gameObject); // UNH-SUPPRESS UNH001: destroying the owner must also end remote applications
            Assert.IsFalse(own.IsActive);
            Assert.IsFalse(remote.IsActive);
            Assert.IsFalse(other.IsActive);
            Assert.IsTrue(survivor.IsActive);
            Assert.AreEqual(3, removals);
            Assert.IsTrue(definitionAlive);
            Assert.IsFalse(reapplied);
            Assert.IsFalse(first.TryApplyEffect(effect, out _));
            AssertCount(first.GetComponent<TagHandler>(), 1);
            AssertCount(second.GetComponent<TagHandler>(), 0);
            remote.Remove();
            other.Dispose();
            yield return WaitUntilDestroyed(effect);
            Assert.IsTrue(effect == null);
            Assert.IsTrue(authored != null);
            survivor.Remove();
        }

        [Test]
        public void TargetDestructionInvalidatesCopiesWithoutDestroyingTheSharedDefinition()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect shared = owner.CreateTransientEffect(
                "Shared",
                ModifierDurationType.Infinite,
                null
            );
            EffectHandle token = target.ApplyEffect(shared).Value;
            EffectHandle copy = token;
            Object.DestroyImmediate(target.gameObject); // UNH-SUPPRESS UNH001: disposal after target destruction is the subject
            copy.Remove();
            token.Dispose();
            Assert.IsFalse(copy.IsActive);
            Assert.IsTrue(shared != null);
            Assert.IsTrue(owner.TryApplyEffect(shared, out EffectHandle next));
            next.Dispose();
        }

        [Test]
        public void FailedTransientApplicationUnwindsItsOwnershipBeforeRetry()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect effect = owner.CreateTransientEffect(
                "Rollback",
                ModifierDurationType.Infinite,
                new[] { SharedTag }
            );
            int removedCount = 0;
            EffectHandle failed = default;
            void Fail(EffectHandle handle)
            {
                failed = handle;
                throw new InvalidOperationException("application failure");
            }
            target.OnEffectRemoved += _ => ++removedCount;
            target.OnEffectApplied += Fail;
            Assert.Throws<InvalidOperationException>(() => target.TryApplyEffect(effect, out _));
            Assert.IsFalse(failed.IsActive);
            AssertCount(target.GetComponent<TagHandler>(), 0);
            target.OnEffectApplied -= Fail;
            Assert.IsTrue(target.TryApplyEffect(effect, out EffectHandle success));
            failed.Remove();
            Assert.IsTrue(success.IsActive);
            success.Remove();
            Assert.AreEqual(2, removedCount);
        }

        [Test]
        public void TransientDefinitionsRequireValidDataAndAnAwakenedOwnerAndTarget()
        {
            EffectHandler owner = CreateHandler();
            GameObject inactive = CreateTrackedGameObject("Inactive");
            inactive.SetActive(false);
            EffectHandler target = inactive.AddComponent<EffectHandler>();
            const ModifierDurationType timed = ModifierDurationType.Duration;
            Assert.IsTrue(target.CreateTransientEffect("BeforeAwake", timed, null) == null);
            Assert.IsTrue(owner.CreateTransientEffect(" ", timed, null) == null);
            Assert.IsTrue(
                owner.CreateTransientEffect("Unknown", (ModifierDurationType)999, null) == null
            );
            Assert.IsTrue(
                owner.CreateTransientEffect("Unknown", timed, null, (EffectStackingMode)999) == null
            );
            Assert.IsTrue(
                owner.CreateTransientEffect("Negative", timed, null, maximumStacks: -1) == null
            );
            Assert.IsTrue(
                owner.CreateTransientEffect("Invalid", timed, null, duration: float.NaN) == null
            );

            IEnumerable<string> FailingTags()
            {
                yield return SharedTag;
                throw new InvalidOperationException("tag source failed");
            }

            Assert.Throws<InvalidOperationException>(() =>
                owner.CreateTransientEffect("Partial", timed, FailingTags())
            );
            AttributeEffect valid = owner.CreateTransientEffect(
                "Valid",
                timed,
                null,
                duration: AuthoredSeconds
            );
            Assert.IsFalse(target.TryApplyEffect(valid, out _));
            inactive.SetActive(true);
            Assert.IsTrue(target.TryApplyEffect(valid, out EffectHandle hold));
            Assert.IsTrue(target.TryGetRemainingDuration(hold, out float remaining));
            Assert.AreEqual(AuthoredSeconds, remaining);
            inactive.SetActive(false);
            Assert.IsTrue(hold.IsActive);
            hold.Remove();
            Assert.IsFalse(hold.IsActive);
        }

        [TestCase(
            EffectStackingMode.Replace,
            TestName = "OwnerDestroyedDuringEviction.Replace.StopsApplication"
        )]
        [TestCase(
            EffectStackingMode.Stack,
            TestName = "OwnerDestroyedDuringEviction.Stack.StopsApplication"
        )]
        public void EvictionStopsWhenItsCallbackDestroysTheDefinitionOwner(
            EffectStackingMode policy
        )
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect effect = owner.CreateTransientEffect(
                "Eviction",
                ModifierDurationType.Duration,
                new[] { SharedTag },
                policy,
                maximumStacks: 1
            );
            TagHandler tags = target.GetComponent<TagHandler>();
            tags.ApplyTag(SharedTag);
            EffectHandle first = target.ApplyEffect(effect, 1f).Value;
            AssertCount(tags, 2);
            int removals = 0;
            target.OnEffectRemoved += removed =>
            {
                ++removals;
                Object.DestroyImmediate(owner.gameObject); // UNH-SUPPRESS UNH001: owner teardown must precede the next registration
            };
            Assert.IsFalse(target.TryApplyEffect(effect, 2f, out EffectHandle refused));
            Assert.IsTrue(refused.Equals(default(EffectHandle)));
            Assert.AreEqual(1, removals);
            Assert.IsFalse(first.IsActive);
            AssertCount(tags, 1);
            Assert.IsEmpty(target.GetActiveEffects());
        }

        [TestCase(EffectStackingMode.Replace, true, false, TestName = "Eviction.Replace.ToInstant")]
        [TestCase(
            EffectStackingMode.Stack,
            true,
            false,
            TestName = "Eviction.CappedStack.ToInstant"
        )]
        [TestCase(
            EffectStackingMode.Replace,
            true,
            true,
            TestName = "Eviction.Replace.ToInstantWithOverride"
        )]
        [TestCase(
            EffectStackingMode.Stack,
            true,
            true,
            TestName = "Eviction.CappedStack.ToInstantWithOverride"
        )]
        [TestCase(EffectStackingMode.Replace, false, false, TestName = "Eviction.Replace.Timed")]
        [TestCase(EffectStackingMode.Stack, false, false, TestName = "Eviction.CappedStack.Timed")]
        [TestCase(
            EffectStackingMode.Replace,
            false,
            true,
            TestName = "Eviction.Replace.TimedWithOverride"
        )]
        [TestCase(
            EffectStackingMode.Stack,
            false,
            true,
            TestName = "Eviction.CappedStack.TimedWithOverride"
        )]
        public void EvictionRefusesARequestThatBecameInstant(
            EffectStackingMode mode,
            bool change,
            bool useOverride
        )
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateEffect("ChangedDuringRemoval");
            effect.duration = 5f;
            effect.stackingMode = mode;
            effect.maximumStacks = 1;
            effect.effectTags.Add(SharedTag);
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            EffectHandle prior = handler.ApplyEffect(effect).Value;
            AssertCount(tags, 1);
            Assert.AreEqual(107f, stats.health.CurrentValue);
            int removals = 0;
            void UpdateDefinition(EffectHandle removed)
            {
                ++removals;
                Assert.IsTrue(prior.Equals(removed));
                if (change)
                {
                    effect.durationType = ModifierDurationType.Instant;
                }
            }
            EffectHandle next;
            bool accepted;
            handler.OnEffectRemoved += UpdateDefinition;
            try
            {
                accepted = useOverride
                    ? handler.TryApplyEffect(effect, 6f, out next)
                    : handler.TryApplyEffect(effect, out next);
            }
            finally
            {
                handler.OnEffectRemoved -= UpdateDefinition;
            }

            Assert.IsFalse(prior.IsActive);
            Assert.AreEqual(1, removals);
            Assert.AreEqual(100f, stats.health.BaseValue);
            Assert.AreEqual(!change, accepted);
            Assert.AreEqual(!change, next.IsActive);
            Assert.AreEqual(!change, handler.TryGetRemainingDuration(next, out float remaining));
            AssertCount(tags, change ? 0 : 1);
            Assert.AreEqual(change ? 100f : 107f, stats.health.CurrentValue);
            if (change)
            {
                Assert.IsTrue(default(EffectHandle).Equals(next));
                Assert.IsEmpty(handler.GetActiveEffects());
            }
            else
            {
                Assert.AreEqual(useOverride ? 6f : 5f, remaining);
                CollectionAssert.AreEqual(new[] { next }, handler.GetActiveEffects());
            }

            handler.ProcessEffectExpirations(Time.time + 10f);
            Assert.IsFalse(next.IsActive);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 0);
            Assert.AreEqual(100f, stats.health.CurrentValue);

            effect.durationType = ModifierDurationType.Instant;
            Assert.IsFalse(handler.TryApplyEffect(effect, 6f, out _));
            Assert.IsTrue(handler.TryApplyEffect(effect, out EffectHandle direct));
            Assert.IsTrue(default(EffectHandle).Equals(direct));
            Assert.AreEqual(107f, stats.health.BaseValue);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 1);
        }

        [TestCase(EffectStackingMode.Replace, TestName = "Eviction.Replace.StopsAtFirstMutation")]
        [TestCase(EffectStackingMode.Stack, TestName = "Eviction.CappedStack.StopsAtFirstMutation")]
        public void BecomingInstantStopsEvictionBeforeTheNextInactiveHold(EffectStackingMode mode)
        {
            EffectHandler handler = CreateInactiveHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect("TwoTimedHolds");
            effect.stackingMode = EffectStackingMode.Stack;
            effect.maximumStacks = 0;
            effect.effectTags.Add(SharedTag);
            EffectHandle first = handler.ApplyEffect(effect).Value;
            EffectHandle second = handler.ApplyEffect(effect).Value;
            AssertCount(tags, 2);
            effect.stackingMode = mode;
            effect.maximumStacks = 1;
            List<EffectHandle> removed = new();
            void MakeInstant(EffectHandle prior)
            {
                removed.Add(prior);
                effect.durationType = ModifierDurationType.Instant;
            }

            handler.OnEffectRemoved += MakeInstant;
            try
            {
                Assert.IsFalse(handler.ApplyEffect(effect).HasValue);
            }
            finally
            {
                handler.OnEffectRemoved -= MakeInstant;
            }
            CollectionAssert.AreEqual(new[] { first }, removed);
            Assert.IsFalse(first.IsActive);
            Assert.IsTrue(second.IsActive);
            CollectionAssert.AreEqual(new[] { second }, handler.GetActiveEffects());
            CollectionAssert.AreEqual(new[] { second }, tags.GetHandlesWithTag(SharedTag));
            AssertCount(tags, 1);
            Assert.IsTrue(handler.TryGetRemainingDuration(second, out float remaining));
            Assert.AreEqual(1f, remaining);

            handler.gameObject.SetActive(true);
            handler.ProcessEffectExpirations(Time.time + 2f);
            Assert.IsFalse(second.IsActive);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 0);
        }

        [Test]
        public void OwnerDestroyedDuringRefreshReleasesTheHandleExactlyOnce()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect shared = owner.CreateTransientEffect(
                "Reentrant",
                ModifierDurationType.Duration,
                new[] { SharedTag },
                resetDurationOnReapplication: true
            );
            EffectHandle local = owner.ApplyEffect(shared, 5f).Value;
            EffectHandle first = target.ApplyEffect(shared, 1f).Value;
            int removals = 0;
            bool refreshed = false;
            bool ensured = false;
            bool stillActive = false;
            owner.OnEffectRemoved += removed =>
            {
                stillActive = first.IsActive;
                refreshed = target.RefreshEffect(first, true);
                ensured = target.EnsureHandle(shared).HasValue;
            };
            target.OnEffectRemoved += removed =>
            {
                ++removals;
                first.Dispose();
            };
            target.OnEffectApplied += applied =>
            {
                Object.DestroyImmediate(owner.gameObject); // UNH-SUPPRESS UNH001: teardown interrupts the refresh callback
            };

            Assert.IsTrue(target.TryApplyEffect(shared, 10f, out EffectHandle refreshedCopy));
            Assert.IsTrue(first.Equals(refreshedCopy));
            Assert.IsTrue(stillActive);
            Assert.IsFalse(refreshed);
            Assert.IsFalse(ensured);
            Assert.IsFalse(local.IsActive);
            Assert.IsFalse(first.IsActive);
            Assert.IsFalse(target.TryGetRemainingDuration(first, out _));
            refreshedCopy.Dispose();
            Assert.AreEqual(1, removals);
            AssertCount(target.GetComponent<TagHandler>(), 0);
        }

        [Test]
        public void SharedStackGroupRefreshStaysWithTheOriginalDefinitionAndOwner()
        {
            EffectHandler first = CreateHandler();
            EffectHandler second = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect MakeEffect(EffectHandler owner, string name)
            {
                AttributeEffect definition = owner.CreateTransientEffect(
                    name,
                    ModifierDurationType.Duration,
                    new[] { SharedTag },
                    resetDurationOnReapplication: true
                );
                definition.stackGroup = EffectStackGroup.CustomKey;
                definition.stackGroupKey = "Hold";
                return definition;
            }

            AttributeEffect original = MakeEffect(first, "Original");
            AttributeEffect refresh = MakeEffect(second, "Refresh");
            EffectHandle held = target.ApplyEffect(original, 1f).Value;
            Assert.IsTrue(target.TryApplyEffect(refresh, 5f, out EffectHandle copy));
            Assert.IsTrue(held.Equals(copy));
            Assert.AreSame(original, copy.effect);
            Assert.IsTrue(target.TryGetRemainingDuration(held, out float remaining));
            Assert.AreEqual(5f, remaining);
            Object.DestroyImmediate(second.gameObject); // UNH-SUPPRESS UNH001: a refresh must not transfer ownership
            Assert.IsTrue(copy.IsActive);
            AssertCount(target.GetComponent<TagHandler>(), 1);
            Object.DestroyImmediate(first.gameObject); // UNH-SUPPRESS UNH001: only the owning definition releases the reused handle
            Assert.IsFalse(copy.IsActive);
            AssertCount(target.GetComponent<TagHandler>(), 0);
        }

        [Test]
        public void ThrowingRemovalCallbackCannotReattachTheDisposedCopy()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect effect = owner.CreateTransientEffect(
                "Throw",
                ModifierDurationType.Infinite,
                new[] { SharedTag },
                EffectStackingMode.Stack
            );
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle copy = first;
            EffectHandle second = target.ApplyEffect(effect).Value;
            int removed = 0;
            target.OnEffectRemoved += released =>
            {
                ++removed;
                if (released.Equals(first))
                {
                    copy.Dispose();
                    throw new InvalidOperationException("remove failed");
                }
            };

            Assert.Throws<InvalidOperationException>(() => first.Remove());
            copy.Dispose();
            Assert.AreEqual(1, removed);
            Assert.IsFalse(first.IsActive);
            Assert.IsTrue(second.IsActive);
            AssertCount(target.GetComponent<TagHandler>(), 1);
            Object.DestroyImmediate(owner.gameObject); // UNH-SUPPRESS UNH001: owner must retain only the still-live application
            Assert.AreEqual(2, removed);
            Assert.IsFalse(second.IsActive);
            AssertCount(target.GetComponent<TagHandler>(), 0);
        }

        [Test]
        public void TimedHoldsReleaseAndExpireWithoutAllocationsAfterWarmup()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            AttributeEffect definition = owner.CreateTransientEffect(
                "Pooled",
                ModifierDurationType.Duration,
                new[] { SharedTag },
                EffectStackingMode.Stack
            );
            int removals = 0;
            target.OnEffectRemoved += _ => ++removals;
            void Exercise()
            {
                if (target.TryApplyEffect(definition, 1f, out EffectHandle manual))
                {
                    manual.Dispose();
                }
                if (target.TryApplyEffect(definition, 0f, out EffectHandle timed))
                {
                    target.ProcessEffectExpirations(Time.time);
                    timed.Remove();
                }
            }

            Exercise();
            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(Exercise));
            Assert.AreEqual(2 * (1 + ThreadAllocationCounter.MinimumSampleCount), removals);
            Assert.IsEmpty(target.GetActiveEffects());
        }

        [Test]
        public void DirectAttributeChangesStillRequireAttributeRemoval()
        {
            Attribute stat = new(5f);
            EffectHandle change = stat.Add(3f);
            Assert.IsFalse(change.IsActive);
            change.Dispose();
            Assert.AreEqual(8f, stat.CurrentValue);
            Assert.IsTrue(stat.RemoveAttributeModification(change));
            Assert.AreEqual(5f, stat.CurrentValue);
        }

        [Test]
        public void AuthoredHoldBecomesInertWhenDestroyedBeforeAwake()
        {
            EffectHandler target = CreateInactiveHandler();
            AttributeEffect effect = CreateEffect("Pending");
            EffectHandle hold = target.ApplyEffect(effect).Value;
            EffectHandle copy = hold;
            Assert.IsTrue(hold.IsActive);
            Assert.IsTrue(target.IsHandleActive(copy));
            int removed = 0;
            target.OnEffectRemoved += _ => ++removed;
            Object.DestroyImmediate(target.gameObject); // UNH-SUPPRESS UNH001: test a never-awakened handler
            Assert.IsTrue(target == null);
            Assert.IsFalse(copy.IsActive);
            Assert.IsFalse(target.IsHandleActive(hold));
            Assert.IsFalse(target.IsEffectActive(effect));
            Assert.AreEqual(0, target.GetEffectStackCount(effect));
            Assert.IsEmpty(target.GetActiveEffects());
            Assert.IsFalse(target.RefreshEffect(hold, true));
            Assert.IsFalse(target.TryGetRemainingDuration(copy, out _));
            hold.Remove();
            copy.Dispose();
            target.RemoveEffect(hold);
            Assert.AreEqual(0, removed);
        }

        [Test]
        public void AuthoredHoldCanBeReleasedAfterFirstActivation()
        {
            EffectHandler target = CreateInactiveHandler();
            AttributeEffect effect = CreateEffect("Pending");
            EffectHandle hold = target.ApplyEffect(effect).Value;
            target.gameObject.SetActive(true);
            Assert.IsTrue(hold.IsActive);
            Assert.IsTrue(target.RefreshEffect(hold, true));
            Assert.IsTrue(target.TryGetRemainingDuration(hold, out _));
            EffectHandle next = target.ApplyEffect(CreateEffect("AfterAwake")).Value;
            hold.Dispose();
            Assert.IsFalse(target.IsHandleActive(hold));
            Assert.IsTrue(next.IsActive);
            next.Dispose();
            Assert.IsEmpty(target.GetActiveEffects());
        }

        [TestCase(
            true,
            false,
            TestName = "RemovalTarget.DestroyDuringTagCallback.KeepsSurvivingTarget"
        )]
        [TestCase(false, false, TestName = "RemovalTarget.DestroyDuringEvent.KeepsSurvivingTarget")]
        [TestCase(true, true, TestName = "RemovalTarget.DestroyBothDuringTagCallback")]
        public void ReplacementCallbacksCanReadTheTargetAfterHandlerDestruction(
            bool duringTag,
            bool removeTags
        )
        {
            EffectHandler handler = CreateHandler();
            GameObject target = handler.gameObject;
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect("Removing");
            effect.stackingMode = EffectStackingMode.Replace;
            effect.effectTags.Add(SharedTag);
            effect.cosmeticEffects.Add(CreateCosmetic(false));
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            ReentrantEffectBehavior.ResetForTests();
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                void DestroyHandler()
                {
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: remove the handler before the next callback
                    if (removeTags)
                    {
                        Object.DestroyImmediate(tags); // UNH-SUPPRESS UNH001: keep only the target alive
                    }
                }

                int removed = 0;
                handler.OnEffectRemoved += _ => ++removed;
                GameObject behaviorTarget = null;
                GameObject cosmeticTarget = null;
                ReentrantEffectBehavior.RemoveHook = context => behaviorTarget = context.Target;
                ReentrantCosmeticComponent.RemoveHook = value => cosmeticTarget = value;
                EffectHandle first = handler.ApplyEffect(effect).Value;
                if (duringTag)
                {
                    tags.OnTagRemoved += _ => DestroyHandler();
                }
                else
                {
                    handler.OnEffectRemoved += _ => DestroyHandler();
                }

                Assert.IsFalse(handler.ApplyEffect(effect).HasValue);
                Assert.IsTrue(handler == null);
                Assert.IsFalse(first.IsActive);
                Assert.AreEqual(removeTags, tags == null);
                Assert.AreEqual(1, removed);
                AssertCount(tags, 0);
                Assert.AreSame(target, behaviorTarget);
                Assert.AreSame(target, cosmeticTarget);
                Assert.AreEqual(1, ReentrantEffectBehavior.RemoveCount);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
            }
            finally
            {
                ReentrantEffectBehavior.ResetForTests();
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [UnityTest]
        public IEnumerator ExplicitCleanupAfterInactiveHandlerDestructionReleasesResources()
        {
            return CleanUpInactiveApplications(destroyTarget: false);
        }

        [UnityTest]
        public IEnumerator ExplicitCleanupAfterInactiveObjectDestructionDiscardsClones()
        {
            return CleanUpInactiveApplications(destroyTarget: true);
        }

        [UnityTest]
        public IEnumerator InactiveTargetRetiresDuringBehaviorActivation()
        {
            return InterruptBeforeAwake(cosmetic: false);
        }

        [UnityTest]
        public IEnumerator InactiveTargetRetiresDuringCosmeticActivation()
        {
            return InterruptBeforeAwake(cosmetic: true);
        }

        [UnityTest]
        public IEnumerator OwnerReleasesRemoteHoldsWhenRemovalChangesCosmetics()
        {
            EffectHandler owner = CreateHandler();
            EffectHandler target = CreateHandler();
            TagHandler ownerTags = owner.GetComponent<TagHandler>();
            TagHandler targetTags = target.GetComponent<TagHandler>();
            AttributeEffect remote = owner.CreateTransientEffect(
                "Remote",
                ModifierDurationType.Infinite,
                new[] { SharedTag }
            );
            EffectHandle remoteHold = target.ApplyEffect(remote).Value;
            AttributeEffect local = CreateEffect("Local");
            local.cosmeticEffects.Add(CreateCosmetic(false));
            local.cosmeticEffects.Add(CreateCosmetic(false));
            AttributeEffect extra = CreateEffect("Extra", effect =>
                effect.effectTags.Add(SharedTag)
            );
            int removed = 0;
            owner.OnEffectRemoved += _ => ++removed;

            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                Assert.IsTrue(owner.ApplyEffect(local).HasValue);
                Assert.IsTrue(owner.ApplyEffect(extra).HasValue);
                AssertCount(ownerTags, 1);
                AssertCount(targetTags, 1);
                ReentrantCosmeticComponent.RemoveHook = _ => local.cosmeticEffects.Clear();
                Object.DestroyImmediate(owner); // UNH-SUPPRESS UNH001: observe teardown during a callback
                Assert.AreEqual(2, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(2, removed);
                AssertCount(ownerTags, 0);
                AssertCount(targetTags, 0);
                Assert.IsFalse(remoteHold.IsActive);
                yield return WaitUntilDestroyed(remote);
                Assert.IsTrue(remote == null);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [TestCase(false, TestName = "InterruptedSharedStack.Cancel")]
        [TestCase(true, TestName = "InterruptedSharedStack.Throw")]
        public void InterruptedStackPreservesTheEarlierCosmeticTarget(bool throws)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("StackedCosmetics");
            effect.durationType = ModifierDurationType.Infinite;
            effect.stackingMode = EffectStackingMode.Stack;
            effect.effectTags.Add(SharedTag);
            CosmeticEffectData template = CreateCosmetic(false);
            RecordingCosmeticComponent second =
                template.gameObject.AddComponent<RecordingCosmeticComponent>();
            effect.cosmeticEffects.Add(template);
            ResetCosmeticCounters();
            try
            {
                EffectHandle original = target.ApplyEffect(effect).Value;
                InvalidOperationException failure = throws ? new("Interrupted cosmetic") : null;
                ReentrantCosmeticComponent.ApplyHook = _ =>
                {
                    if (failure != null)
                    {
                        throw failure;
                    }
                    target.RemoveEffect(target.GetActiveEffects()[1]);
                };
                AssertCosmeticInterruption(target, effect, failure);
                Assert.IsTrue(original.IsActive);
                AssertCount(target.GetComponent<TagHandler>(), 1);
                Assert.AreEqual(2, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, RecordingCosmeticComponent.AppliedCount);
                Assert.AreEqual(0, RecordingCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, second.AppliedTargetCount);

                ReentrantCosmeticComponent.ApplyHook = null;
                EffectHandle another = target.ApplyEffect(effect).Value;
                Assert.AreEqual(2, second.AppliedTargetCount);
                original.Dispose();
                Assert.IsTrue(another.IsActive);
                Assert.AreEqual(1, second.AppliedTargetCount);
                another.Dispose();
                Assert.AreEqual(0, second.AppliedTargetCount);
                Assert.AreEqual(2, RecordingCosmeticComponent.RemovedCount);
                Assert.AreEqual(3, ReentrantCosmeticComponent.RemovedCount);
                AssertCount(target.GetComponent<TagHandler>(), 0);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        [Test]
        public void HandlerTeardownSkipsCosmeticsAddedToAnActiveTemplate()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("EditedCosmetics");
            CosmeticEffectData template = CreateCosmetic(false);
            effect.cosmeticEffects.Add(template);
            ResetCosmeticCounters();
            try
            {
                EffectHandle original = target.ApplyEffect(effect).Value;
                ProbeCosmeticComponent added =
                    template.gameObject.AddComponent<ProbeCosmeticComponent>();
                Object.DestroyImmediate(target); // UNH-SUPPRESS UNH001: tear down only the handler while the template and target survive
                Assert.IsFalse(original.IsActive);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.IsEmpty(added.appliedTargets);
                Assert.IsEmpty(added.removedTargets);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        [Test]
        public void ReplacingADestroyedCosmeticDoesNotTransferItsCleanup()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("ReplacedCosmetic");
            CosmeticEffectData template = CreateCosmetic(false);
            RecordingCosmeticComponent first =
                template.gameObject.AddComponent<RecordingCosmeticComponent>();
            effect.cosmeticEffects.Add(template);
            ResetCosmeticCounters();
            try
            {
                EffectHandle original = target.ApplyEffect(effect).Value;
                Assert.AreEqual(1, first.AppliedTargetCount);
                CosmeticGrant started = new(first);
                CosmeticGrant copy = started;
                int originalHash = started.GetHashCode();
                Object.DestroyImmediate(first); // UNH-SUPPRESS UNH001: replace one component while the handle is active
                Assert.AreEqual(1, RecordingCosmeticComponent.RemovedCount);
                RecordingCosmeticComponent replacement =
                    template.gameObject.AddComponent<RecordingCosmeticComponent>();
                Assert.IsTrue(started.Equals(copy));
                Assert.AreEqual(originalHash, started.GetHashCode());
                Assert.AreNotEqual(default(CosmeticGrant), started);
                Assert.AreNotEqual(started, new CosmeticGrant(replacement));
                original.Dispose();
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, RecordingCosmeticComponent.RemovedCount);
                Assert.AreEqual(0, replacement.AppliedTargetCount);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        [UnityTest]
        public IEnumerator ThrowingCleanupGetterStillReleasesTheClone()
        {
            return FailCosmeticCleanupCheck(delayedSibling: false);
        }

        [UnityTest]
        public IEnumerator ThrowingCleanupGetterPreservesASiblingThatOwnsCleanup()
        {
            return FailCosmeticCleanupCheck(delayedSibling: true);
        }

        [UnityTest]
        public IEnumerator OnlyStartedCosmeticsCanDelayTheirOwnCloneCleanup()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("DelayedCleanup");
            CosmeticEffectData delayed = CreateCosmetic(true);
            delayed.gameObject.AddComponent<ProbeCosmeticComponent>().cleansSelf = true;
            effect.cosmeticEffects.Add(CreateCosmetic(true));
            effect.cosmeticEffects.Add(delayed);
            List<GameObject> clones = new();
            ResetCosmeticCounters();
            try
            {
                ReentrantCosmeticComponent.EnableHook = clone =>
                    clones.Add(Track(clone.gameObject));
                EffectHandle hold = target.ApplyEffect(effect).Value;
                Assert.AreEqual(2, clones.Count);
                ProbeCosmeticComponent late = clones[0].AddComponent<ProbeCosmeticComponent>();
                late.cleansSelf = true;
                List<GameObject> lateRemovals = late.removedTargets;
                ProbeCosmeticComponent owner = clones[1].GetComponent<ProbeCosmeticComponent>();
                Assert.IsTrue(owner != null);
                Assert.AreEqual(1, owner.appliedTargets.Count);

                hold.Dispose();
                Assert.IsEmpty(lateRemovals);
                Assert.AreEqual(1, owner.removedTargets.Count);
                yield return WaitUntilDestroyed(clones[0]);
                Assert.IsTrue(clones[0] == null);
                Assert.IsTrue(clones[1] != null);
                Assert.IsTrue(owner != null);
                Assert.AreEqual(1, owner.removedTargets.Count);
                Assert.IsEmpty(lateRemovals);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        [UnityTest]
        public IEnumerator CancelledCosmeticCloneDoesNotRemoveItsReplacement()
        {
            return InterruptCosmeticCallback(throws: false);
        }

        [UnityTest]
        public IEnumerator FailedCosmeticCloneReleasesOnlyStartedComponents()
        {
            return InterruptCosmeticCallback(throws: true);
        }

        [Test]
        public void RemovalUsesTheCosmeticThatActuallyStarted()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("Template");
            effect.cosmeticEffects.Add(CreateCosmetic(false));
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                EffectHandle hold = target.ApplyEffect(effect).Value;
                Assert.AreEqual(1, ReentrantCosmeticComponent.AppliedCount);
                ReentrantCosmeticComponent.InstanceCheckHook = () =>
                    throw new InvalidOperationException("The instance decision was already made");
                hold.Remove();
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.IsFalse(hold.IsActive);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [UnityTest]
        public IEnumerator InterruptedBehaviorCloneDoesNotJoinReplacement()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("Behavior");
            ReentrantEffectBehavior template = Track(
                ScriptableObject.CreateInstance<ReentrantEffectBehavior>()
            );
            effect.behaviors.Add(template);
            EffectHandle replacement = default;
            EffectHandle interrupted = default;
            ReentrantEffectBehavior pending = null;
            ReentrantEffectBehavior.ResetForTests();
            try
            {
                ReentrantEffectBehavior.EnableHook = clone =>
                {
                    ReentrantEffectBehavior.EnableHook = null;
                    pending = Track(clone);
                    interrupted = target.GetActiveEffects()[0];
                    target.RemoveEffect(interrupted);
                    replacement = target.ApplyEffect(effect).Value;
                };
                EffectHandle original = target.ApplyEffect(effect).Value;
                Assert.IsTrue(interrupted.Equals(original));
                Assert.IsFalse(original.IsActive);
                Assert.IsTrue(replacement.IsActive);
                Assert.AreEqual(1, ReentrantEffectBehavior.ApplyCount);
                Assert.AreEqual(0, ReentrantEffectBehavior.RemoveCount);
                Assert.AreNotSame(pending, ReentrantEffectBehavior.Clones[0]);
                replacement.Dispose();
                Assert.AreEqual(1, ReentrantEffectBehavior.RemoveCount);
                yield return WaitUntilDestroyed(pending);
                Assert.IsTrue(pending == null);
                Assert.IsTrue(template != null);
            }
            finally
            {
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [UnityTest]
        public IEnumerator LaterBehaviorInterruptionDiscardsEveryUnpublishedClone()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("PendingBehaviors");
            ReentrantEffectBehavior template = Track(
                ScriptableObject.CreateInstance<ReentrantEffectBehavior>()
            );
            effect.behaviors.Add(template);
            effect.behaviors.Add(template);
            effect.behaviors.Add(template);
            List<ReentrantEffectBehavior> pending = new();
            ReentrantEffectBehavior.ResetForTests();
            try
            {
                ReentrantEffectBehavior.EnableHook = clone =>
                {
                    pending.Add(Track(clone));
                    if (pending.Count == 2)
                    {
                        target.RemoveEffect(target.GetActiveEffects()[0]);
                    }
                };
                EffectHandle interrupted = target.ApplyEffect(effect).Value;
                Assert.IsFalse(interrupted.IsActive);
                Assert.AreEqual(2, pending.Count);
                Assert.AreEqual(0, ReentrantEffectBehavior.ApplyCount);
                Assert.AreEqual(0, ReentrantEffectBehavior.RemoveCount);
                foreach (ReentrantEffectBehavior clone in pending)
                {
                    yield return WaitUntilDestroyed(clone);
                    Assert.IsTrue(clone == null);
                }
                Assert.IsTrue(template != null);
            }
            finally
            {
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [UnityTest]
        public IEnumerator LaterCosmeticInterruptionLeavesOnlyTheReplacement()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("PendingCosmetics");
            AttributeEffect next = CreateEffect("Replacement");
            next.durationType = ModifierDurationType.Infinite;
            next.effectTags.Add(SharedTag);
            CosmeticEffectData template = CreateCosmetic(true);
            effect.cosmeticEffects.Add(template);
            effect.cosmeticEffects.Add(template);
            effect.cosmeticEffects.Add(template);
            next.cosmeticEffects.Add(template);
            List<GameObject> clones = new();
            EffectHandle replacement = default;
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                ReentrantCosmeticComponent.EnableHook = clone =>
                {
                    clones.Add(Track(clone.gameObject));
                    if (clones.Count == 2)
                    {
                        target.RemoveEffect(target.GetActiveEffects()[0]);
                        replacement = target.ApplyEffect(next).Value;
                    }
                };
                EffectHandle interrupted = target.ApplyEffect(effect).Value;
                Assert.IsFalse(interrupted.IsActive);
                Assert.IsTrue(replacement.IsActive);
                Assert.AreEqual(3, clones.Count);
                Assert.AreEqual(2, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                yield return WaitUntilDestroyed(clones[0]);
                Assert.IsTrue(clones[0] == null);
                yield return WaitUntilDestroyed(clones[1]);
                Assert.IsTrue(clones[1] == null);
                Assert.IsTrue(clones[2] != null);
                AssertCount(target.GetComponent<TagHandler>(), 1);
                replacement.Dispose();
                Assert.AreEqual(2, ReentrantCosmeticComponent.RemovedCount);
                AssertCount(target.GetComponent<TagHandler>(), 0);
                yield return WaitUntilDestroyed(clones[2]);
                Assert.IsTrue(clones[2] == null);
                Assert.IsTrue(template != null);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [UnityTest]
        public IEnumerator InterruptedCosmeticCloneCannotApplyToAReleasedHold()
        {
            return InterruptCosmeticClone(duringParenting: false);
        }

        [UnityTest]
        public IEnumerator InterruptedCosmeticParentingCannotApplyToAReleasedHold()
        {
            return InterruptCosmeticClone(duringParenting: true);
        }

        [Test]
        public void RemovalDuringCosmeticSelectionDoesNotInstantiate()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("Selection");
            effect.cosmeticEffects.Add(CreateCosmetic(true));
            int clones = 0;
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                ReentrantCosmeticComponent.EnableHook = clone =>
                {
                    Track(clone.gameObject);
                    ++clones;
                };
                ReentrantCosmeticComponent.InstanceCheckHook = () =>
                {
                    ReentrantCosmeticComponent.InstanceCheckHook = null;
                    target.RemoveEffect(target.GetActiveEffects()[0]);
                };
                EffectHandle interrupted = target.ApplyEffect(effect).Value;
                Assert.IsFalse(interrupted.IsActive);
                Assert.AreEqual(0, clones);
                Assert.AreEqual(0, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(0, ReentrantCosmeticComponent.RemovedCount);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [TestCase(false, false, TestName = "InactiveStats.AttachedDuringApply")]
        [TestCase(true, false, TestName = "InactiveStats.AttachedAfterNestedApply")]
        [TestCase(false, true, TestName = "InactiveStats.AttachedBeforeActivation")]
        public void FirstApplicationSeesStatsAddedByTheBehavior(bool nested, bool activate)
        {
            EffectHandler handler = CreateInactiveHandler();
            AttributeEffect effect = CreateEffect(
                nameof(FirstApplicationSeesStatsAddedByTheBehavior)
            );
            effect.durationType = ModifierDurationType.Infinite;
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            AttributeEffect other = CreateEffect("Nested");
            TestAttributesComponent attached = null;
            TestAttributesComponent existing = nested
                ? handler.gameObject.AddComponent<TestAttributesComponent>()
                : null;
            ReentrantEffectBehavior.ResetForTests();
            try
            {
                ReentrantEffectBehavior.ApplyHook = context =>
                {
                    if (nested)
                    {
                        handler.ApplyEffect(other).Value.Remove();
                    }
                    attached = context.Target.AddComponent<TestAttributesComponent>();
                    if (activate)
                    {
                        context.Target.SetActive(true);
                    }
                };

                EffectHandle held = handler.ApplyEffect(effect).Value;
                Assert.IsTrue(attached != null);
                Assert.AreEqual(activate, attached.gameObject.activeInHierarchy);
                Assert.AreEqual(107f, attached.health.CurrentValue);
                if (nested)
                {
                    Assert.AreEqual(107f, existing.health.CurrentValue);
                }
                handler.gameObject.SetActive(true);
                Assert.AreEqual(107f, attached.health.CurrentValue);
                held.Remove();
                Assert.AreEqual(100f, attached.health.CurrentValue);
                if (nested)
                {
                    Assert.AreEqual(100f, existing.health.CurrentValue);
                }
            }
            finally
            {
                handler.RemoveAllEffects();
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [Test]
        public void FailedApplicationKeepsFirstExceptionWhenTheDefinitionIsDestroyed()
        {
            EffectHandler handler = CreateHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect("Interrupted");
            effect.effectTags.Add(SharedTag);
            InvalidOperationException original = new("Application failed");
            EffectHandle interrupted = default;
            int removals = 0;
            handler.OnEffectApplied += hold =>
            {
                interrupted = hold;
                Object.DestroyImmediate(effect); // UNH-SUPPRESS UNH001: unload the definition during application
                throw original;
            };
            handler.OnEffectRemoved += _ =>
            {
                ++removals;
                throw new ArgumentException("Cleanup failed");
            };

            ExpectWallstopLog(
                LogType.Error,
                new Regex("Rolling back a failed application .* raised a second exception")
            );
            Assert.AreSame(
                original,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.TryApplyEffect(effect, out _)
                )
            );
            Assert.IsTrue(effect == null);
            Assert.AreEqual(1, removals);
            Assert.IsFalse(interrupted.IsActive);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 0);
            interrupted.Remove();
            Assert.AreEqual(1, removals);
        }

        [TestCase(true, TestName = "InactiveInstant.StatsAddedByTag")]
        [TestCase(false, TestName = "InactiveInstant.StatsAddedByCosmetic")]
        public void InstantChangesIncludeStatsAddedByEarlierCallbacks(bool duringTag)
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            AttributeEffect instant = CreateInstantHealthChange();
            TestAttributesComponent stats = null;
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                if (duringTag)
                {
                    instant.effectTags.Add(SharedTag);
                    target.GetComponent<TagHandler>().OnTagAdded += _ =>
                        stats = target.AddComponent<TestAttributesComponent>();
                }
                else
                {
                    instant.cosmeticEffects.Add(CreateCosmetic(false));
                    ReentrantCosmeticComponent.ApplyHook = recipient =>
                        stats = recipient.AddComponent<TestAttributesComponent>();
                }

                Assert.IsTrue(handler.TryApplyEffect(instant, out EffectHandle result));
                Assert.IsTrue(default(EffectHandle).Equals(result));
                Assert.IsFalse(target.activeInHierarchy);
                Assert.IsTrue(stats != null);
                Assert.AreEqual(107f, stats.health.BaseValue);
                target.SetActive(true);
                Assert.AreEqual(107f, stats.health.CurrentValue);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [TestCase(true, false, 0, TestName = "InactiveInstant.DestroyDuringTag")]
        [TestCase(false, true, 0, TestName = "InactiveInstant.DestroyDuringInstanceCheck")]
        [TestCase(false, false, 1, TestName = "InactiveInstant.DestroyDuringCosmetic")]
        public void DestroyingAnInstantTargetStopsLaterCallbacks(
            bool duringTag,
            bool duringQuery,
            int applications
        )
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            TestAttributesComponent stats = target.AddComponent<TestAttributesComponent>();
            Attribute retained = stats.health;
            AttributeEffect instant = CreateInstantHealthChange();
            instant.effectTags.Add(SharedTag);
            instant.cosmeticEffects.Add(CreateCosmetic(false));
            instant.cosmeticEffects.Add(CreateCosmetic(false));
            void DestroyTarget()
            {
                Object.DestroyImmediate(target); // UNH-SUPPRESS UNH001: destroy before the instant modifier snapshot
            }

            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                if (duringTag)
                {
                    target.GetComponent<TagHandler>().OnTagAdded += _ => DestroyTarget();
                }
                else if (duringQuery)
                {
                    ReentrantCosmeticComponent.InstanceCheckHook = DestroyTarget;
                }
                else
                {
                    ReentrantCosmeticComponent.ApplyHook = _ => DestroyTarget();
                }

                Assert.IsTrue(handler.TryApplyEffect(instant, out EffectHandle result));
                Assert.IsTrue(default(EffectHandle).Equals(result));
                Assert.IsTrue(target == null);
                Assert.IsTrue(handler == null);
                Assert.AreEqual(applications, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(100f, retained.BaseValue);
                Assert.IsFalse(handler.TryApplyEffect(instant, out _));
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [TestCase(true, false, false, TestName = "InactiveInstant.DuringBehavior")]
        [TestCase(false, false, false, TestName = "InactiveInstant.AfterHold")]
        [TestCase(true, true, false, TestName = "InactiveInstant.AfterActivation")]
        [TestCase(true, false, true, TestName = "InactiveInstant.ExistingRecipient")]
        public void InstantChangesReachStatsBeforeTheFirstActivation(
            bool nested,
            bool activate,
            bool existing
        )
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            AttributeEffect hold = CreateEffect("Hold");
            hold.durationType = ModifierDurationType.Infinite;
            AttributeEffect instant = CreateInstantHealthChange();
            TestAttributesComponent stats = existing
                ? target.AddComponent<TestAttributesComponent>()
                : null;
            void ApplyInstant()
            {
                if (!existing)
                {
                    stats = target.AddComponent<TestAttributesComponent>();
                }
                if (activate)
                {
                    target.SetActive(true);
                }
                Assert.AreEqual(100f, stats.health.BaseValue);
                Assert.IsTrue(handler.TryApplyEffect(instant, out EffectHandle result));
                Assert.IsTrue(default(EffectHandle).Equals(result));
                Assert.AreEqual(107f, stats.health.BaseValue);
            }

            ReentrantEffectBehavior.ResetForTests();
            try
            {
                if (nested)
                {
                    hold.behaviors.Add(
                        Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>())
                    );
                    ReentrantEffectBehavior.ApplyHook = _ => ApplyInstant();
                }
                EffectHandle original = handler.ApplyEffect(hold).Value;
                if (!nested)
                {
                    ApplyInstant();
                }
                Assert.AreEqual(activate, target.activeInHierarchy);
                Assert.IsTrue(original.IsActive);
                original.Remove();
                Assert.AreEqual(107f, stats.health.BaseValue);
                Assert.AreEqual(107f, stats.health.CurrentValue);
            }
            finally
            {
                handler.RemoveAllEffects();
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [TestCase(false, false, TestName = "InactiveStats.FailedNotification")]
        [TestCase(true, false, TestName = "InactiveStats.FailedApplication")]
        [TestCase(true, true, TestName = "InactiveStats.ActivateBeforeFailure")]
        public void FailedRefreshReleasesGrantsOnDestroyedRecipients(
            bool afterNotification,
            bool activate
        )
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            TestAttributesComponent stats = Track(target.AddComponent<TestAttributesComponent>());
            Attribute retained = stats.health;
            AttributeEffect effect = CreateEffect("Inactive");
            effect.stackingMode = EffectStackingMode.Refresh;
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            EffectHandle original = handler.ApplyEffect(effect).Value;
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            InvalidOperationException failure = new("Interrupted while inactive");
            int notices = 0;
            void DestroyRecipient()
            {
                Assert.AreEqual(107f, retained.CurrentValue);
                Object.DestroyImmediate(stats);
                if (activate)
                {
                    target.SetActive(true);
                }
                throw failure;
            }

            void OnApplied(EffectHandle _)
            {
                if (afterNotification)
                {
                    DestroyRecipient();
                }
            }

            stats.OnAttributeModified += (_, _, _) =>
            {
                ++notices;
                if (!afterNotification)
                {
                    DestroyRecipient();
                }
            };

            handler.OnEffectApplied += OnApplied;
            try
            {
                Assert.AreSame(
                    failure,
                    Assert.Throws<InvalidOperationException>(() =>
                        handler.TryApplyEffect(effect, out _)
                    )
                );
            }
            finally
            {
                handler.OnEffectApplied -= OnApplied;
            }

            Assert.IsTrue(stats == null);
            Assert.AreEqual(1, notices);
            Assert.IsTrue(original.IsActive);
            Assert.AreEqual(100f, retained.CurrentValue);
            AssertCount(handler.GetComponent<TagHandler>(), 1);

            TestAttributesComponent replacement = target.AddComponent<TestAttributesComponent>();
            replacement.health = retained;
            target.SetActive(true);
            Assert.IsTrue(original.Equals(handler.ApplyEffect(effect).Value));
            Assert.AreEqual(107f, retained.CurrentValue);
            original.Remove();
            Assert.AreEqual(100f, retained.CurrentValue);
            AssertCount(handler.GetComponent<TagHandler>(), 0);
        }

        [TestCase(false, false, TestName = "InactiveStats.RebindDuringFirstApplication")]
        [TestCase(true, false, TestName = "InactiveStats.RebindDuringRefresh")]
        [TestCase(true, true, TestName = "InactiveStats.RebindAndRemoveDuringRefresh")]
        public void FailedApplicationReleasesDestroyedStatsAfterSiblingReassignment(
            bool refresh,
            bool remove
        )
        {
            EffectHandler handler = CreateInactiveHandler();
            TagHandler tags = handler.GetComponent<TagHandler>();
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            Attribute retained = stats.health;
            AttributeEffect effect = CreateEffect("Reassigned");
            effect.stackingMode = EffectStackingMode.Refresh;
            effect.effectTags.Add(SharedTag);
            EffectHandle original = refresh ? handler.ApplyEffect(effect).Value : default;
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            InvalidOperationException failure = new("Failed after sibling lookup");
            int notices = 0;
            int removals = 0;
            stats.OnAttributeModified += (_, _, _) => ++notices;
            handler.OnEffectRemoved += _ => ++removals;
            handler.OnEffectApplied += hold =>
            {
                Assert.AreEqual(107f, retained.CurrentValue);
                Object.DestroyImmediate(stats); // UNH-SUPPRESS UNH001: remove the recipient before rebinding
                handler.AssignSiblingComponents();
                if (remove)
                {
                    hold.Remove();
                }
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.TryApplyEffect(effect, out _)
                )
            );
            Assert.IsTrue(stats == null);
            Assert.AreEqual(1, notices);
            Assert.AreEqual(100f, retained.CurrentValue);
            bool survives = refresh && !remove;
            Assert.AreEqual(survives, original.IsActive);
            Assert.AreEqual(survives ? 0 : 1, removals);
            AssertCount(tags, survives ? 1 : 0);
            original.Remove();
            Assert.AreEqual(1, removals);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertCount(tags, 0);
        }

        [UnityTest]
        public IEnumerator DirectStatGrantReleasesOnlyTheDestroyedRecipientsShare()
        {
            EffectHandler handler = CreateInactiveHandler();
            TestAttributesComponent inactive =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            Attribute retained = inactive.health;
            TestAttributesComponent survivor = CreateHandler()
                .gameObject.AddComponent<TestAttributesComponent>();
            survivor.health = retained;
            AttributeEffect effect = CreateEffect("Shared");
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            EffectHandle direct = EffectHandle.CreateInstance(effect);
            int notices = 0;
            inactive.OnAttributeModified += (_, _, _) => ++notices;
            survivor.ForceApplyAttributeModifications(direct);
            inactive.ForceApplyAttributeModifications(direct);
            Assert.AreEqual(114f, retained.CurrentValue);
            Assert.IsEmpty(handler.GetActiveEffects());

            Object.Destroy(inactive); // UNH-SUPPRESS UNH001: remove the stat recipient before its first activation
            yield return WaitUntilDestroyed(inactive);
            for (
                int frame = 0;
                frame < CleanupUpdateLimit && retained.CurrentValue != 107f;
                ++frame
            )
            {
                yield return null;
            }

            Assert.IsTrue(inactive == null);
            Assert.IsFalse(handler.gameObject.activeInHierarchy);
            Assert.AreEqual(107f, retained.CurrentValue);
            Assert.AreEqual(1, notices);
            inactive.ForceRemoveAttributeModifications(direct);
            Assert.AreEqual(107f, retained.CurrentValue);
            survivor.ForceRemoveAttributeModifications(direct);
            Assert.AreEqual(100f, retained.CurrentValue);
        }

        [UnityTest]
        public IEnumerator PendingCleanupContinuesWhenTheFirstFailureCannotBeLogged()
        {
            AttributeEffect effect = CreateEffect("NeverActive");
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            EffectHandler first = CreateInactiveHandler();
            EffectHandler next = CreateInactiveHandler();
            TagHandler firstTags = first.GetComponent<TagHandler>();
            TagHandler nextTags = next.GetComponent<TagHandler>();
            int removals = 0;
            first.OnEffectRemoved += _ =>
            {
                ++removals;
                throw new UnformattableJobException();
            };
            next.OnEffectRemoved += _ => ++removals;
            Assert.IsTrue(first.ApplyEffect(effect).HasValue);
            Assert.IsTrue(next.ApplyEffect(effect).HasValue);
            ExpectWallstopLog(
                LogType.Error,
                new Regex("Effect teardown during destruction raised an exception.*details")
            );
            Object.DestroyImmediate(first); // UNH-SUPPRESS UNH001: simulate destruction before Awake
            Object.DestroyImmediate(next); // UNH-SUPPRESS UNH001: poll a second destroyed owner
            for (int update = 0; update < CleanupUpdateLimit && removals < 2; ++update)
            {
                yield return null;
            }

            Assert.AreEqual(2, removals);
            AssertCount(firstTags, 0);
            AssertCount(nextTags, 0);
        }

        [UnityTest]
        public IEnumerator PendingCleanupBoundsPollingWhileCallbacksChangeTheQueue()
        {
            const int pollingBudget = 64;
            const int initialCount = pollingBudget + 1;
            const int totalCount = initialCount + 1;
            AttributeEffect effect = CreateEffect("NeverActive");
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            EffectHandler cancelled = CreateInactiveHandler();
            EffectHandler added = CreateInactiveHandler();
            List<TagHandler> recipients = new(totalCount);
            int frame = -1;
            int countThisFrame = 0;
            int peak = 0;
            HashSet<long> removed = new();
            int duplicates = 0;
            EffectHandle cancel = default;
            EffectHandle inserted = default;

            void Observe(EffectHandle hold)
            {
                if (!removed.Add(hold.id))
                {
                    ++duplicates;
                }
                if (frame != Time.frameCount)
                {
                    frame = Time.frameCount;
                    countThisFrame = 0;
                }
                ++countThisFrame;
                peak = System.Math.Max(peak, countThisFrame);
            }

            void ChangeQueue(EffectHandle _)
            {
                cancel.Remove();
                added.OnEffectRemoved += Observe;
                inserted = added.ApplyEffect(effect).Value;
                Object.DestroyImmediate(added); // UNH-SUPPRESS UNH001: enqueue another never-active owner while polling
            }

            bool maintenance = GlobalPoolRegistry.AutomaticMaintenanceEnabled;
            try
            {
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
                recipients.Add(added.GetComponent<TagHandler>());
                for (int index = 0; index < initialCount; ++index)
                {
                    EffectHandler handler = CreateInactiveHandler();
                    recipients.Add(handler.GetComponent<TagHandler>());
                    handler.OnEffectRemoved += Observe;
                    if (index == 0)
                    {
                        handler.OnEffectRemoved += ChangeQueue;
                    }
                    Assert.IsTrue(handler.ApplyEffect(effect).HasValue);
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: queue more owners than one poll can visit
                }
                cancel = cancelled.ApplyEffect(effect).Value;
                Assert.IsTrue(cancel.IsActive);
                Assert.IsEmpty(removed);
                for (
                    int update = 0;
                    update < CleanupUpdateLimit && removed.Count < totalCount;
                    ++update
                )
                {
                    yield return null;
                }

                Assert.AreEqual(totalCount, removed.Count);
                Assert.AreEqual(0, duplicates);
                Assert.LessOrEqual(peak, pollingBudget);
                Assert.IsTrue(removed.Contains(inserted.id));
                Assert.IsFalse(cancel.IsActive);
                Assert.IsTrue(cancelled != null);
                AssertCount(cancelled.GetComponent<TagHandler>(), 0);
                foreach (TagHandler tags in recipients)
                {
                    AssertCount(tags, 0);
                }
            }
            finally
            {
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = maintenance;
                cancel.Remove();
                inserted.Remove();
            }
        }

        [UnityTest]
        public IEnumerator ActivationReleasesOnlyTheDestroyedRecipientsShare()
        {
            return DestroyOneInactiveRecipient(activate: true);
        }

        [UnityTest]
        public IEnumerator InactiveRecipientReleasesItsShareWithoutActivation()
        {
            return DestroyOneInactiveRecipient(activate: false);
        }

        [UnityTest]
        public IEnumerator InactiveHandlerReleasesTagsAndClonesBeforeFirstActivation()
        {
            return DestroyBeforeActivation(destroyTarget: false, activate: true);
        }

        [UnityTest]
        public IEnumerator InactiveHandlerReleasesClonesWithoutActivation()
        {
            return DestroyBeforeActivation(destroyTarget: false, activate: false);
        }

        [UnityTest]
        public IEnumerator InactiveTargetSurvivesRemovalOfBothHandlers()
        {
            return DestroyBeforeActivation(false, false, removeTags: true);
        }

        [UnityTest]
        public IEnumerator InactiveTargetKeepsReplacementHandlersDuringCleanup()
        {
            return DestroyBeforeActivation(false, false, removeTags: true, replace: true);
        }

        [UnityTest]
        public IEnumerator DestroyedInactiveTargetReleasesContributionsToRetainedAttributes()
        {
            return DestroyBeforeActivation(destroyTarget: true, activate: false);
        }

        private IEnumerator DestroyOneInactiveRecipient(bool activate)
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            TestAttributesComponent stats = Track(target.AddComponent<TestAttributesComponent>());
            Attribute retained = stats.health;
            EffectHandler survivor = CreateHandler();
            TestAttributesComponent active =
                survivor.gameObject.AddComponent<TestAttributesComponent>();
            active.health = retained;
            AttributeEffect effect = CreateEffect("Shared");
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            EffectHandle alive = survivor.ApplyEffect(effect).Value;
            EffectHandle held = handler.ApplyEffect(effect).Value;
            Assert.AreEqual(114f, retained.CurrentValue);
            if (activate)
            {
                Object.DestroyImmediate(stats);
                target.SetActive(true);
            }
            else
            {
                Object.Destroy(stats);
                yield return WaitUntilDestroyed(stats);
                for (
                    int frame = 0;
                    frame < CleanupUpdateLimit && retained.CurrentValue != 107f;
                    ++frame
                )
                {
                    yield return null;
                }
            }

            Assert.IsTrue(stats == null);
            Assert.AreEqual(activate, target.activeSelf);
            Assert.IsTrue(held.IsActive);
            Assert.AreEqual(107f, retained.CurrentValue);
            AssertCount(handler.GetComponent<TagHandler>(), 1);
            held.Remove();
            Assert.AreEqual(107f, retained.CurrentValue);
            AssertCount(handler.GetComponent<TagHandler>(), 0);
            alive.Remove();
            Assert.AreEqual(100f, retained.CurrentValue);
            AssertCount(survivor.GetComponent<TagHandler>(), 0);
        }

        private IEnumerator DestroyBeforeActivation(
            bool destroyTarget,
            bool activate,
            bool removeTags = false,
            bool replace = false
        )
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            TagHandler tags = target.GetComponent<TagHandler>();
            tags.ApplyTag(SharedTag);
            EffectLifetimeObserver observer = target.AddComponent<EffectLifetimeObserver>();
            GameObject control = CreateTrackedGameObject("ActiveControl");
            EffectLifetimeObserver active = control.AddComponent<EffectLifetimeObserver>();
            Assert.AreEqual(1, active.AwakeCount);
            Assert.AreEqual(0, observer.AwakeCount);

            AttributeEffect effect = CreateEffect("BeforeActivation");
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            CosmeticEffectData shared = CreateCosmetic(false);
            effect.cosmeticEffects.Add(shared);
            ReentrantCosmeticComponent presenter =
                shared.GetComponent<ReentrantCosmeticComponent>();
            presenter.OnApplyEffect(control);
            Attribute retained = null;
            int notifications = 0;
            if (destroyTarget)
            {
                // Adding a stats component also requires the handler to remain attached.
                TestAttributesComponent stats = target.AddComponent<TestAttributesComponent>();
                retained = stats.health;
                stats.OnAttributeModified += (_, _, _) => ++notifications;
                effect.modifications.Add(
                    new AttributeModification(
                        nameof(TestAttributesComponent.health),
                        ModificationAction.Addition,
                        7f
                    )
                );
            }

            EffectHandle replacement = default;
            int removed = 0;
            handler.OnEffectRemoved += _ => ++removed;
            bool maintenance = GlobalPoolRegistry.AutomaticMaintenanceEnabled;
            ReentrantEffectBehavior.ResetForTests();
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = false;
                GameObject behaviorTarget = null;
                GameObject cosmeticTarget = null;
                ReentrantEffectBehavior.RemoveHook = context => behaviorTarget = context.Target;
                ReentrantCosmeticComponent.RemoveHook = value => cosmeticTarget = value;
                EffectHandle handle = handler.ApplyEffect(effect).Value;
                EffectBehavior clone = Track(ReentrantEffectBehavior.Clones[0]);
                Assert.IsTrue(handle.IsActive);
                Assert.IsTrue(clone != null);
                AssertCount(tags, 2);
                Assert.AreEqual(2, presenter.AppliedTargetCount);
                if (destroyTarget)
                {
                    Assert.AreEqual(107f, retained.CurrentValue);
                    Assert.AreEqual(1, notifications);
                }

                Object victim = destroyTarget ? (Object)target : handler;
                if (removeTags)
                {
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: remove both before polling
                    Object.DestroyImmediate(tags); // UNH-SUPPRESS UNH001: leave the original target alive
                    Assert.IsTrue(handler == null);
                    Assert.IsTrue(tags == null);
                    if (replace)
                    {
                        tags = target.AddComponent<TagHandler>();
                        EffectHandler next = target.AddComponent<EffectHandler>();
                        AttributeEffect other = CreateEffect("Replacement");
                        other.effectTags.Add(SharedTag);
                        replacement = next.ApplyEffect(other).Value;
                        AssertCount(tags, 1);
                    }
                }
                else if (activate)
                {
                    Object.DestroyImmediate(victim); // UNH-SUPPRESS UNH001: activate before the next player update
                    target.SetActive(true);
                    Assert.AreEqual(1, observer.AwakeCount);
                    AssertCount(tags, 1);
                    Assert.AreEqual(1, removed);
                }
                else
                {
                    Object.Destroy(victim); // UNH-SUPPRESS UNH001: exercise deferred destruction before Awake
                    yield return WaitUntilDestroyed(victim);
                }

                Assert.IsFalse(handle.IsActive);
                yield return WaitUntilDestroyed(clone);
                Assert.IsTrue(clone == null);
                Assert.AreEqual(1, presenter.AppliedTargetCount);
                Assert.AreEqual(destroyTarget ? 0 : 1, ReentrantEffectBehavior.RemoveCount);
                Assert.AreEqual(destroyTarget ? 0 : 1, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(destroyTarget ? 0 : 1, removed);
                if (destroyTarget)
                {
                    Assert.AreEqual(0, observer.AwakeCount);
                    Assert.AreEqual(0, observer.DestroyCount);
                    Assert.AreEqual(100f, retained.CurrentValue);
                    Assert.AreEqual(1, notifications);
                }
                else
                {
                    Assert.IsTrue(target != null);
                    Assert.IsTrue(effect.behaviors[0] != null);
                    Assert.AreSame(target, behaviorTarget);
                    Assert.AreSame(target, cosmeticTarget);
                    Assert.AreEqual(activate, target.activeSelf);
                    if (replace)
                    {
                        Assert.IsTrue(replacement.IsActive);
                        AssertCount(tags, 1);
                        CollectionAssert.AreEqual(
                            new[] { replacement },
                            tags.GetHandlesWithTag(SharedTag)
                        );
                        replacement.Remove();
                        AssertCount(tags, 0);
                    }
                    else if (!removeTags)
                    {
                        AssertCount(tags, 1);
                        Assert.AreEqual(0, tags.GetHandlesWithTag(SharedTag).Count);
                    }
                }

                handler.RemoveAllEffects();
                handle.Remove();
                Assert.AreEqual(destroyTarget ? 0 : 1, removed);
                presenter.OnRemoveEffect(control);
                Assert.AreEqual(0, presenter.AppliedTargetCount);
                Object.Destroy(control); // UNH-SUPPRESS UNH001: confirm OnDestroy on the active control
                yield return WaitUntilDestroyed(control);
                Assert.AreEqual(1, active.DestroyCount);
            }
            finally
            {
                GlobalPoolRegistry.AutomaticMaintenanceEnabled = maintenance;
                ReentrantEffectBehavior.ResetForTests();
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
                replacement.Remove();
            }
        }

        private IEnumerator CleanUpInactiveApplications(bool destroyTarget)
        {
            EffectHandler handler = CreateInactiveHandler();
            GameObject target = handler.gameObject;
            TagHandler tags = target.GetComponent<TagHandler>();
            tags.ApplyTag(SharedTag);
            AttributeEffect effect = CreateEffect("Pending");
            effect.stackingMode = EffectStackingMode.Stack;
            effect.effectTags.Add(SharedTag);
            CosmeticEffectData shared = CreateCosmetic(false);
            effect.cosmeticEffects.Add(shared);
            ReentrantCosmeticComponent presenter =
                shared.GetComponent<ReentrantCosmeticComponent>();
            GameObject survivor = CreateTrackedGameObject("SurvivingTarget");
            presenter.OnApplyEffect(survivor);
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            int removed = 0;
            handler.OnEffectRemoved += _ => ++removed;
            ReentrantEffectBehavior.ResetForTests();
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                GameObject behaviorTarget = null;
                GameObject cosmeticTarget = null;
                ReentrantEffectBehavior.RemoveHook = context => behaviorTarget = context.Target;
                ReentrantCosmeticComponent.RemoveHook = value => cosmeticTarget = value;
                EffectHandle first = handler.ApplyEffect(effect).Value;
                EffectHandle second = handler.ApplyEffect(effect).Value;
                EffectBehavior firstClone = Track(ReentrantEffectBehavior.Clones[0]);
                EffectBehavior secondClone = Track(ReentrantEffectBehavior.Clones[1]);
                AssertCount(tags, 3);
                Assert.AreEqual(3, presenter.AppliedTargetCount);
                Assert.AreEqual(2, ReentrantCosmeticComponent.AppliedCount);
                Object victim = destroyTarget ? (Object)target : handler;
                Object.DestroyImmediate(victim); // UNH-SUPPRESS UNH001: explicit cleanup after missed OnDestroy
                Assert.IsTrue(handler == null);
                first.Dispose();
                second.Remove();
                Assert.AreEqual(0, removed);
                Assert.IsFalse(first.IsActive);
                Assert.IsFalse(second.IsActive);
                handler.RemoveEffect(first);
                handler.RemoveEffect(first);
                if (!destroyTarget)
                {
                    AssertCount(tags, 2);
                    Assert.AreEqual(1, removed);
                }
                handler.RemoveAllEffects();
                handler.RemoveAllEffects();
                handler.RemoveEffect(second);
                int callbacks = destroyTarget ? 0 : 2;
                Assert.AreEqual(callbacks, removed);
                Assert.AreEqual(callbacks, ReentrantEffectBehavior.RemoveCount);
                Assert.AreEqual(callbacks, ReentrantCosmeticComponent.RemovedCount);
                if (!destroyTarget)
                {
                    Assert.AreSame(target, behaviorTarget);
                    Assert.AreSame(target, cosmeticTarget);
                    AssertCount(tags, 1);
                    target.SetActive(true);
                    AssertCount(tags, 1);
                }

                Assert.AreEqual(1, presenter.AppliedTargetCount);
                presenter.OnRemoveEffect(survivor);
                Assert.AreEqual(0, presenter.AppliedTargetCount);
                yield return WaitUntilDestroyed(firstClone);
                Assert.IsTrue(firstClone == null);
                yield return WaitUntilDestroyed(secondClone);
                Assert.IsTrue(secondClone == null);
            }
            finally
            {
                ReentrantEffectBehavior.ResetForTests();
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        private IEnumerator InterruptBeforeAwake(bool cosmetic)
        {
            EffectHandler target = CreateInactiveHandler();
            AttributeEffect effect = CreateEffect("Pending");
            Object pending = null;
            int applied = 0;
            target.OnEffectApplied += _ => ++applied;
            ReentrantCosmeticComponent.ResetForTests();
            ReentrantEffectBehavior.ResetForTests();
            try
            {
                void Interrupt(Object clone)
                {
                    pending = Track(clone);
                    Object.DestroyImmediate(target.gameObject); // UNH-SUPPRESS UNH001: skip Awake and OnDestroy during activation
                }

                if (cosmetic)
                {
                    effect.cosmeticEffects.Add(CreateCosmetic(true));
                    ReentrantCosmeticComponent.EnableHook = clone => Interrupt(clone.gameObject);
                }
                else
                {
                    effect.behaviors.Add(
                        Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>())
                    );
                    ReentrantEffectBehavior.EnableHook = Interrupt;
                }

                EffectHandle interrupted = target.ApplyEffect(effect).Value;
                Assert.IsTrue(target == null);
                Assert.IsFalse(interrupted.IsActive);
                Assert.AreEqual(0, applied);
                Assert.AreEqual(0, ReentrantEffectBehavior.ApplyCount);
                Assert.AreEqual(0, ReentrantCosmeticComponent.AppliedCount);
                yield return WaitUntilDestroyed(pending);
                Assert.IsTrue(pending == null);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        private IEnumerator FailCosmeticCleanupCheck(bool delayedSibling)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("CleanupFailure");
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(SharedTag);
            CosmeticEffectData template = CreateCosmetic(true);
            template.gameObject.AddComponent<ProbeCosmeticComponent>().cleansSelf = delayedSibling;
            effect.cosmeticEffects.Add(template);
            InvalidOperationException failure = new("Cleanup check failed");
            GameObject clone = null;
            ResetCosmeticCounters();
            try
            {
                ReentrantCosmeticComponent.EnableHook = component =>
                    clone = Track(component.gameObject);
                EffectHandle hold = target.ApplyEffect(effect).Value;
                Assert.IsTrue(clone != null);
                ReentrantCosmeticComponent first = clone.GetComponent<ReentrantCosmeticComponent>();
                ProbeCosmeticComponent second = clone.GetComponent<ProbeCosmeticComponent>();
                List<GameObject> removals = second.removedTargets;
                ReentrantCosmeticComponent.CleanupCheckHook = () => throw failure;

                Assert.AreSame(
                    failure,
                    Assert.Throws<InvalidOperationException>(() => hold.Dispose())
                );
                Assert.IsFalse(hold.IsActive);
                AssertCount(target.GetComponent<TagHandler>(), 0);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, removals.Count);
                hold.Dispose();
                yield return WaitUntilDestroyed(delayedSibling ? (Object)first : clone);
                Assert.IsTrue(first == null);
                Assert.AreEqual(delayedSibling, second != null);
                Assert.AreEqual(delayedSibling, clone != null);
                Assert.AreEqual(1, removals.Count);
                Assert.IsTrue(template != null);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        private IEnumerator InterruptCosmeticCallback(bool throws)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("InterruptedClone");
            effect.durationType = ModifierDurationType.Infinite;
            CosmeticEffectData template = CreateCosmetic(true);
            template.gameObject.AddComponent<RecordingCosmeticComponent>().cleansSelf = true;
            effect.cosmeticEffects.Add(template);
            List<GameObject> clones = new();
            EffectHandle replacement = default;
            InvalidOperationException failure = throws ? new("Interrupted clone") : null;
            ResetCosmeticCounters();
            try
            {
                ReentrantCosmeticComponent.EnableHook = clone =>
                    clones.Add(Track(clone.gameObject));
                ReentrantCosmeticComponent.ApplyHook = _ =>
                {
                    ReentrantCosmeticComponent.ApplyHook = null;
                    if (failure != null)
                    {
                        throw failure;
                    }
                    target.RemoveAllEffects();
                };
                ReentrantCosmeticComponent.RemoveHook = _ =>
                {
                    ReentrantCosmeticComponent.RemoveHook = null;
                    replacement = target.ApplyEffect(effect).Value;
                };
                AssertCosmeticInterruption(target, effect, failure);

                Assert.AreEqual(2, clones.Count);
                Assert.IsTrue(replacement.IsActive);
                Assert.AreEqual(2, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(1, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, RecordingCosmeticComponent.AppliedCount);
                Assert.AreEqual(0, RecordingCosmeticComponent.RemovedCount);
                yield return WaitUntilDestroyed(clones[0]);
                Assert.IsTrue(clones[0] == null);
                Assert.IsTrue(clones[1] != null);
                replacement.Dispose();
                Assert.AreEqual(2, ReentrantCosmeticComponent.RemovedCount);
                Assert.AreEqual(1, RecordingCosmeticComponent.RemovedCount);
                yield return WaitUntilDestroyed(clones[1]);
                Assert.IsTrue(clones[1] == null);
                Assert.IsTrue(template != null);
            }
            finally
            {
                ResetCosmeticCounters();
            }
        }

        private IEnumerator InterruptCosmeticClone(bool duringParenting)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateEffect("Cosmetic");
            CosmeticEffectData source = CreateCosmetic(true);
            effect.cosmeticEffects.Add(source);
            EffectHandle interrupted = default;
            GameObject pending = null;
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                void Interrupt(ReentrantCosmeticComponent clone)
                {
                    ReentrantCosmeticComponent.EnableHook = null;
                    ReentrantCosmeticComponent.ParentHook = null;
                    pending = Track(clone.gameObject);
                    interrupted = target.GetActiveEffects()[0];
                    target.RemoveEffect(interrupted);
                }

                if (duringParenting)
                {
                    ReentrantCosmeticComponent.ParentHook = Interrupt;
                }
                else
                {
                    ReentrantCosmeticComponent.EnableHook = Interrupt;
                }

                EffectHandle original = target.ApplyEffect(effect).Value;
                Assert.IsTrue(interrupted.Equals(original));
                Assert.IsFalse(original.IsActive);
                Assert.AreEqual(0, ReentrantCosmeticComponent.AppliedCount);
                Assert.AreEqual(0, ReentrantCosmeticComponent.RemovedCount);
                Assert.IsEmpty(target.GetActiveEffects());
                yield return WaitUntilDestroyed(pending);
                Assert.IsTrue(pending == null);
                Assert.IsTrue(source != null);
            }
            finally
            {
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        private AttributeEffect CreateInstantHealthChange()
        {
            AttributeEffect instant = CreateEffect("Instant");
            instant.durationType = ModifierDurationType.Instant;
            instant.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    7f
                )
            );
            return instant;
        }

        private EffectHandler CreateInactiveHandler()
        {
            GameObject template = CreateTrackedGameObject("NeverActive");
            template.SetActive(false);
            GameObject inactive = Track(Object.Instantiate(template));
            Assert.IsFalse(inactive.activeInHierarchy);
            return inactive.AddComponent<EffectHandler>();
        }

        private CosmeticEffectData CreateCosmetic(bool instanced)
        {
            GameObject template = CreateTrackedGameObject("Cosmetic");
            CosmeticEffectData data = template.AddComponent<CosmeticEffectData>();
            template.AddComponent<ReentrantCosmeticComponent>().requireInstance = instanced;
            return data;
        }

        private EffectHandler CreateHandler()
        {
            return CreateTrackedGameObject("Effects", typeof(EffectHandler))
                .GetComponent<EffectHandler>();
        }
    }
}
