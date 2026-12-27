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
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class EffectApplicationTests : TagsTestBase
    {
        private const string SharedTag = "Paused";
        private const float AuthoredSeconds = 9f;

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

        [TestCase(true, TestName = "RemovalTarget.DestroyDuringTagCallback.KeepsSurvivingTarget")]
        [TestCase(false, TestName = "RemovalTarget.DestroyDuringEvent.KeepsSurvivingTarget")]
        public void ReplacementCallbacksCanReadTheTargetAfterHandlerDestruction(bool duringTag)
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
                }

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
