// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Core;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;
    using Object = UnityEngine.Object;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class EffectHandlerTargetSetupTests : TagsTestBase
    {
        private const string FirstTag = "UnableToPickUpItems";
        private const string SecondTag = "UnableToPutDownItems";
        private const float Lifetime = 5f;
        private const float PeriodicInterval = 1f;
        private const float BehaviorDelta = 0.1f;

        private const string ExpirationsField = nameof(EffectHandler._effectExpirations);
        private const string PeriodicStatesField = nameof(EffectHandler._periodicEffectStates);
        private const string BehaviorsField = nameof(EffectHandler._behaviorsByHandleId);
        private const string AppliedCosmeticsField = nameof(
            EffectHandler._handlesWithAppliedCosmetics
        );
        private const string CosmeticInstancesField = nameof(
            EffectHandler._instancedCosmeticEffects
        );

        private static IEnumerable<TestCaseData> FeatureCases()
        {
            yield return new TestCaseData(EffectFeature.Timed, new[] { ExpirationsField }).SetName(
                "Setup.Timed.CreatesOnlyItsCollections"
            );
            yield return new TestCaseData(
                EffectFeature.Periodic,
                new[] { PeriodicStatesField }
            ).SetName("Setup.Periodic.CreatesOnlyItsCollections");
            yield return new TestCaseData(EffectFeature.Behavior, new[] { BehaviorsField }).SetName(
                "Setup.Behavior.CreatesOnlyItsCollections"
            );
            yield return new TestCaseData(
                EffectFeature.SharedCosmetic,
                new[] { AppliedCosmeticsField }
            ).SetName("Setup.SharedCosmetic.CreatesOnlyItsCollections");
            yield return new TestCaseData(
                EffectFeature.InstancedCosmetic,
                new[] { AppliedCosmeticsField, CosmeticInstancesField }
            ).SetName("Setup.InstancedCosmetic.CreatesOnlyItsCollections");
        }

        private static IEnumerable<TestCaseData> FeatureAndPhaseCases()
        {
            EffectFeature[] features =
            {
                EffectFeature.Timed,
                EffectFeature.Periodic,
                EffectFeature.Behavior,
                EffectFeature.SharedCosmetic,
                EffectFeature.InstancedCosmetic,
            };
            foreach (EffectFeature feature in features)
            {
                yield return new TestCaseData(feature, true).SetName(
                    $"Setup.{feature}.FirstUsedInsideAppliedCallback"
                );
                yield return new TestCaseData(feature, false).SetName(
                    $"Setup.{feature}.FirstUsedInsideRemovedCallback"
                );
            }
        }

        private static List<string> CreatedCollections(EffectHandler handler)
        {
            List<string> created = new();
            AddWhenCreated(created, ExpirationsField, handler._effectExpirations);
            AddWhenCreated(created, PeriodicStatesField, handler._periodicEffectStates);
            AddWhenCreated(created, BehaviorsField, handler._behaviorsByHandleId);
            AddWhenCreated(created, AppliedCosmeticsField, handler._handlesWithAppliedCosmetics);
            AddWhenCreated(created, CosmeticInstancesField, handler._instancedCosmeticEffects);
            AddWhenCreated(
                created,
                nameof(EffectHandler._expiredEffectIds),
                handler._expiredEffectIds
            );
            AddWhenCreated(
                created,
                nameof(EffectHandler._deferredBehaviorLeases),
                handler._deferredBehaviorLeases
            );
            AddWhenCreated(
                created,
                nameof(EffectHandler._deferredPeriodicLeases),
                handler._deferredPeriodicLeases
            );
            AddWhenCreated(
                created,
                nameof(EffectHandler._deferredHandleLeases),
                handler._deferredHandleLeases
            );
            AddWhenCreated(
                created,
                nameof(EffectHandler._deferredCosmeticLeases),
                handler._deferredCosmeticLeases
            );
            return created;
        }

        private static void AddWhenCreated(List<string> created, string name, object collection)
        {
            if (collection != null)
            {
                created.Add(name);
            }
        }

        private static void RunUpdatePasses(EffectHandler handler, float currentTime)
        {
            handler.ProcessEffectExpirations(currentTime);
            _ = handler.ProcessBehaviorTicks(BehaviorDelta);
            _ = handler.ProcessPeriodicEffects(currentTime, BehaviorDelta);
        }

        [SetUp]
        public void SetUp()
        {
            ResetEffectHandleId();
            ResetRecorders();
        }

        [TearDown]
        public void TearDownHooks()
        {
            ResetRecorders();
        }

        [Test]
        public void TagOnlyEffectCreatesNoOptionalCollection()
        {
            AttributeEffect effect = CreateTagEffect("TagOnly");
            (GameObject target, EffectHandler handler, TagHandler tags) = CreateTarget();
            CollectionAssert.IsEmpty(CreatedCollections(handler), "after attaching the handler");

            EffectHandle handle = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            Assert.IsTrue(tags.HasTag(FirstTag));
            Assert.IsTrue(tags.HasTag(SecondTag));
            RunUpdatePasses(handler, currentTime: Lifetime * 2f);
            target.SetActive(false);
            target.SetActive(true);
            Assert.IsTrue(handler.IsEffectActive(effect), "an infinite effect survives updates");
            Assert.IsFalse(handler.TryGetRemainingDuration(handle, 0f, out float remaining));
            Assert.AreEqual(0f, remaining);
            Assert.IsFalse(handler.RefreshEffect(handle, ignoreReapplicationPolicy: true));

            handler.RemoveEffect(handle);
            Assert.IsFalse(handler.IsEffectActive(effect));
            Assert.IsFalse(tags.HasTag(FirstTag));
            Assert.IsFalse(tags.HasTag(SecondTag));
            CollectionAssert.IsEmpty(CreatedCollections(handler), "after the whole cycle");
        }

        [TestCaseSource(nameof(FeatureCases))]
        public void FeatureFirstUsedAfterTagsCreatesOnlyItsCollections(
            EffectFeature feature,
            string[] expectedCollections
        )
        {
            (_, EffectHandler handler, TagHandler tags) = CreateTarget();
            AttributeEffect tagEffect = CreateTagEffect("TagOnly");
            EffectHandle tagHandle = handler.ApplyEffectAtTime(tagEffect, currentTime: 0f).Value;
            handler.RemoveEffect(tagHandle);
            CollectionAssert.IsEmpty(CreatedCollections(handler));

            AttributeEffect effect = CreateFeatureEffect(feature);
            EffectHandle handle = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;

            CollectionAssert.AreEquivalent(expectedCollections, CreatedCollections(handler));
            AssertFeatureRunsAndEnds(handler, feature, effect, handle);
            Assert.IsFalse(tags.HasTag(FirstTag));
        }

        [TestCaseSource(nameof(FeatureAndPhaseCases))]
        public void FeatureFirstUsedInsideCallbackWorks(EffectFeature feature, bool duringApply)
        {
            (_, EffectHandler handler, _) = CreateTarget();
            AttributeEffect outer = CreateTagEffect("Outer");
            AttributeEffect inner = CreateFeatureEffect(feature);
            EffectHandle? innerHandle = null;

            void ApplyInner(EffectHandle handle)
            {
                if (handle.effect == outer)
                {
                    innerHandle = handler.ApplyEffectAtTime(inner, currentTime: 0f);
                }
            }

            if (duringApply)
            {
                handler.OnEffectApplied += ApplyInner;
            }
            else
            {
                handler.OnEffectRemoved += ApplyInner;
            }

            EffectHandle outerHandle = handler.ApplyEffectAtTime(outer, currentTime: 0f).Value;
            handler.RemoveEffect(outerHandle);

            Assert.IsTrue(innerHandle.HasValue, "the callback applied the inner effect");
            Assert.IsFalse(handler.IsEffectActive(outer));
            AssertFeatureRunsAndEnds(handler, feature, inner, innerHandle.Value);
        }

        [Test]
        public void PeriodicEffectFirstUsedInsideBehaviorTickRunsOnTheNextPass()
        {
            (_, EffectHandler handler, _) = CreateTarget();
            AttributeEffect ticking = CreateFeatureEffect(EffectFeature.Behavior);
            AttributeEffect periodic = CreateEffect("Periodic", e =>
            {
                e.durationType = ModifierDurationType.Infinite;
                e.periodicEffects.Add(
                    new PeriodicEffectDefinition
                    {
                        interval = PeriodicInterval,
                        initialDelay = PeriodicInterval,
                    }
                );
            });
            EffectHandle tickingHandle = handler.ApplyEffectAtTime(ticking, currentTime: 0f).Value;
            EffectHandle? periodicHandle = null;
            ReentrantEffectBehavior.TickHook = context =>
                periodicHandle ??= context.handler.ApplyEffectAtTime(periodic, currentTime: 0f);

            Assert.AreEqual(1, handler.ProcessBehaviorTicks(BehaviorDelta));
            Assert.IsTrue(periodicHandle.HasValue);
            Assert.AreEqual(
                1,
                handler.ProcessPeriodicEffects(PeriodicInterval, BehaviorDelta),
                "the state created during a behavior tick must be reachable"
            );
            handler.RemoveEffect(tickingHandle);
            CollectionAssert.AreEqual(new[] { periodicHandle.Value }, handler.GetActiveEffects());
            handler.RemoveAllEffects();
            Assert.AreEqual(0, handler.GetActiveEffects().Count);
            Assert.AreEqual(0, handler._traversalDepth);
        }

        [Test]
        public void SecondBehaviorEffectAddedInsideBehaviorTickKeepsTheFirst()
        {
            (_, EffectHandler handler, _) = CreateTarget();
            AttributeEffect first = CreateFeatureEffect(EffectFeature.Behavior);
            AttributeEffect second = CreateFeatureEffect(EffectFeature.Behavior);
            EffectHandle firstHandle = handler.ApplyEffectAtTime(first, currentTime: 0f).Value;
            EffectHandle? secondHandle = null;
            List<EffectHandle> ticked = new();
            List<EffectHandle> removed = new();
            ReentrantEffectBehavior.TickHook = context =>
            {
                ticked.Add(context.handle);
                secondHandle ??= context.handler.ApplyEffectAtTime(second, currentTime: 0f);
            };
            ReentrantEffectBehavior.RemoveHook = context => removed.Add(context.handle);

            Assert.AreEqual(1, handler.ProcessBehaviorTicks(BehaviorDelta));
            Assert.IsTrue(secondHandle.HasValue, "the tick applied the second effect");
            ticked.Clear();
            Assert.AreEqual(2, handler.ProcessBehaviorTicks(BehaviorDelta));
            CollectionAssert.AreEquivalent(new[] { firstHandle, secondHandle.Value }, ticked);

            handler.RemoveEffect(firstHandle);
            CollectionAssert.AreEqual(new[] { firstHandle }, removed);
            handler.RemoveEffect(secondHandle.Value);
            CollectionAssert.AreEqual(new[] { firstHandle, secondHandle.Value }, removed);
            Assert.AreEqual(0, handler._traversalDepth);
        }

        [Test]
        public void SecondPeriodicEffectAddedInsidePeriodicTickKeepsTheFirst()
        {
            (_, EffectHandler handler, _) = CreateTarget();
            AttributeEffect first = CreatePeriodicBehaviorEffect("First");
            AttributeEffect second = CreatePeriodicBehaviorEffect("Second");
            EffectHandle firstHandle = handler.ApplyEffectAtTime(first, currentTime: 0f).Value;
            EffectHandle? secondHandle = null;
            List<EffectHandle> ticked = new();
            List<EffectHandle> removed = new();
            ReentrantEffectBehavior.PeriodicTickHook = (context, _) =>
            {
                ticked.Add(context.handle);
                secondHandle ??= context.handler.ApplyEffectAtTime(second, currentTime: 0f);
            };
            ReentrantEffectBehavior.RemoveHook = context => removed.Add(context.handle);

            Assert.AreEqual(1, handler.ProcessPeriodicEffects(PeriodicInterval, BehaviorDelta));
            Assert.IsTrue(secondHandle.HasValue, "the periodic tick applied the second effect");
            ticked.Clear();
            // The first effect owes one tick and the second owes the two since time zero.
            Assert.AreEqual(
                3,
                handler.ProcessPeriodicEffects(PeriodicInterval * 2f, BehaviorDelta)
            );
            CollectionAssert.AreEquivalent(
                new[] { firstHandle, secondHandle.Value, secondHandle.Value },
                ticked
            );

            handler.RemoveEffect(firstHandle);
            CollectionAssert.AreEqual(new[] { firstHandle }, removed);
            handler.RemoveEffect(secondHandle.Value);
            CollectionAssert.AreEqual(new[] { firstHandle, secondHandle.Value }, removed);
            Assert.AreEqual(0, handler._traversalDepth);
        }

        [Test]
        public void EveryBehaviorListReleasedInsideATickWaitsForTheTickToEnd()
        {
            (_, EffectHandler handler, _) = CreateTarget();
            EffectHandle first = handler
                .ApplyEffectAtTime(CreateFeatureEffect(EffectFeature.Behavior), currentTime: 0f)
                .Value;
            EffectHandle second = handler
                .ApplyEffectAtTime(CreateFeatureEffect(EffectFeature.Behavior), currentTime: 0f)
                .Value;
            int waiting = 0;
            ReentrantEffectBehavior.TickHook = context =>
            {
                context.handler.RemoveEffect(first);
                context.handler.RemoveEffect(second);
                waiting = context.handler._deferredBehaviorLeases.Count;
            };

            Assert.AreEqual(1, handler.ProcessBehaviorTicks(BehaviorDelta));
            Assert.AreEqual(2, waiting);
            Assert.AreEqual(0, handler._deferredBehaviorLeases.Count);
            Assert.AreEqual(2, ReentrantEffectBehavior.RemoveCount);
        }

        [Test]
        public void RefreshingAHandleFromAnotherTargetIsRefused()
        {
            (_, EffectHandler owner, _) = CreateTarget();
            (_, EffectHandler other, _) = CreateTarget();
            AttributeEffect timed = CreateFeatureEffect(EffectFeature.Timed);
            EffectHandle handle = owner.ApplyEffectAtTime(timed, currentTime: 0f).Value;

            Assert.IsFalse(other.RefreshEffect(handle, ignoreReapplicationPolicy: true));
            Assert.IsFalse(other.TryGetRemainingDuration(handle, 0f, out _));
            CollectionAssert.IsEmpty(CreatedCollections(other));
            Assert.IsTrue(owner.RefreshEffect(handle, ignoreReapplicationPolicy: true));
            owner.RemoveEffect(handle);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void SimultaneousHandlesCanBeRemovedInEitherOrder(bool oldestFirst)
        {
            (_, EffectHandler handler, TagHandler tags) = CreateTarget();
            AttributeEffect effect = CreateTagEffect("TagOnly");
            EffectHandle oldest = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            EffectHandle newest = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            CollectionAssert.AreEqual(new[] { oldest, newest }, handler.GetActiveEffects());

            EffectHandle first = oldestFirst ? oldest : newest;
            EffectHandle last = oldestFirst ? newest : oldest;
            handler.RemoveEffect(first);
            handler.RemoveEffect(first);
            CollectionAssert.AreEqual(new[] { last }, handler.GetActiveEffects());
            Assert.AreEqual(1, handler.GetEffectStackCount(effect));
            Assert.IsTrue(tags.HasTag(FirstTag), "the remaining handle still owns its tags");

            handler.RemoveEffect(last);
            CollectionAssert.IsEmpty(handler.GetActiveEffects());
            Assert.IsFalse(tags.HasTag(FirstTag));
        }

        [Test]
        public void RemovalUsesTheStackKeyFromApplicationWhenTheAssetChanges()
        {
            (_, EffectHandler handler, _) = CreateTarget();
            AttributeEffect effect = CreateTagEffect("Rekeyed", e =>
            {
                e.stackingMode = EffectStackingMode.Ignore;
                e.stackGroup = EffectStackGroup.CustomKey;
                e.stackGroupKey = "original";
            });
            EffectHandle original = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            effect.stackGroupKey = "changed";
            EffectHandle changed = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            Assert.IsFalse(original.Equals(changed), "another key is another stack");

            handler.RemoveEffect(original);
            effect.stackGroupKey = "original";
            EffectHandle reapplied = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            Assert.IsFalse(original.Equals(reapplied), "the removed handle left its first stack");
            Assert.IsTrue(handler.IsHandleActive(reapplied));

            effect.stackGroupKey = "changed";
            Assert.IsTrue(changed.Equals(handler.ApplyEffectAtTime(effect, currentTime: 0f).Value));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void DestroyingTheTargetInsideACallbackEndsATagOnlyEffect(bool duringApply)
        {
            (GameObject target, EffectHandler handler, _) = CreateTarget();
            AttributeEffect effect = CreateTagEffect("TagOnly");
            int removedEvents = 0;
            handler.OnEffectApplied += _ =>
            {
                if (duringApply)
                {
                    Object.DestroyImmediate(target); // UNH-SUPPRESS UNH001: destruction inside the callback is the subject
                }
            };
            handler.OnEffectRemoved += _ =>
            {
                ++removedEvents;
                if (!duringApply && target != null)
                {
                    Object.DestroyImmediate(target); // UNH-SUPPRESS UNH001: destruction inside the callback is the subject
                }
            };

            EffectHandle handle = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            Assert.AreEqual(!duringApply, handler.IsHandleActive(handle));
            handler.RemoveEffect(handle);

            Assert.IsTrue(target == null, "the callback destroyed the target");
            Assert.AreEqual(1, removedEvents);
            Assert.IsFalse(handler.IsHandleActive(handle));
            Assert.AreEqual(0, handler._traversalDepth);
            RunUpdatePasses(handler, currentTime: Lifetime);
            Assert.AreEqual(0, handler.GetActiveEffects().Count);
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ReusedTargetAppliesAndRemovesWithoutAllocating(bool timed, bool toggleActive)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            (GameObject target, EffectHandler handler, _) = CreateTarget();
            AttributeEffect effect = CreateTagEffect("Warm", e =>
            {
                if (timed)
                {
                    e.durationType = ModifierDurationType.Duration;
                    e.duration = Lifetime;
                }
            });
            EffectHandle warmHandle = handler.ApplyEffectAtTime(effect, currentTime: 0f).Value;
            RunUpdatePasses(handler, currentTime: 1f);
            handler.RemoveEffect(warmHandle);

            long least = long.MaxValue;
            for (int sample = 0; sample < ThreadAllocationCounter.MinimumSampleCount; ++sample)
            {
                if (toggleActive)
                {
                    target.SetActive(false);
                    target.SetActive(true);
                }

                long before = ThreadAllocationCounter.Read();
                EffectHandle? handle = handler.ApplyEffectAtTime(effect, currentTime: 0f);
                RunUpdatePasses(handler, currentTime: 1f);
                handler.RemoveEffect(handle.Value);
                least = Math.Min(least, ThreadAllocationCounter.Read() - before);
            }

            Assert.AreEqual(0, least);
        }

        private void ResetRecorders()
        {
            EffectLifecycleLog.ResetForTests();
            ReentrantEffectBehavior.ResetForTests();
            RecordingCosmeticComponent.ResetCounters();
        }

        private void AssertFeatureRunsAndEnds(
            EffectHandler handler,
            EffectFeature feature,
            AttributeEffect effect,
            EffectHandle handle
        )
        {
            Assert.IsTrue(handler.IsHandleActive(handle));
            switch (feature)
            {
                case EffectFeature.Timed:
                {
                    Assert.IsTrue(handler.TryGetRemainingDuration(handle, 1f, out float remaining));
                    Assert.AreEqual(Lifetime - 1f, remaining);
                    Assert.IsTrue(handler.RefreshEffect(handle, true, currentTime: 1f));
                    handler.ProcessEffectExpirations(Lifetime);
                    Assert.IsTrue(handler.IsHandleActive(handle), "the refresh moved the end");
                    handler.ProcessEffectExpirations(Lifetime + 1f);
                    break;
                }
                case EffectFeature.Periodic:
                {
                    Assert.AreEqual(
                        2,
                        handler.ProcessPeriodicEffects(PeriodicInterval * 2f, BehaviorDelta)
                    );
                    handler.RemoveEffect(handle);
                    Assert.AreEqual(
                        0,
                        handler.ProcessPeriodicEffects(PeriodicInterval * 4f, BehaviorDelta)
                    );
                    break;
                }
                case EffectFeature.Behavior:
                {
                    Assert.AreEqual(1, ReentrantEffectBehavior.ApplyCount);
                    Assert.AreEqual(1, handler.ProcessBehaviorTicks(BehaviorDelta));
                    handler.RemoveEffect(handle);
                    Assert.AreEqual(1, ReentrantEffectBehavior.RemoveCount);
                    Assert.AreEqual(0, handler.ProcessBehaviorTicks(BehaviorDelta));
                    break;
                }
                case EffectFeature.SharedCosmetic:
                case EffectFeature.InstancedCosmetic:
                {
                    Assert.AreEqual(1, RecordingCosmeticComponent.AppliedCount);
                    handler.RemoveEffect(handle);
                    Assert.AreEqual(1, RecordingCosmeticComponent.RemovedCount);
                    break;
                }
                default:
                {
                    Assert.Fail($"Unhandled feature {feature}.");
                    break;
                }
            }

            Assert.IsFalse(handler.IsHandleActive(handle));
            Assert.IsFalse(handler.IsEffectActive(effect));
            Assert.AreEqual(0, handler._traversalDepth);
        }

        private AttributeEffect CreateTagEffect(
            string name,
            Action<AttributeEffect> configure = null
        )
        {
            return CreateEffect(name, e =>
            {
                e.durationType = ModifierDurationType.Infinite;
                e.stackingMode = EffectStackingMode.Stack;
                e.effectTags.Add(FirstTag);
                e.effectTags.Add(SecondTag);
                configure?.Invoke(e);
            });
        }

        private AttributeEffect CreatePeriodicBehaviorEffect(string name)
        {
            return CreateEffect(name, e =>
            {
                e.durationType = ModifierDurationType.Infinite;
                e.periodicEffects.Add(
                    new PeriodicEffectDefinition
                    {
                        interval = PeriodicInterval,
                        initialDelay = PeriodicInterval,
                    }
                );
                e.behaviors.Add(Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>()));
            });
        }

        private AttributeEffect CreateFeatureEffect(EffectFeature feature)
        {
            return CreateEffect($"{feature}Effect", e =>
            {
                e.durationType = ModifierDurationType.Infinite;
                switch (feature)
                {
                    case EffectFeature.Timed:
                    {
                        e.durationType = ModifierDurationType.Duration;
                        e.duration = Lifetime;
                        break;
                    }
                    case EffectFeature.Periodic:
                    {
                        e.periodicEffects.Add(
                            new PeriodicEffectDefinition
                            {
                                interval = PeriodicInterval,
                                initialDelay = PeriodicInterval,
                            }
                        );
                        break;
                    }
                    case EffectFeature.Behavior:
                    {
                        e.behaviors.Add(
                            Track(ScriptableObject.CreateInstance<ReentrantEffectBehavior>())
                        );
                        break;
                    }
                    case EffectFeature.SharedCosmetic:
                    case EffectFeature.InstancedCosmetic:
                    {
                        GameObject template = CreateTrackedGameObject(
                            $"{feature}Template",
                            typeof(CosmeticEffectData),
                            typeof(RecordingCosmeticComponent)
                        );
                        template.GetComponent<RecordingCosmeticComponent>().requireInstance =
                            feature == EffectFeature.InstancedCosmetic;
                        e.cosmeticEffects.Add(template.GetComponent<CosmeticEffectData>());
                        break;
                    }
                }
            });
        }

        private (GameObject target, EffectHandler handler, TagHandler tags) CreateTarget()
        {
            GameObject target = CreateTrackedGameObject("SetupTarget", typeof(EffectHandler));
            return (
                target,
                target.GetComponent<EffectHandler>(),
                target.GetComponent<TagHandler>()
            );
        }
    }
}
