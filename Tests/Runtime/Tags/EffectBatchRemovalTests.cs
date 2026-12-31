// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper.Logging;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Helper;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;
    using WallstopStudios.UnityHelpers.Utils;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class EffectBatchRemovalTests : TagsTestBase, IWallstopLogSink
    {
        private const string Blocked = "Blocked";

        private Func<WallstopLogRecord, bool> _captureReport;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowFirstFailure(Exception failure)
        {
            throw failure;
        }

        private static void WithPurge<T>(PurgeTrigger trigger, Action onPurge, Action release)
        {
            WallstopGenericPool<List<T>> pool = Buffers<T>.List;
            int originalMax = pool.MaxPoolSize;
            int originalMin = pool.MinRetainCount;
            int originalWarm = pool.WarmRetainCount;
            int originalLimit = pool.MaxPurgesPerOperation;
            float originalIdle = pool.IdleTimeoutSeconds;
            bool originalIntelligent = pool.UseIntelligentPurging;
            PurgeTrigger originalTriggers = pool.Triggers;
            Action<List<T>, PurgeReason> originalCallback = pool.OnPurge;
            int callbacks = 0;
            try
            {
                pool.Triggers = PurgeTrigger.Explicit;
                pool.MaxPoolSize = 0;
                pool.MinRetainCount = 0;
                pool.WarmRetainCount = 0;
                pool.MaxPurgesPerOperation = 1;
                pool.IdleTimeoutSeconds = 0;
                pool.UseIntelligentPurging = false;
                using (pool.Get())
                using (pool.Get()) { }
                Assert.GreaterOrEqual(pool.CurrentPooledCount, 2);
                pool.OnPurge = (_, _) =>
                {
                    ++callbacks;
                    pool.OnPurge = null;
                    onPurge();
                };
                pool.MaxPoolSize = 1;
                pool.Triggers = trigger;
                release();

                // Confirm the callback was armed even when the batch needed no list.
                if (trigger == PurgeTrigger.OnRent && callbacks == 0)
                {
                    using (pool.Get()) { }
                }
            }
            finally
            {
                pool.OnPurge = originalCallback;
                pool.Triggers = originalTriggers;
                pool.MaxPoolSize = originalMax;
                pool.MinRetainCount = originalMin;
                pool.WarmRetainCount = originalWarm;
                pool.MaxPurgesPerOperation = originalLimit;
                pool.IdleTimeoutSeconds = originalIdle;
                pool.UseIntelligentPurging = originalIntelligent;
            }
            Assert.AreEqual(1, callbacks);
        }

        [Test]
        public void RemoveEffectsUsesOriginalSelectionWhenCallbackReusesList()
        {
            EffectHandler target = CreateHandler();
            EffectHandler other = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle second = target.ApplyEffect(effect).Value;
            EffectHandle foreign = other.ApplyEffect(effect).Value;
            List<EffectHandle> selection = new() { first, foreign, second, first };
            List<EffectHandle> removed = new();
            EffectHandle replacement = default;
            void ReuseList(EffectHandle handle)
            {
                removed.Add(handle);
                if (handle.Equals(first))
                {
                    selection.Clear();
                    replacement = target.ApplyEffect(effect).Value;
                    selection.Add(replacement);
                }
            }

            target.OnEffectRemoved += ReuseList;
            try
            {
                target.gameObject.RemoveEffects(selection);
            }
            finally
            {
                target.OnEffectRemoved -= ReuseList;
            }

            CollectionAssert.AreEqual(new[] { first, second }, removed);
            CollectionAssert.AreEqual(new[] { replacement }, selection);
            Assert.IsTrue(replacement.IsActive);
            Assert.IsTrue(foreign.IsActive);
            Assert.AreEqual(1, target.GetEffectStackCount(effect));
            replacement.Remove();
            Assert.IsFalse(target.HasTag(Blocked));
            Assert.IsTrue(other.HasTag(Blocked));
        }

        [TestCase(false, false, TestName = "RentCallback.Target")]
        [TestCase(true, false, TestName = "RentCallback.OwnedList")]
        [TestCase(true, true, TestName = "RentCallback.OwnedDictionary")]
        public void BatchCapturesSelectionBeforePoolCallbacks(bool owned, bool keyed)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle second = target.ApplyEffect(effect).Value;
            EffectHandle replacement = target.ApplyEffect(effect).Value;
            List<EffectHandle> list = new() { first, second };
            Dictionary<int, EffectHandle> map = new() { [0] = first, [1] = second };
            void Reuse(EffectHandle removed)
            {
                if (removed.Equals(first))
                {
                    list.Clear();
                    list.Add(replacement);
                    map.Clear();
                    map.Add(0, replacement);
                }
            }

            void Release()
            {
                if (keyed)
                {
                    EffectHandle.RemoveAllAndClear(map);
                }
                else if (owned)
                {
                    EffectHandle.RemoveAllAndClear(list);
                }
                else
                {
                    target.RemoveEffects(list);
                }
            }

            target.OnEffectRemoved += Reuse;
            try
            {
                WithPurge<EffectHandle>(PurgeTrigger.OnRent, first.Remove, Release);
            }
            finally
            {
                target.OnEffectRemoved -= Reuse;
            }

            Assert.IsFalse(first.IsActive);
            Assert.IsFalse(second.IsActive);
            Assert.IsTrue(replacement.IsActive);
            CollectionAssert.AreEqual(new[] { replacement }, list);
            CollectionAssert.AreEqual(new[] { replacement }, map.Values);
        }

        [UnityTest]
        public IEnumerator ReturningTheLastStackCanDestroyTheHandlerAfterCleanup()
        {
            return VerifyDestructionOnReturn<EffectHandle>();
        }

        [UnityTest]
        public IEnumerator ReturningPeriodicStateCanDestroyTheHandlerAfterCleanup()
        {
            return VerifyDestructionOnReturn<PeriodicEffectRuntimeState>();
        }

        [TestCase(false, false, TestName = "TargetBatch.ReusedException")]
        [TestCase(true, false, TestName = "OwnedList.ReusedException")]
        [TestCase(false, true, TestName = "TargetBatch.ReusedExceptionDuringReturn")]
        [TestCase(true, true, TestName = "OwnedList.ReusedExceptionDuringReturn")]
        public void BatchKeepsFirstThrowSiteWhenSubscribersReuseAnException(
            bool owned,
            bool onReturn
        )
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            List<EffectHandle> handles = new()
            {
                target.ApplyEffect(effect).Value,
                target.ApplyEffect(onReturn ? CreateHold() : effect).Value,
            };
            InvalidOperationException shared = new("Shared failure");
            int removals = 0;
            void First(EffectHandle handle)
            {
                ++removals;
                target.OnEffectRemoved -= First;
                target.OnEffectRemoved += Later;
                ThrowFirstFailure(shared);
            }

            void Later(EffectHandle handle)
            {
                ++removals;
                throw shared;
            }

            void Release()
            {
                if (owned)
                {
                    EffectHandle.RemoveAllAndClear(handles);
                }
                else
                {
                    target.RemoveEffects(handles);
                }
            }

            void CheckFailure()
            {
                Assert.AreSame(shared, Assert.Throws<InvalidOperationException>(Release));
            }

            target.OnEffectRemoved += First;
            try
            {
                if (onReturn)
                {
                    // The second removal runs inside the pool callback, which catches its error.
                    WithPurge<EffectHandle>(PurgeTrigger.OnReturn, handles[1].Remove, CheckFailure);
                }
                else
                {
                    ExpectWallstopLog(
                        LogType.Error,
                        new Regex("Effect teardown raised a second exception")
                    );
                    CheckFailure();
                }
            }
            finally
            {
                target.OnEffectRemoved -= First;
                target.OnEffectRemoved -= Later;
            }

            Assert.AreEqual(2, removals);
            Assert.IsFalse(target.HasTag(Blocked));
#if UNITY_EDITOR
            StringAssert.Contains(nameof(ThrowFirstFailure), shared.StackTrace);
#endif
        }

        [TestCase(false, TestName = "Direct.ReusedExceptionInBehavior")]
        [TestCase(true, TestName = "TargetBatch.ReusedExceptionInBehavior")]
        public void RemovalKeepsFirstThrowSiteAcrossBehaviorCleanup(bool batch)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            InvalidOperationException shared = new("Shared removal failure");
            void FailFirst(EffectHandle handle)
            {
                ThrowFirstFailure(shared);
            }

            ReentrantEffectBehavior.ResetForTests();
            try
            {
                EffectHandle held = target.ApplyEffect(effect).Value;
                Track(ReentrantEffectBehavior.Clones[0]);
                target.OnEffectRemoved += FailFirst;
                ReentrantEffectBehavior.RemoveHook = _ => throw shared;
                ExpectWallstopLog(
                    LogType.Error,
                    new Regex("Effect teardown raised a second exception")
                );
                void Release()
                {
                    if (batch)
                    {
                        target.RemoveEffects(new List<EffectHandle> { held });
                    }
                    else
                    {
                        held.Remove();
                    }
                }

                Assert.AreSame(shared, Assert.Throws<InvalidOperationException>(Release));
                Assert.AreEqual(1, ReentrantEffectBehavior.RemoveCount);
                Assert.IsFalse(held.IsActive);
#if UNITY_EDITOR
                StringAssert.Contains(nameof(ThrowFirstFailure), shared.StackTrace);
#endif
            }
            finally
            {
                target.OnEffectRemoved -= FailFirst;
                ReentrantEffectBehavior.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        [Test]
        public void BatchReportsAllPhaseFailuresInOrderAfterRemovingEveryStack()
        {
            EffectHandler target = CreateHandler();
            TestAttributesComponent stats =
                target.gameObject.AddComponent<TestAttributesComponent>();
            TagHandler tags = target.GetComponent<TagHandler>();
            AttributeEffect effect = CreateHold();
            effect.effectTags.Add("Second");
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.health),
                    ModificationAction.Addition,
                    1f
                )
            );
            effect.modifications.Add(
                new AttributeModification(
                    nameof(TestAttributesComponent.armor),
                    ModificationAction.Addition,
                    1f
                )
            );
            List<EffectHandle> handles = new()
            {
                target.ApplyEffect(effect).Value,
                target.ApplyEffect(effect).Value,
                target.ApplyEffect(effect).Value,
            };
            Assert.AreEqual(103f, stats.health.CurrentValue);
            Assert.AreEqual(53f, stats.armor.CurrentValue);

            int removals = 0;
            List<Exception> failures = new();
            List<(int count, Exception error)> reports = new();
            void Fail(string phase)
            {
                InvalidOperationException error = new(phase);
                failures.Add(error);
                throw error;
            }
            void OnRemoved(EffectHandle handle)
            {
                ++removals;
                if (removals <= 2)
                {
                    Fail("Removed");
                }
            }
            void OnTag(string tag, uint count)
            {
                if (count == 1)
                {
                    Fail(tag);
                }
            }
            void OnAttribute(string field, float before, float after)
            {
                if (removals == 1)
                {
                    Fail(field);
                }
            }
            _captureReport = record =>
            {
                if (!failures.Contains(record.Exception))
                {
                    return false;
                }

                reports.Add((removals, record.Exception));
                return true;
            };
            target.OnEffectRemoved += OnRemoved;
            tags.OnTagCountChanged += OnTag;
            stats.OnAttributeModified += OnAttribute;
            try
            {
                using LogSinkScope capture = WallstopStudiosLogger.PushSink(this);
                Exception observed = Assert.Throws<InvalidOperationException>(() =>
                    target.RemoveEffects(handles)
                );
                Assert.AreSame(failures[0], observed);
            }
            finally
            {
                target.OnEffectRemoved -= OnRemoved;
                tags.OnTagCountChanged -= OnTag;
                stats.OnAttributeModified -= OnAttribute;
                _captureReport = null;
            }

            Assert.AreEqual(3, removals);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.IsFalse(target.HasTag(Blocked));
            Assert.IsFalse(target.HasTag("Second"));
            Assert.AreEqual(6, failures.Count);
            Assert.AreEqual(IsWallstopLogCompiledIn(LogType.Error) ? 5 : 0, reports.Count);
            for (int i = 0; i < reports.Count; ++i)
            {
                Assert.AreEqual(3, reports[i].count);
                Assert.AreSame(failures[i + 1], reports[i].error);
            }
        }

        [Test]
        public void OwnedBatchReportsLaterFailuresInOrderAfterAllTargetsFinish()
        {
            EffectHandler target = CreateHandler();
            EffectHandler other = CreateHandler();
            AttributeEffect effect = CreateHold();
            List<EffectHandle> handles = new()
            {
                target.ApplyEffect(effect).Value,
                other.ApplyEffect(effect).Value,
                target.ApplyEffect(effect).Value,
                other.ApplyEffect(effect).Value,
            };
            InvalidOperationException[] errors = { new("First"), new("Second"), new("Third") };
            int removals = 0;
            List<(int count, WallstopLogRecord record)> reports = new();
            void Interrupt(EffectHandle handle)
            {
                ++removals;
                if (removals <= errors.Length)
                {
                    throw errors[removals - 1];
                }
            }

            _captureReport = record =>
            {
                if (
                    !ReferenceEquals(record.Context, target)
                    && !ReferenceEquals(record.Context, other)
                )
                {
                    return false;
                }

                reports.Add((removals, record));
                return true;
            };
            target.OnEffectRemoved += Interrupt;
            other.OnEffectRemoved += Interrupt;
            try
            {
                using LogSinkScope capture = WallstopStudiosLogger.PushSink(this);
                Assert.AreSame(
                    errors[0],
                    Assert.Throws<InvalidOperationException>(() =>
                        EffectHandle.RemoveAllAndClear(handles)
                    )
                );
            }
            finally
            {
                target.OnEffectRemoved -= Interrupt;
                other.OnEffectRemoved -= Interrupt;
                _captureReport = null;
            }

            Assert.AreEqual(4, removals);
            Assert.IsFalse(target.HasTag(Blocked));
            Assert.IsFalse(other.HasTag(Blocked));
            Assert.AreEqual(IsWallstopLogCompiledIn(LogType.Error) ? 2 : 0, reports.Count);
            for (int i = 0; i < reports.Count; ++i)
            {
                Assert.AreEqual(4, reports[i].count);
                Assert.AreSame(i == 0 ? other : target, reports[i].record.Context);
                Assert.AreSame(errors[i + 1], reports[i].record.Exception);
            }
        }

        [Test]
        public void FailedReapplicationKeepsOriginalFailureWhenRollbackCannotBeLogged()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle last = target.ApplyEffect(effect).Value;
            List<EffectHandle> selection = new() { first, last };
            InvalidOperationException original = new("Application failed");
            EffectHandle nested = default;
            int removals = 0;
            void Reject(EffectHandle handle)
            {
                nested = handle;
                ThrowFirstFailure(original);
            }

            void Interrupt(EffectHandle handle)
            {
                ++removals;
                if (handle.Equals(first))
                {
                    target.TryApplyEffect(effect, out _);
                }
                else if (handle.Equals(nested))
                {
                    throw new UnformattableJobException();
                }
            }

            ExpectWallstopLog(
                LogType.Error,
                new Regex("Rolling back a failed application .* raised a second exception.*details")
            );
            target.OnEffectApplied += Reject;
            target.OnEffectRemoved += Interrupt;
            try
            {
                Assert.AreSame(
                    original,
                    Assert.Throws<InvalidOperationException>(() => target.RemoveEffects(selection))
                );
            }
            finally
            {
                target.OnEffectRemoved -= Interrupt;
                target.OnEffectApplied -= Reject;
            }

            Assert.AreEqual(3, removals);
            Assert.IsFalse(nested.IsActive);
            Assert.IsFalse(target.HasTag(Blocked));
#if UNITY_EDITOR
            StringAssert.Contains(nameof(ThrowFirstFailure), original.StackTrace);
#endif
        }

        [Test]
        public void RemoveEffectsFinishesBeforeReportingFailure()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle second = target.ApplyEffect(effect).Value;
            List<EffectHandle> selection = new() { first, second };
            InvalidOperationException failure = new("Interrupted cleanup");
            void InterruptFirst(EffectHandle handle)
            {
                if (handle.Equals(first))
                {
                    throw failure;
                }
            }

            target.OnEffectRemoved += InterruptFirst;
            try
            {
                Assert.AreSame(
                    failure,
                    Assert.Throws<InvalidOperationException>(() => target.RemoveEffects(selection))
                );
            }
            finally
            {
                target.OnEffectRemoved -= InterruptFirst;
            }

            Assert.IsFalse(first.IsActive);
            Assert.IsFalse(second.IsActive);
            Assert.IsFalse(target.HasTag(Blocked));
            CollectionAssert.AreEqual(new[] { first, second }, selection);
        }

        [TestCase(false, TestName = "SingleSelection.KeepsReplacementAfterFailure")]
        [TestCase(true, TestName = "SingleOwnedHandle.KeepsReplacementAfterFailure")]
        public void SingleRemovalKeepsNewGrantWhenCallbackThrows(bool owned)
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle original = target.ApplyEffect(effect).Value;
            List<EffectHandle> selection = new() { original };
            InvalidOperationException failure = new("Interrupted cleanup");
            EffectHandle replacement = default;
            void Replace(EffectHandle removed)
            {
                replacement = target.ApplyEffect(effect).Value;
                selection.Add(replacement);
                throw failure;
            }

            void Release()
            {
                if (owned)
                {
                    EffectHandle.RemoveAllAndClear(selection);
                }
                else
                {
                    target.RemoveEffects(selection);
                }
            }

            target.OnEffectRemoved += Replace;
            try
            {
                Assert.AreSame(failure, Assert.Throws<InvalidOperationException>(Release));
            }
            finally
            {
                target.OnEffectRemoved -= Replace;
            }

            CollectionAssert.AreEqual(
                owned ? new[] { replacement } : new[] { original, replacement },
                selection
            );
            Assert.IsFalse(original.IsActive);
            Assert.IsTrue(replacement.IsActive);
            Assert.AreEqual(1, target.GetEffectStackCount(effect));
            replacement.Remove();
            Assert.IsFalse(target.HasTag(Blocked));
        }

        [Test]
        public void SingleOwnedRemovalReportsTagFailuresAfterReplacement()
        {
            EffectHandler target = CreateHandler();
            TagHandler tags = target.GetComponent<TagHandler>();
            AttributeEffect effect = CreateHold();
            effect.effectTags.Add("Second");
            EffectHandle held = target.ApplyEffect(effect).Value;
            List<EffectHandle> handles = new() { held };
            InvalidOperationException first = new("First tag");
            InvalidOperationException second = new("Second tag");
            int removedTags = 0;
            int reports = 0;
            bool replacementVisible = false;
            EffectHandle replacement = default;

            void Fail(string tag)
            {
                ++removedTags;
                throw removedTags == 1 ? first : second;
            }
            void Replace(EffectHandle removed)
            {
                replacement = target.ApplyEffect(effect).Value;
                handles.Add(replacement);
            }
            _captureReport = record =>
            {
                if (!ReferenceEquals(record.Exception, second))
                {
                    return false;
                }

                ++reports;
                replacementVisible = replacement.IsActive;
                return true;
            };
            tags.OnTagRemoved += Fail;
            target.OnEffectRemoved += Replace;
            try
            {
                using LogSinkScope capture = WallstopStudiosLogger.PushSink(this);
                Assert.AreSame(
                    first,
                    Assert.Throws<InvalidOperationException>(() =>
                        EffectHandle.RemoveAllAndClear(handles)
                    )
                );
            }
            finally
            {
                tags.OnTagRemoved -= Fail;
                target.OnEffectRemoved -= Replace;
                _captureReport = null;
            }

            Assert.AreEqual(2, removedTags);
            Assert.IsFalse(held.IsActive);
            Assert.IsTrue(replacement.IsActive);
            CollectionAssert.AreEqual(new[] { replacement }, handles);
            bool logging = IsWallstopLogCompiledIn(LogType.Error);
            Assert.AreEqual(logging ? 1 : 0, reports);
            Assert.AreEqual(logging, replacementVisible);
            replacement.Remove();
        }

        [TestCase(false, TestName = "TargetBatch.UnformattableFailure")]
        [TestCase(true, TestName = "TargetBatch.RejectedDiagnostic")]
        public void TargetBatchSurvivesDiagnosticFailure(bool refuseLog)
        {
            VerifyDiagnosticFailure(refuseLog, (target, handles) => target.RemoveEffects(handles));
        }

        [TestCase(false, TestName = "OwnedList.UnformattableFailure")]
        [TestCase(true, TestName = "OwnedList.RejectedDiagnostic")]
        public void OwnedListSurvivesDiagnosticFailure(bool refuseLog)
        {
            VerifyDiagnosticFailure(refuseLog, (_, handles) =>
                EffectHandle.RemoveAllAndClear(handles)
            );
        }

        [TestCase(false, TestName = "OwnedDictionary.UnformattableFailure")]
        [TestCase(true, TestName = "OwnedDictionary.RejectedDiagnostic")]
        public void OwnedDictionarySurvivesDiagnosticFailure(bool refuseLog)
        {
            VerifyDiagnosticFailure(refuseLog, (_, handles) =>
            {
                Dictionary<int, EffectHandle> map = new();
                foreach (EffectHandle handle in handles)
                {
                    map.Add(map.Count, handle);
                }
                EffectHandle.RemoveAllAndClear(map);
            });
        }

        [Test]
        public void FilteredTargetStillFinishesWithoutPublishingDiagnostics()
        {
            VerifyDiagnosticFailure(
                true,
                (target, handles) => target.RemoveEffects(handles),
                filtered: true
            );
        }

        [TestCase(false, TestName = "OwnedBatch.List.KeepsReplacementAfterFailures")]
        [TestCase(true, TestName = "OwnedBatch.Dictionary.KeepsReplacementAfterFailures")]
        public void OwnedBatchFinishesAcrossTargetsBeforeReportingFirstFailure(bool keyed)
        {
            EffectHandler target = CreateHandler();
            EffectHandler other = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle unrelated = target.ApplyEffect(effect).Value;
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle second = other.ApplyEffect(effect).Value;
            EffectHandle third = target.ApplyEffect(effect).Value;
            List<EffectHandle> list = new() { first, second, third };
            Dictionary<int, EffectHandle> map = new()
            {
                [0] = first,
                [1] = second,
                [2] = third,
            };
            InvalidOperationException failure = new("First subscriber failed");
            List<EffectHandle> removed = new();
            EffectHandle replacement = default;
            int visible = -1;
            void Interrupt(EffectHandle handle)
            {
                removed.Add(handle);
                if (removed.Count == 1)
                {
                    visible = keyed ? map.Count : list.Count;
                    replacement = other.ApplyEffect(effect).Value;
                    if (keyed)
                    {
                        map.Add(0, replacement);
                    }
                    else
                    {
                        list.Add(replacement);
                    }

                    throw failure;
                }

                if (removed.Count == 2)
                {
                    throw new InvalidOperationException("Second subscriber failed");
                }
            }

            void Release()
            {
                if (keyed)
                {
                    EffectHandle.RemoveAllAndClear(map);
                }
                else
                {
                    EffectHandle.RemoveAllAndClear(list);
                }
            }

            target.OnEffectRemoved += Interrupt;
            other.OnEffectRemoved += Interrupt;
            try
            {
                ExpectWallstopLog(
                    LogType.Error,
                    new Regex("Effect teardown raised a second exception")
                );
                Assert.AreSame(failure, Assert.Throws<InvalidOperationException>(Release));
            }
            finally
            {
                target.OnEffectRemoved -= Interrupt;
                other.OnEffectRemoved -= Interrupt;
            }

            CollectionAssert.AreEquivalent(new[] { first, second, third }, removed);
            Assert.AreEqual(0, visible);
            Assert.AreEqual(1, keyed ? map.Count : list.Count);
            if (keyed)
            {
                Assert.IsTrue(map.TryGetValue(0, out EffectHandle recorded));
                Assert.IsTrue(replacement.Equals(recorded));
            }
            else
            {
                Assert.IsTrue(replacement.Equals(list[0]));
            }
            Assert.IsTrue(replacement.IsActive);
            Assert.IsTrue(unrelated.IsActive);
            Assert.AreEqual(1, target.GetEffectStackCount(effect));
            Assert.AreEqual(1, other.GetEffectStackCount(effect));
            Release();
            Assert.AreEqual(0, keyed ? map.Count : list.Count);
            Assert.IsFalse(other.HasTag(Blocked));
            Assert.IsTrue(target.HasTag(Blocked));
        }

        [Test]
        public void NestedRemovalOfPendingAndNewHandlesKeepsLatestGrant()
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle first = target.ApplyEffect(effect).Value;
            EffectHandle second = target.ApplyEffect(effect).Value;
            EffectHandle latest = default;
            List<EffectHandle> list = new() { first, second, first };
            List<EffectHandle> removed = new();
            void Reenter(EffectHandle handle)
            {
                removed.Add(handle);
                if (handle.Equals(first))
                {
                    list.Add(first);
                    list.Add(second);
                    EffectHandle.RemoveAllAndClear(list);
                }
                else if (handle.Equals(second))
                {
                    latest = target.ApplyEffect(effect).Value;
                    list.Add(latest);
                }
            }

            target.OnEffectRemoved += Reenter;
            try
            {
                EffectHandle.RemoveAllAndClear(list);
            }
            finally
            {
                target.OnEffectRemoved -= Reenter;
            }

            CollectionAssert.AreEqual(new[] { first, second }, removed);
            CollectionAssert.AreEqual(new[] { latest }, list);
            Assert.IsTrue(latest.IsActive);
            Assert.AreEqual(1, target.GetEffectStackCount(effect));
        }

        [TestCase(false, false, TestName = "OwnedList.HandlerLostDuringRemoval")]
        [TestCase(true, false, TestName = "OwnedDictionary.HandlerLostDuringRemoval")]
        [TestCase(false, true, TestName = "OwnedList.HandlerLostBeforeRemoval")]
        [TestCase(true, true, TestName = "OwnedDictionary.HandlerLostBeforeRemoval")]
        public void OwnedBatchReleasesPendingTagsAfterLosingTheHandler(bool keyed, bool before)
        {
            GameObject template = CreateTrackedGameObject("Dormant");
            template.SetActive(false);
            GameObject host = Track(Object.Instantiate(template));
            EffectHandler handler = host.AddComponent<EffectHandler>();
            TagHandler tags = host.GetComponent<TagHandler>();
            tags.ApplyTag(Blocked);
            AttributeEffect effect = CreateHold();
            EffectHandle first = handler.ApplyEffect(effect).Value;
            EffectHandle second = handler.ApplyEffect(effect).Value;
            List<EffectHandle> list = new() { first, second };
            Dictionary<int, EffectHandle> map = new() { [0] = first, [1] = second };

            InvalidOperationException failure = new("Destroyed during removal");
            int removals = 0;
            void Interrupt(EffectHandle handle)
            {
                ++removals;
                if (removals == 1 && !before)
                {
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: interrupt removal before Awake
                    throw failure;
                }
            }
            void Release()
            {
                if (keyed)
                {
                    EffectHandle.RemoveAllAndClear(map);
                }
                else
                {
                    EffectHandle.RemoveAllAndClear(list);
                }
            }

            handler.OnEffectRemoved += Interrupt;
            try
            {
                if (before)
                {
                    Object.DestroyImmediate(handler); // UNH-SUPPRESS UNH001: retain the managed owner after destruction
                    first.Dispose();
                    second.Remove();
                    Assert.AreEqual(0, removals);
                    Release();
                }
                else
                {
                    Assert.AreSame(failure, Assert.Throws<InvalidOperationException>(Release));
                }
            }
            finally
            {
                handler.OnEffectRemoved -= Interrupt;
            }

            Assert.AreEqual(2, removals);
            Assert.IsTrue(handler == null);
            Assert.IsTrue(tags.TryGetTagCount(Blocked, out int count));
            Assert.AreEqual(1, count);
            Assert.AreEqual(0, keyed ? map.Count : list.Count);
        }

        [Test]
        public void OwnedBatchIgnoresDeadAndDuplicateHandlesAndReleasesInactiveTarget()
        {
            EffectHandler target = CreateHandler();
            EffectHandler other = CreateHandler();
            AttributeEffect effect = CreateHold();
            EffectHandle ended = target.ApplyEffect(effect).Value;
            ended.Remove();
            EffectHandle current = target.ApplyEffect(effect).Value;
            EffectHandle lost = other.ApplyEffect(effect).Value;
            Object.DestroyImmediate(other.gameObject); // UNH-SUPPRESS UNH001: release a batch after losing one of its targets
            target.gameObject.SetActive(false);
            Dictionary<int, EffectHandle> map = new()
            {
                [0] = default,
                [1] = EffectHandle.CreateInstance(effect),
                [2] = ended,
                [3] = lost,
                [4] = current,
                [5] = current,
            };

            int removals = 0;
            target.OnEffectRemoved += _ => ++removals;
            EffectHandle.RemoveAllAndClear(map);
            Assert.IsEmpty(map);
            Assert.AreEqual(1, removals);
            Assert.IsFalse(current.IsActive);
            Assert.IsFalse(target.HasTag(Blocked));
        }

        [Test]
        public void EmptyOrMissingSelectionsLeaveTheTargetAlone()
        {
            EffectHandler target = CreateHandler();
            EffectHandle held = target.ApplyEffect(CreateHold()).Value;
            List<EffectHandle> selection = new() { held };
            GameObject bare = CreateTrackedGameObject("Bare");
            bare.RemoveEffects(selection);
            Assert.IsFalse(bare.TryGetComponent(out EffectHandler _));
            AttributeUtilities.RemoveEffects(null, selection);
            target.RemoveEffects(null);
            target.RemoveEffects(new List<EffectHandle>());
            EffectHandle.RemoveAllAndClear(null);
            EffectHandle.RemoveAllAndClear<int>(null);
            EffectHandle.RemoveAllAndClear(new List<EffectHandle>());
            EffectHandle.RemoveAllAndClear(new Dictionary<int, EffectHandle>());

            Assert.IsTrue(held.IsActive);
            target.RemoveEffects(selection);
            Assert.IsFalse(held.IsActive);
            Assert.IsTrue(held.Equals(selection[0]));
        }

        [Test]
        public void WarmBatchesReleaseWithoutAllocations()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            GameObject host = target.gameObject;
            List<EffectHandle> selection = new(2);
            Dictionary<int, EffectHandle> keyed = new(2);
            int removals = 0;
            target.OnEffectRemoved += _ => ++removals;
            void Exercise()
            {
                selection.Add(target.ApplyEffect(effect).Value);
                selection.Add(target.ApplyEffect(effect).Value);
                host.RemoveEffects(selection);
                selection.Clear();

                selection.Add(target.ApplyEffect(effect).Value);
                selection.Add(target.ApplyEffect(effect).Value);
                EffectHandle.RemoveAllAndClear(selection);

                keyed.Add(0, target.ApplyEffect(effect).Value);
                keyed.Add(1, target.ApplyEffect(effect).Value);
                EffectHandle.RemoveAllAndClear(keyed);
            }

            Exercise();
            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(Exercise));
            Assert.AreEqual(6 * (1 + ThreadAllocationCounter.MinimumSampleCount), removals);
            Assert.IsFalse(target.HasTag(Blocked));
        }

        private IEnumerator VerifyDestructionOnReturn<T>()
        {
            EffectHandler target = CreateHandler();
            GameObject host = target.gameObject;
            AttributeEffect effect = CreateHold();
            effect.periodicEffects.Add(new PeriodicEffectDefinition { initialDelay = 60f });
            GameObject template = CreateTrackedGameObject("Cosmetic", typeof(CosmeticEffectData));
            template.AddComponent<ReentrantCosmeticComponent>().requireInstance = true;
            effect.cosmeticEffects.Add(template.GetComponent<CosmeticEffectData>());
            effect.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            ReentrantEffectBehavior.ResetForTests();
            ReentrantCosmeticComponent.ResetForTests();
            try
            {
                EffectHandle first = target.ApplyEffect(effect).Value;
                EffectHandle second = target.ApplyEffect(effect).Value;
                Assert.AreEqual(2, host.transform.childCount);
                Assert.AreEqual(2, ReentrantEffectBehavior.ApplyCount);
                Assert.AreEqual(2, ReentrantCosmeticComponent.AppliedCount);
                EffectBehavior firstClone = Track(ReentrantEffectBehavior.Clones[0]);
                EffectBehavior secondClone = Track(ReentrantEffectBehavior.Clones[1]);
                void DestroyHandler()
                {
                    Object.DestroyImmediate(target); // UNH-SUPPRESS UNH001: interrupt removal with a surviving host
                }

                WithPurge<T>(PurgeTrigger.OnReturn, DestroyHandler, target.RemoveAllEffects);
                Assert.IsTrue(target == null);
                Assert.IsTrue(host != null);
                Assert.IsFalse(first.IsActive);
                Assert.IsFalse(second.IsActive);
                Assert.AreEqual(2, ReentrantEffectBehavior.RemoveCount);
                Assert.AreEqual(2, ReentrantCosmeticComponent.RemovedCount);
                yield return null;
                Assert.IsTrue(firstClone == null);
                Assert.IsTrue(secondClone == null);
                Assert.AreEqual(0, host.transform.childCount);
            }
            finally
            {
                ReentrantEffectBehavior.ResetForTests();
                ReentrantCosmeticComponent.ResetForTests();
                EffectLifecycleLog.ResetForTests();
            }
        }

        private void VerifyDiagnosticFailure(
            bool refuseLog,
            Action<EffectHandler, List<EffectHandle>> release,
            bool filtered = false
        )
        {
            EffectHandler target = CreateHandler();
            AttributeEffect effect = CreateHold();
            List<EffectHandle> handles = new()
            {
                target.ApplyEffect(effect).Value,
                target.ApplyEffect(effect).Value,
                target.ApplyEffect(effect).Value,
            };
            InvalidOperationException first = new("First removal failed");
            Exception second = refuseLog
                ? new InvalidOperationException("Second removal failed")
                : new UnformattableJobException();
            int removals = 0;
            void Interrupt(EffectHandle removed)
            {
                ++removals;
                if (removals == 1)
                {
                    ThrowFirstFailure(first);
                }
                if (removals == 2)
                {
                    throw second;
                }
            }

            RefusingJobLogHandler refusing = new();
            ILogHandler original = Debug.unityLogger.logHandler;
            target.OnEffectRemoved += Interrupt;
            try
            {
                if (filtered)
                {
                    target.DisableLogging();
                }
                if (refuseLog)
                {
                    Debug.unityLogger.logHandler = refusing;
                }
                else
                {
                    ExpectWallstopLog(
                        LogType.Error,
                        new Regex("Effect teardown raised a second exception.*details")
                    );
                }

                Assert.AreSame(
                    first,
                    Assert.Throws<InvalidOperationException>(() => release(target, handles))
                );
            }
            finally
            {
                Debug.unityLogger.logHandler = original;
                target.OnEffectRemoved -= Interrupt;
                if (filtered)
                {
                    target.EnableLogging();
                }
            }

            Assert.AreEqual(3, removals);
            Assert.AreEqual(0, target.GetEffectStackCount(effect));
            Assert.IsFalse(target.HasTag(Blocked));
            bool reports = refuseLog && !filtered && IsWallstopLogCompiledIn(LogType.Error);
            Assert.AreEqual(reports ? 2 : 0, refusing.Attempts);
#if UNITY_EDITOR
            StringAssert.Contains(nameof(ThrowFirstFailure), first.StackTrace);
#endif
        }

        private EffectHandler CreateHandler()
        {
            return CreateTrackedGameObject("Target", typeof(EffectHandler))
                .GetComponent<EffectHandler>();
        }

        private AttributeEffect CreateHold()
        {
            AttributeEffect effect = CreateEffect(Blocked);
            effect.durationType = ModifierDurationType.Infinite;
            effect.stackingMode = EffectStackingMode.Stack;
            effect.maximumStacks = 0;
            effect.effectTags.Add(Blocked);
            return effect;
        }

        bool IWallstopLogSink.TryHandle(in WallstopLogRecord record)
        {
            return _captureReport?.Invoke(record) == true;
        }
    }
}
