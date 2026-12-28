// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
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
    public sealed class AttributesComponentTests : TagsTestBase
    {
        private const string Health = nameof(TestAttributesComponent.health);
        private const string Armor = nameof(TestAttributesComponent.armor);

        private static IEnumerable<AttributeModification> EnumerateModifications(
            IEnumerable<AttributeModification> modifications
        )
        {
            foreach (AttributeModification modification in modifications)
            {
                yield return modification;
            }
        }

        private static List<AttributeModification> ModificationsWithMissingTargets()
        {
            return new List<AttributeModification>
            {
                new(Health, ModificationAction.Addition, 7f),
                new(Armor, ModificationAction.Addition, 5f),
                default,
                new(null, ModificationAction.Addition, 11f),
                new(string.Empty, ModificationAction.Addition, 13f),
                new("missing", ModificationAction.Addition, 17f),
                new(Health, ModificationAction.Multiplication, 2f),
            };
        }

        private static void AssertHealthChanges(TestAttributesComponent stats)
        {
            Assert.AreEqual(214f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 100f, 107f), stats.notifications[0]);
            Assert.AreEqual((Health, 107f, 214f), stats.notifications[1]);
        }

        [SetUp]
        public void SetUp()
        {
            ResetEffectHandleId();
        }

        [TestCase(false, TestName = "ClearingTheDefinitionStillRemovesTheHealthGrant")]
        [TestCase(true, TestName = "NullingTheDefinitionListStillRemovesTheHealthGrant")]
        public void RemovingAnEditedEffectRestoresHealth(bool discardList)
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateHealthGrant();
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            Assert.AreEqual(105f, stats.health.CurrentValue);
            if (discardList)
            {
                effect.modifications = null;
            }
            else
            {
                effect.modifications.Clear();
            }

            handler.RemoveEffect(handle);
            handler.RemoveEffect(handle);

            Assert.IsFalse(handle.IsActive);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
        }

        [Test]
        public void ExpiringOneEditedStackPreservesTheOtherStackAndDirectChanges()
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateHealthGrant();
            effect.stackingMode = EffectStackingMode.Stack;
            EffectHandle direct = stats.health.Add(3f);
            EffectHandle first = handler.ApplyEffectAtTime(effect, 10f, 1f).Value;
            EffectHandle second = handler.ApplyEffectAtTime(effect, 10f, 4f).Value;
            Assert.AreEqual(113f, stats.health.CurrentValue);
            effect.modifications[0] = new AttributeModification(
                Armor,
                ModificationAction.Addition,
                7f
            );
            stats.notifications.Clear();

            handler.ProcessEffectExpirations(11.5f);

            Assert.IsFalse(first.IsActive);
            Assert.IsTrue(second.IsActive);
            Assert.AreEqual(108f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.AreEqual(1, stats.notifications.Count);
            Assert.AreEqual((Health, 113f, 108f), stats.notifications[0]);
            second.Remove();
            Assert.AreEqual(103f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 108f, 103f), stats.notifications[1]);
            Assert.IsTrue(stats.health.RemoveAttributeModification(direct));
            Assert.AreEqual(100f, stats.health.CurrentValue);
        }

        [Test]
        public void RemovalUsesTheOriginalAttributeWhenTheFieldWasReplaced()
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            Attribute original = stats.health;
            EffectHandle handle = handler.ApplyEffect(CreateHealthGrant()).Value;
            Assert.AreEqual(105f, original.CurrentValue);
            stats.ResetAttributes(200f);

            handle.Remove();

            Assert.AreEqual(100f, original.CurrentValue);
            Assert.AreEqual(200f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
        }

        [TestCase(true, false, TestName = "DestroyedStats.HandleRemoval")]
        [TestCase(false, false, TestName = "DestroyedStats.InstantEffect")]
        [TestCase(false, true, TestName = "DestroyedStats.ModificationList")]
        public void FieldChangesStopWhenTheirRecipientIsDestroyed(bool tracked, bool useList)
        {
            TestAttributesComponent stats = CreateStats();
            Attribute health = stats.health;
            Attribute armor = stats.armor;
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            if (tracked)
            {
                stats.ForceApplyAttributeModifications(handle);
                Assert.AreEqual(105f, health.CurrentValue);
                Assert.AreEqual(57f, armor.CurrentValue);
            }

            int notifications = 0;
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (++notifications == 1)
                {
                    Object.DestroyImmediate(stats); // UNH-SUPPRESS UNH001: exercise destruction during the first field callback
                }
            };
            if (tracked)
            {
                stats.ForceRemoveAttributeModifications(handle);
            }
            else if (useList)
            {
                stats.ApplyAttributeModifications(effect.modifications, null);
            }
            else
            {
                stats.ForceApplyAttributeModifications(effect);
            }

            Assert.IsTrue(stats == null);
            Assert.AreEqual(1, notifications);
            Assert.AreEqual(tracked ? 100f : 105f, health.CurrentValue);
            Assert.AreEqual(50f, armor.CurrentValue);
        }

        [Test]
        public void RemovalRestoresTheGrantEvenAfterTheDefinitionIsDestroyed()
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateHealthGrant();
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            Assert.AreEqual(105f, stats.health.CurrentValue);
            Object.DestroyImmediate(effect); // UNH-SUPPRESS UNH001: simulate an unloaded authored definition before explicit removal

            handler.RemoveEffect(handle);

            Assert.IsFalse(handle.IsActive);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
        }

        [Test]
        public void DestroyingTheStatsComponentReleasesOnlyItsOwnTrackedContributions()
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            Attribute original = stats.health;
            EffectHandle direct = original.Add(3f);
            AttributeEffect effect = CreateHealthGrant();
            EffectHandle hold = handler.ApplyEffect(effect).Value;
            Assert.AreEqual(108f, original.CurrentValue);
            int removalCallbacks = 0;
            stats.OnAttributeModified += (_, _, _) => ++removalCallbacks;
            effect.modifications.Clear();

            Object.DestroyImmediate(stats); // UNH-SUPPRESS UNH001: unregister the component while its handler survives

            Assert.IsTrue(hold.IsActive);
            Assert.AreEqual(103f, original.CurrentValue);
            hold.Remove();
            Assert.AreEqual(0, removalCallbacks);
            Assert.IsTrue(original.RemoveAttributeModification(direct));
            Assert.AreEqual(100f, original.CurrentValue);
        }

        [TestCase(true, TestName = "DestroyingTheFirstSiblingPreservesTheSharedHealthGrant")]
        [TestCase(false, TestName = "DestroyingTheSecondSiblingPreservesTheSharedHealthGrant")]
        public void DestroyingOneSiblingReleasesOnlyItsOwnChanges(bool destroyFirst)
        {
            const string tag = "Protected";
            TestAttributesComponent first = CreateStats();
            TestAttributesComponent second =
                first.gameObject.AddComponent<TestAttributesComponent>();
            Attribute health = first.health;
            second.health = health;
            TestAttributesComponent removed = destroyFirst ? first : second;
            TestAttributesComponent survivor = destroyFirst ? second : first;
            Attribute removedArmor = removed.armor;
            EffectHandler handler = first.GetComponent<EffectHandler>();
            TagHandler tags = first.GetComponent<TagHandler>();
            AttributeEffect effect = CreateHealthGrant();
            effect.durationType = ModifierDurationType.Infinite;
            effect.stackingMode = EffectStackingMode.Refresh;
            effect.effectTags.Add(tag);
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            Assert.AreEqual(110f, health.CurrentValue);
            Assert.AreEqual(57f, removedArmor.CurrentValue);

            Object.DestroyImmediate(removed); // UNH-SUPPRESS UNH001: destroy one sibling while the other still owns a grant

            Assert.AreEqual(105f, health.CurrentValue);
            Assert.AreEqual(50f, removedArmor.CurrentValue);
            Assert.AreEqual(57f, survivor.armor.CurrentValue);
            Assert.IsTrue(handle.IsActive);
            Assert.IsTrue(tags.HasTag(tag));
            Assert.IsTrue(handle.Equals(handler.ApplyEffect(effect).Value));
            Assert.AreEqual(105f, health.CurrentValue);
            Assert.AreEqual(2, survivor.notifications.Count);

            handle.Dispose();
            handle.Dispose();

            Assert.IsFalse(handle.IsActive);
            Assert.IsFalse(tags.HasTag(tag));
            Assert.AreEqual(100f, health.CurrentValue);
            Assert.AreEqual(50f, survivor.armor.CurrentValue);
            Assert.AreEqual(4, survivor.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), survivor.notifications[2]);
        }

        [Test]
        public void ReapplyingDuplicateModifiersPreservesSiblingAndDirectChanges()
        {
            TestAttributesComponent first = CreateStats();
            TestAttributesComponent second =
                first.gameObject.AddComponent<TestAttributesComponent>();
            Attribute health = first.health;
            second.health = health;
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Health, ModificationAction.Addition, 2f)
            );
            EffectHandle handle = first.GetComponent<EffectHandler>().ApplyEffect(effect).Value;
            health.ApplyAttributeModification(
                new AttributeModification(Health, ModificationAction.Addition, 3f),
                handle
            );
            Assert.AreEqual(117f, health.CurrentValue);

            first.ForceRemoveAttributeModifications(handle);
            first.ForceRemoveAttributeModifications(handle);
            Assert.AreEqual(110f, health.CurrentValue);
            first.ForceApplyAttributeModifications(handle);
            Assert.AreEqual(117f, health.CurrentValue);
            second.ForceRemoveAttributeModifications(handle);
            Assert.AreEqual(110f, health.CurrentValue);

            handle.Remove();

            Assert.AreEqual(103f, health.CurrentValue);
            Assert.IsTrue(health.RemoveAttributeModification(handle));
            Assert.AreEqual(100f, health.CurrentValue);
        }

        [Test]
        public void DirectRemovalByHandleStillClearsAllContributionsForThatHandle()
        {
            TestAttributesComponent first = CreateStats();
            TestAttributesComponent second =
                first.gameObject.AddComponent<TestAttributesComponent>();
            Attribute health = first.health;
            second.health = health;
            EffectHandle other = health.Add(4f);
            EffectHandle handle = first
                .GetComponent<EffectHandler>()
                .ApplyEffect(CreateHealthGrant())
                .Value;
            health.ApplyAttributeModification(
                new AttributeModification(Health, ModificationAction.Addition, 3f),
                handle
            );
            Assert.AreEqual(117f, health.CurrentValue);

            Assert.IsTrue(health.RemoveAttributeModification(handle));
            Assert.IsFalse(health.RemoveAttributeModification(handle));
            Assert.AreEqual(104f, health.CurrentValue);
            handle.Remove();
            Assert.AreEqual(104f, health.CurrentValue);
            Assert.IsTrue(health.RemoveAttributeModification(other));
            Assert.AreEqual(100f, health.CurrentValue);
        }

        [Test]
        public void RemovingSharedOverridesKeepsTheOrderOfRemainingGrants()
        {
            TestAttributesComponent first = CreateStats();
            TestAttributesComponent second = CreateStats();
            Attribute health = first.health;
            second.health = health;
            AttributeEffect effect = CreateEffect("Override");
            effect.modifications.Add(
                new AttributeModification(Health, ModificationAction.Override, 120f)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            first.ForceApplyAttributeModifications(handle);
            EffectHandle other = EffectHandle.CreateInstance(effect);
            health.ApplyAttributeModification(
                new AttributeModification(Health, ModificationAction.Override, 130f),
                other
            );
            effect.modifications[0] = new AttributeModification(
                Health,
                ModificationAction.Override,
                140f
            );
            second.ForceApplyAttributeModifications(handle);
            Assert.AreEqual(140f, health.CurrentValue);

            second.ForceRemoveAttributeModifications(handle);

            Assert.AreEqual(130f, health.CurrentValue);
            Assert.IsTrue(health.RemoveAttributeModification(other));
            Assert.AreEqual(120f, health.CurrentValue);
            first.ForceRemoveAttributeModifications(handle);
            Assert.AreEqual(100f, health.CurrentValue);
        }

        [UnityTest]
        public IEnumerator OwnerTeardownRestoresRemoteStatsWhenLocalRemovalEditsTheDefinition()
        {
            EffectHandler owner = CreateTrackedGameObject(
                    nameof(EffectHandler),
                    typeof(EffectHandler)
                )
                .GetComponent<EffectHandler>();
            TestAttributesComponent stats = CreateStats();
            EffectHandler remote = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = owner.CreateTransientEffect(
                nameof(OwnerTeardownRestoresRemoteStatsWhenLocalRemovalEditsTheDefinition),
                ModifierDurationType.Infinite,
                new[] { Health }
            );
            effect.modifications.Add(
                new AttributeModification(Health, ModificationAction.Addition, 5f)
            );
            EffectHandle hold = remote.ApplyEffect(effect).Value;
            Assert.IsTrue(owner.ApplyEffect(effect).HasValue);
            Assert.AreEqual(105f, stats.health.CurrentValue);
            bool edited = false;
            owner.OnEffectRemoved += _ =>
            {
                edited = true;
                effect.modifications.Clear();
            };

            Object.DestroyImmediate(owner.gameObject); // UNH-SUPPRESS UNH001: trigger owner teardown before the remote target

            Assert.IsTrue(edited);
            Assert.IsFalse(hold.IsActive);
            Assert.IsFalse(stats.GetComponent<TagHandler>().HasTag(Health));
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
            yield return WaitUntilDestroyed(effect);
            Assert.IsTrue(effect == null);
        }

        [Test]
        public void ReapplyingDuringTheFirstGrantStopsTheInterruptedApplication()
        {
            TestAttributesComponent stats = CreateStats();
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            bool replaced = false;
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (replaced)
                {
                    return;
                }
                replaced = true;
                stats.ForceRemoveAttributeModifications(handle);
                stats.ForceApplyAttributeModifications(handle);
            };

            stats.ForceApplyAttributeModifications(handle);

            Assert.IsTrue(replaced);
            Assert.AreEqual(105f, stats.health.CurrentValue);
            Assert.AreEqual(57f, stats.armor.CurrentValue);
            Assert.AreEqual(4, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
            Assert.AreEqual((Health, 100f, 105f), stats.notifications[2]);
            Assert.AreEqual((Armor, 50f, 57f), stats.notifications[3]);
            stats.ForceRemoveAttributeModifications(handle);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.AreEqual(6, stats.notifications.Count);
        }

        [TestCase(true, false, TestName = "FirstFieldLookup.ShorterReplacement")]
        [TestCase(true, true, TestName = "FirstFieldLookup.LongerReplacement")]
        [TestCase(false, false, TestName = "LaterFieldLookup.ShorterReplacement")]
        [TestCase(false, true, TestName = "LaterFieldLookup.LongerReplacement")]
        public void ReplacingAGrantDuringFieldLookupKeepsOnlyTheNewBonuses(bool first, bool grow)
        {
            TestAttributesComponent stats = CreateStats();
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            Dictionary<string, Func<object, Attribute>> getters =
                AttributeUtilities.GetOptimizedAttributeFields(typeof(TestAttributesComponent));
            string field = first ? Health : Armor;
            Assert.IsTrue(getters.TryGetValue(field, out Func<object, Attribute> original));
            try
            {
                getters[field] = owner =>
                {
                    getters[field] = original;
                    stats.ForceRemoveAttributeModifications(handle);
                    effect.modifications.Clear();
                    effect.modifications.Add(
                        new AttributeModification(Health, ModificationAction.Addition, 3f)
                    );
                    if (grow)
                    {
                        effect.modifications.Add(default);
                        effect.modifications.Add(
                            new AttributeModification(Health, ModificationAction.Addition, 2f)
                        );
                    }
                    stats.ForceApplyAttributeModifications(handle);
                    return original(owner);
                };
                stats.ForceApplyAttributeModifications(handle);
                Assert.AreEqual(grow ? 105f : 103f, stats.health.CurrentValue);
                Assert.AreEqual(50f, stats.armor.CurrentValue);
                int priorNotifications = first ? 0 : 2;
                Assert.AreEqual(priorNotifications + (grow ? 2 : 1), stats.notifications.Count);
                stats.ForceRemoveAttributeModifications(handle);
                Assert.AreEqual(100f, stats.health.CurrentValue);
                Assert.AreEqual(50f, stats.armor.CurrentValue);
                Assert.AreEqual(priorNotifications + (grow ? 4 : 2), stats.notifications.Count);
            }
            finally
            {
                getters[field] = original;
            }
        }

        [TestCase(false, TestName = "ShorterReplacementDropsUnusedGrantEntries")]
        [TestCase(true, TestName = "LongerReplacementSurvivesGrantStorageGrowth")]
        public void ReapplyingACopiedHandleDuringNotificationKeepsOnlyTheNewGrant(bool grow)
        {
            TestAttributesComponent stats = CreateStats();
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            EffectHandle copy = handle;
            bool replaced = false;
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (replaced)
                {
                    return;
                }

                replaced = true;
                stats.ForceRemoveAttributeModifications(copy);
                effect.modifications.Clear();
                effect.modifications.Add(
                    new AttributeModification(Armor, ModificationAction.Addition, 4f)
                );
                if (grow)
                {
                    effect.modifications.Add(default);
                    effect.modifications.Add(
                        new AttributeModification(Health, ModificationAction.Addition, 3f)
                    );
                }
                stats.ForceApplyAttributeModifications(copy);
            };

            stats.ForceApplyAttributeModifications(handle);
            Assert.IsTrue(replaced);
            Assert.AreEqual(grow ? 103f : 100f, stats.health.CurrentValue);
            Assert.AreEqual(54f, stats.armor.CurrentValue);
            Assert.AreEqual(grow ? 4 : 3, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[1]);
            Assert.AreEqual((Armor, 50f, 54f), stats.notifications[2]);

            stats.notifications.Clear();
            stats.ForceRemoveAttributeModifications(handle);
            stats.ForceRemoveAttributeModifications(copy);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.AreEqual(grow ? 2 : 1, stats.notifications.Count);
            Assert.AreEqual((Armor, 54f, 50f), stats.notifications[0]);
            if (grow)
            {
                Assert.AreEqual((Health, 103f, 100f), stats.notifications[1]);
            }
        }

        [Test]
        public void EditingTheListDuringApplicationStillGrantsAndReleasesTheOriginalEntries()
        {
            TestAttributesComponent stats = CreateStats();
            AttributeEffect effect = CreateHealthGrant();
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            stats.OnAttributeModified += (_, _, _) => effect.modifications.Clear();
            EffectHandle handle = stats.GetComponent<EffectHandler>().ApplyEffect(effect).Value;

            Assert.AreEqual(105f, stats.health.CurrentValue);
            Assert.AreEqual(57f, stats.armor.CurrentValue);
            handle.Remove();
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.AreEqual(4, stats.notifications.Count);
            Assert.AreEqual((Health, 105f, 100f), stats.notifications[2]);
            Assert.AreEqual((Armor, 57f, 50f), stats.notifications[3]);
        }

        [Test]
        public void LargeEffectsApplyEveryGrantAndModificationBeyondTheReuseLimits()
        {
            AssertGrantBurst(129, 1, measure: false);
            AssertGrantBurst(512, 1, measure: false);
            AssertGrantBurst(1, 513, measure: false);
        }

        [Test]
        public void ApplyingAndRemovingAttributeStacksAllocatesNothingAfterWarmup()
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateHealthGrant();
            effect.stackingMode = EffectStackingMode.Stack;
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 7f)
            );
            void Exercise()
            {
                stats.notifications.Clear();
                EffectHandle first = handler.ApplyEffectAtTime(effect, 10f, 1f).Value;
                EffectHandle second = handler.ApplyEffectAtTime(effect, 10f, 4f).Value;
                handler.ProcessEffectExpirations(11.5f);
                second.Remove();
                first.Dispose();
            }

            Exercise();
            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(Exercise));
            Assert.AreEqual(8, stats.notifications.Count);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.IsEmpty(handler.GetActiveEffects());
            AssertGrantBurst(128, 1, measure: true);
            AssertGrantBurst(1, 512, measure: true);
        }

        [UnityTest]
        public IEnumerator ApplyAttributeModificationsWithoutHandleUpdatesBaseValue()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            AttributeModification modification = new()
            {
                attribute = nameof(TestAttributesComponent.health),
                action = ModificationAction.Addition,
                value = 10f,
            };

            component.ApplyAttributeModifications(new[] { modification }, null);
            Assert.AreEqual(110f, component.health.CurrentValue);
            Assert.AreEqual(1, component.notifications.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ForceApplyAttributeModificationsAppliesOncePerHandle()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.modifications.Add(
                    new AttributeModification
                    {
                        attribute = nameof(TestAttributesComponent.health),
                        action = ModificationAction.Addition,
                        value = 5f,
                    }
                );
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            component.ForceApplyAttributeModifications(handle);
            Assert.AreEqual(105f, component.health.CurrentValue);
            Assert.AreEqual(1, component.notifications.Count);

            component.notifications.Clear();
            component.ForceApplyAttributeModifications(handle);
            Assert.IsEmpty(component.notifications);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ForceRemoveAttributeModificationsRestoresValue()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.modifications.Add(
                    new AttributeModification
                    {
                        attribute = nameof(TestAttributesComponent.health),
                        action = ModificationAction.Multiplication,
                        value = 2f,
                    }
                );
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            component.ForceApplyAttributeModifications(handle);
            component.notifications.Clear();
            component.ForceRemoveAttributeModifications(handle);

            Assert.AreEqual(100f, component.health.CurrentValue);
            Assert.AreEqual(1, component.notifications.Count);
            Assert.AreEqual(
                nameof(TestAttributesComponent.health),
                component.notifications[0].attribute
            );
            yield return null;
        }

        [UnityTest]
        public IEnumerator ApplyAttributeModificationsWithHandleDelegatesToForce()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.modifications.Add(
                    new AttributeModification
                    {
                        attribute = nameof(TestAttributesComponent.health),
                        action = ModificationAction.Addition,
                        value = 5f,
                    }
                );
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            component.ApplyAttributeModifications(effect.modifications, handle);
            Assert.AreEqual(105f, component.health.CurrentValue);
            yield return null;
        }

        [TestCase(false)]
        [TestCase(true)]
        public void RemovingAnAttributeHandleNotifiesOnlyOnce(bool recursive)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(RemovingAnAttributeHandleNotifiesOnlyOnce),
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateEffect(
                nameof(RemovingAnAttributeHandleNotifiesOnlyOnce),
                e =>
                {
                    e.modifications.Add(
                        new AttributeModification
                        {
                            attribute = nameof(TestAttributesComponent.health),
                            action = ModificationAction.Addition,
                            value = 5f,
                        }
                    );
                }
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            component.ForceApplyAttributeModifications(handle);
            component.notifications.Clear();
            int removalNotifications = 0;
            component.OnAttributeModified += (_, _, _) =>
            {
                ++removalNotifications;
                if (recursive && removalNotifications < 5)
                {
                    component.ForceRemoveAttributeModifications(handle);
                }
            };

            component.ForceRemoveAttributeModifications(handle);
            component.ForceRemoveAttributeModifications(handle);

            Assert.AreEqual(1, removalNotifications);
            Assert.AreEqual(1, component.notifications.Count);
            Assert.AreEqual(100f, component.health.CurrentValue);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AttributeRemovalFinishesBeforeNotifyingAndPreservesReapplication(bool reapply)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(AttributeRemovalFinishesBeforeNotifyingAndPreservesReapplication),
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateEffect(
                nameof(AttributeRemovalFinishesBeforeNotifyingAndPreservesReapplication),
                e =>
                {
                    e.modifications.Add(
                        new AttributeModification
                        {
                            attribute = nameof(TestAttributesComponent.health),
                            action = ModificationAction.Addition,
                            value = 5f,
                        }
                    );
                    e.modifications.Add(
                        new AttributeModification
                        {
                            attribute = nameof(TestAttributesComponent.armor),
                            action = ModificationAction.Addition,
                            value = 7f,
                        }
                    );
                }
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            component.ForceApplyAttributeModifications(handle);
            bool observedRemoval = false;
            float healthAtFirstRemoval = float.NaN;
            float armorAtFirstRemoval = float.NaN;
            component.OnAttributeModified += (_, _, _) =>
            {
                if (observedRemoval)
                {
                    return;
                }
                observedRemoval = true;
                healthAtFirstRemoval = component.health.CurrentValue;
                armorAtFirstRemoval = component.armor.CurrentValue;
                if (reapply)
                {
                    component.ForceApplyAttributeModifications(handle);
                }
            };

            component.ForceRemoveAttributeModifications(handle);

            Assert.IsTrue(observedRemoval);
            Assert.AreEqual(reapply ? 105f : 100f, component.health.CurrentValue);
            Assert.AreEqual(reapply ? 57f : 50f, component.armor.CurrentValue);
            Assert.AreEqual(100f, healthAtFirstRemoval);
            Assert.AreEqual(50f, armorAtFirstRemoval);
            component.ForceRemoveAttributeModifications(handle);
            Assert.AreEqual(100f, component.health.CurrentValue);
            Assert.AreEqual(50f, component.armor.CurrentValue);
        }

        [TestCase(false, false, false)]
        [TestCase(false, false, true)]
        [TestCase(false, true, false)]
        [TestCase(false, true, true)]
        [TestCase(true, false, false)]
        [TestCase(true, false, true)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public void PermanentPeriodicModificationsRespectCancellationAcrossEnumerableShapes(
            bool useIterator,
            bool cancel,
            bool includeUnknownAttribute
        )
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(PermanentPeriodicModificationsRespectCancellationAcrossEnumerableShapes),
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();
            EffectHandler handler = entity.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateEffect(
                nameof(PermanentPeriodicModificationsRespectCancellationAcrossEnumerableShapes),
                e => e.durationType = ModifierDurationType.Infinite
            );
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            List<AttributeModification> modifications = new()
            {
                new()
                {
                    attribute = nameof(TestAttributesComponent.health),
                    action = ModificationAction.Addition,
                    value = 5f,
                },
                new()
                {
                    attribute = nameof(TestAttributesComponent.armor),
                    action = ModificationAction.Addition,
                    value = 7f,
                },
                new()
                {
                    attribute = nameof(TestAttributesComponent.health),
                    action = ModificationAction.Addition,
                    value = 11f,
                },
            };
            if (includeUnknownAttribute)
            {
                modifications.Insert(
                    0,
                    new AttributeModification
                    {
                        attribute = nameof(
                            PermanentPeriodicModificationsRespectCancellationAcrossEnumerableShapes
                        ),
                        action = ModificationAction.Addition,
                        value = 100f,
                    }
                );
            }
            component.OnAttributeModified += (attribute, _, _) =>
            {
                if (
                    cancel
                    && string.Equals(
                        attribute,
                        nameof(TestAttributesComponent.health),
                        StringComparison.Ordinal
                    )
                )
                {
                    handler.RemoveEffect(handle);
                }
            };
            IEnumerable<AttributeModification> source = useIterator
                ? EnumerateModifications(modifications)
                : modifications;

            component.ApplyPeriodicAttributeModifications(source, handle);

            Assert.AreEqual(cancel ? 105f : 116f, component.health.CurrentValue);
            Assert.AreEqual(cancel ? 50f : 57f, component.armor.CurrentValue);
            Assert.AreEqual(cancel ? 1 : 3, component.notifications.Count);
            Assert.AreEqual(!cancel, handler.IsEffectActive(effect));
        }

        [Test]
        public void ArrayModificationsPreserveCancellation([Values] bool cancel)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(ArrayModificationsPreserveCancellation),
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();
            EffectHandler handler = entity.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateEffect(
                nameof(ArrayModificationsPreserveCancellation),
                e => e.durationType = ModifierDurationType.Infinite
            );
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            AttributeModification[] modifications =
            {
                new()
                {
                    attribute = nameof(TestAttributesComponent.health),
                    action = ModificationAction.Addition,
                    value = 5f,
                },
                new()
                {
                    attribute = nameof(TestAttributesComponent.armor),
                    action = ModificationAction.Addition,
                    value = 7f,
                },
            };
            component.OnAttributeModified += (_, _, _) =>
            {
                if (cancel)
                {
                    handler.RemoveEffect(handle);
                }
            };

            component.ApplyPeriodicAttributeModifications(modifications, handle);

            Assert.AreEqual(105f, component.health.CurrentValue);
            Assert.AreEqual(cancel ? 50f : 57f, component.armor.CurrentValue);
            Assert.AreEqual(cancel ? 1 : 2, component.notifications.Count);
            Assert.AreEqual(!cancel, handler.IsEffectActive(effect));
        }

        [Test]
        public void ListModificationsObserveCallbackSizeChanges(
            [Values] bool shrink,
            [Values] bool useReadOnlyView,
            [Values] bool periodic
        )
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(ListModificationsObserveCallbackSizeChanges),
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();
            EffectHandler handler = entity.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateEffect(
                nameof(ListModificationsObserveCallbackSizeChanges),
                e => e.durationType = ModifierDurationType.Infinite
            );
            EffectHandle handle = handler.ApplyEffect(effect).Value;
            List<AttributeModification> modifications = new()
            {
                new()
                {
                    attribute = nameof(TestAttributesComponent.health),
                    action = ModificationAction.Addition,
                    value = 5f,
                },
                new()
                {
                    attribute = nameof(TestAttributesComponent.armor),
                    action = ModificationAction.Addition,
                    value = 7f,
                },
            };
            bool modified = false;
            component.OnAttributeModified += (_, _, _) =>
            {
                if (modified)
                {
                    return;
                }

                modified = true;
                if (shrink)
                {
                    modifications.Clear();
                }
                else
                {
                    modifications.Add(
                        new AttributeModification
                        {
                            attribute = nameof(TestAttributesComponent.health),
                            action = ModificationAction.Addition,
                            value = 11f,
                        }
                    );
                }
            };
            IEnumerable<AttributeModification> source = useReadOnlyView
                ? modifications.AsReadOnly()
                : modifications;

            if (periodic)
            {
                component.ApplyPeriodicAttributeModifications(source, handle);
            }
            else
            {
                component.ApplyAttributeModifications(source, null);
            }

            Assert.IsTrue(modified);
            Assert.AreEqual(shrink ? 105f : 116f, component.health.CurrentValue);
            Assert.AreEqual(shrink ? 50f : 57f, component.armor.CurrentValue);
            Assert.AreEqual(shrink ? 1 : 3, component.notifications.Count);
            Assert.IsTrue(handler.IsEffectActive(effect));
        }

        [TestCase(ModifierDurationType.Instant, TestName = "InstantEffectsSkipMissingAttributes")]
        [TestCase(ModifierDurationType.Duration, TestName = "TimedEffectsSkipMissingAttributes")]
        [TestCase(ModifierDurationType.Infinite, TestName = "InfiniteEffectsSkipMissingAttributes")]
        public void EffectsSkipMissingAttributesAndKeepValidChangesInOrder(
            ModifierDurationType durationType
        )
        {
            const string tag = "Boost";
            TestAttributesComponent stats = CreateStats();
            stats.armor = null;
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            TagHandler tags = stats.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(tag);
            effect.durationType = durationType;
            effect.effectTags.Add(tag);
            effect.modifications = ModificationsWithMissingTargets();

            EffectHandle? handle = handler.ApplyEffect(effect);

            Assert.IsTrue(tags.HasTag(tag));
            AssertHealthChanges(stats);
            if (durationType == ModifierDurationType.Instant)
            {
                Assert.IsFalse(handle.HasValue);
                Assert.IsFalse(handler.IsEffectActive(effect));
                return;
            }

            Assert.IsTrue(handle.HasValue);
            Assert.IsTrue(handle.Value.IsActive);
            handle.Value.Remove();
            Assert.IsFalse(handle.Value.IsActive);
            Assert.IsFalse(tags.HasTag(tag));
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(4, stats.notifications.Count);
        }

        [TestCase(Health, 100f, 0, TestName = "PeriodicLookup.CancelFirst")]
        [TestCase(Armor, 95f, 1, TestName = "PeriodicLookup.CancelSecond")]
        public void CancellingDuringLookupStopsTheCurrentAndLaterChanges(
            string field,
            float expectedHealth,
            int expectedNotifications
        )
        {
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateEffect(
                nameof(CancellingDuringLookupStopsTheCurrentAndLaterChanges)
            );
            effect.durationType = ModifierDurationType.Infinite;
            effect.periodicEffects.Add(
                new PeriodicEffectDefinition
                {
                    interval = 1f,
                    modifications = new List<AttributeModification>
                    {
                        new(Health, ModificationAction.Addition, -5f),
                        new(Armor, ModificationAction.Addition, -7f),
                    },
                }
            );
            Assert.IsTrue(handler.TryApplyEffect(effect, out EffectHandle handle));
            Dictionary<string, Func<object, Attribute>> getters =
                AttributeUtilities.GetOptimizedAttributeFields(typeof(TestAttributesComponent));
            Assert.IsTrue(getters.TryGetValue(field, out Func<object, Attribute> original));
            try
            {
                getters[field] = owner =>
                {
                    getters[field] = original;
                    handle.Remove();
                    return original(owner);
                };
                Assert.AreEqual(1, handler.ProcessPeriodicEffects(Time.time, 0f));
            }
            finally
            {
                getters[field] = original;
            }

            Assert.IsFalse(handler.IsHandleActive(handle));
            Assert.AreEqual(0, handler.ProcessPeriodicEffects(Time.time + 1f, 1f));
            Assert.AreEqual(expectedHealth, stats.health.CurrentValue);
            Assert.AreEqual(50f, stats.armor.CurrentValue);
            Assert.AreEqual(expectedNotifications, stats.notifications.Count);
            if (0 < expectedNotifications)
            {
                Assert.AreEqual((Health, 100f, expectedHealth), stats.notifications[0]);
            }
        }

        [Test]
        public void PeriodicEffectsSkipMissingAttributesAndKeepTheTickAfterRemoval()
        {
            const string tag = "Regeneration";
            TestAttributesComponent stats = CreateStats();
            stats.armor = null;
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            TagHandler tags = stats.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(tag);
            effect.durationType = ModifierDurationType.Infinite;
            effect.effectTags.Add(tag);
            effect.periodicEffects.Add(
                new PeriodicEffectDefinition
                {
                    interval = 1f,
                    modifications = ModificationsWithMissingTargets(),
                }
            );

            Assert.IsTrue(handler.TryApplyEffect(effect, out EffectHandle handle));
            Assert.IsEmpty(stats.notifications);
            Assert.AreEqual(1, handler.ProcessPeriodicEffects(Time.time, 0f));
            Assert.IsTrue(tags.HasTag(tag));
            AssertHealthChanges(stats);

            handle.Remove();

            Assert.IsFalse(tags.HasTag(tag));
            Assert.AreEqual(0, handler.ProcessPeriodicEffects(Time.time + 1f, 1f));
            AssertHealthChanges(stats);
        }

        [Test]
        public void ApplyingAndRemovingAnEffectPreservesAWhitespaceOnlyFieldKey()
        {
            const string key = "  ";
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            AttributeEffect effect = CreateEffect(
                nameof(ApplyingAndRemovingAnEffectPreservesAWhitespaceOnlyFieldKey)
            );
            effect.modifications.Add(
                new AttributeModification(key, ModificationAction.Addition, 7f)
            );
            Dictionary<string, Func<object, Attribute>> getters =
                AttributeUtilities.GetOptimizedAttributeFields(typeof(TestAttributesComponent));
            bool hadGetter = getters.TryGetValue(key, out Func<object, Attribute> previous);
            try
            {
                Assert.IsTrue(
                    getters.TryGetValue(Health, out Func<object, Attribute> healthGetter)
                );
                getters[key] = healthGetter;
                EffectHandle handle = handler.ApplyEffect(effect).Value;

                Assert.AreEqual(107f, stats.health.CurrentValue);
                Assert.AreEqual((key, 100f, 107f), stats.notifications[0]);
                handle.Remove();
                Assert.AreEqual(100f, stats.health.CurrentValue);
                Assert.AreEqual(2, stats.notifications.Count);
                Assert.AreEqual((key, 107f, 100f), stats.notifications[1]);
            }
            finally
            {
                if (hadGetter)
                {
                    getters[key] = previous;
                }
                else
                {
                    getters.Remove(key);
                }
            }
        }

        [Test]
        public void ReinitializedFieldsReceiveChangesAfterSkippingNullValues()
        {
            TestAttributesComponent stats = CreateStats();
            stats.armor = null;
            AttributeModification[] changes =
            {
                new AttributeModification(Armor, ModificationAction.Addition, 3f),
            };

            stats.ApplyAttributeModifications(changes, null);
            Assert.IsEmpty(stats.notifications);
            stats.armor = new Attribute(40f);
            stats.ApplyAttributeModifications(changes, null);

            Assert.AreEqual(43f, stats.armor.CurrentValue);
            Assert.AreEqual(1, stats.notifications.Count);
            Assert.AreEqual((Armor, 40f, 43f), stats.notifications[0]);
        }

        [Test]
        public void SubscriberFailuresStillRollBackEffectsWithMissingAttributes()
        {
            const string tag = "Shield";
            TestAttributesComponent stats = CreateStats();
            EffectHandler handler = stats.GetComponent<EffectHandler>();
            TagHandler tags = stats.GetComponent<TagHandler>();
            AttributeEffect effect = CreateHealthGrant();
            effect.effectTags.Add(tag);
            effect.modifications.Insert(0, default);
            InvalidOperationException failure = new("Health subscriber failed");
            stats.OnAttributeModified += (_, previous, current) =>
            {
                if (previous < current)
                {
                    throw failure;
                }
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.TryApplyEffect(effect, out _)
                )
            );
            Assert.IsFalse(handler.IsEffectActive(effect));
            Assert.IsFalse(tags.HasTag(tag));
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(2, stats.notifications.Count);
        }

        [UnityTest]
        public IEnumerator ForceApplyAttributeModificationsSkipsUnknownAttributes()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.modifications.Add(
                    new AttributeModification
                    {
                        attribute = "missing",
                        action = ModificationAction.Addition,
                        value = 5f,
                    }
                );
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            component.ForceApplyAttributeModifications(handle);
            Assert.IsEmpty(component.notifications);
            yield return null;
        }

        /// <summary>
        /// A default handle carries no effect, and these are public entry points -- reaching the
        /// modification list through it must answer "nothing to do" rather than throw.
        /// </summary>
        [UnityTest]
        public IEnumerator ForceModificationEntryPointsIgnoreAMissingEffect()
        {
            GameObject entity = CreateTrackedGameObject(
                "Attributes",
                typeof(TestAttributesComponent)
            );
            TestAttributesComponent component = entity.GetComponent<TestAttributesComponent>();

            EffectHandle handleWithoutEffect = default;
            Assert.DoesNotThrow(() =>
                component.ForceApplyAttributeModifications(handleWithoutEffect)
            );
            Assert.DoesNotThrow(() =>
                component.ForceRemoveAttributeModifications(handleWithoutEffect)
            );
            Assert.DoesNotThrow(() =>
                component.ForceApplyAttributeModifications((AttributeEffect)null)
            );
            Assert.DoesNotThrow(() =>
                component.ApplyAttributeModifications(null, handleWithoutEffect)
            );

            Assert.AreEqual(100f, component.health.CurrentValue);
            Assert.IsEmpty(component.notifications);
            yield return null;
        }

        private void AssertGrantBurst(int grantCount, int modifierCount, bool measure)
        {
            TestAttributesComponent stats = CreateStats();
            AttributeEffect effect = CreateEffect(nameof(AssertGrantBurst));
            for (int i = 0; i < modifierCount; ++i)
            {
                effect.modifications.Add(
                    new AttributeModification(Health, ModificationAction.Addition, 1f)
                );
            }

            EffectHandle[] handles = new EffectHandle[grantCount];
            for (int i = 0; i < handles.Length; ++i)
            {
                handles[i] = EffectHandle.CreateInstance(effect);
            }

            float peak = 0f;
            void Exercise()
            {
                stats.notifications.Clear();
                foreach (EffectHandle handle in handles)
                {
                    stats.ForceApplyAttributeModifications(handle);
                }
                peak = stats.health.CurrentValue;
                foreach (EffectHandle handle in handles)
                {
                    stats.ForceRemoveAttributeModifications(handle);
                }
            }

            Exercise();
            if (measure)
            {
                Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(Exercise));
            }
            else
            {
                Exercise();
            }
            int total = grantCount * modifierCount;
            Assert.AreEqual(100f + total, peak);
            Assert.AreEqual(100f, stats.health.CurrentValue);
            Assert.AreEqual(2 * total, stats.notifications.Count);
        }

        private TestAttributesComponent CreateStats()
        {
            return CreateTrackedGameObject(nameof(CreateStats), typeof(TestAttributesComponent))
                .GetComponent<TestAttributesComponent>();
        }

        private AttributeEffect CreateHealthGrant()
        {
            AttributeEffect effect = CreateEffect(nameof(CreateHealthGrant));
            effect.modifications.Add(
                new AttributeModification(Health, ModificationAction.Addition, 5f)
            );
            return effect;
        }
    }
}
