// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;
    using Attribute = WallstopStudios.UnityHelpers.Tags.Attribute;
    using Object = UnityEngine.Object;

    [TestFixture]
    [Category("Fast")]
    public sealed class EffectExpirationRefreshTests : TagsTestBase
    {
        private const string Health = nameof(TestAttributesComponent.health);
        private const string Armor = nameof(TestAttributesComponent.armor);
        private const string Shield = "Shield";

        private static void AssertRemaining(
            EffectHandler handler,
            EffectHandle handle,
            float seconds
        )
        {
            Assert.IsTrue(handle.IsActive);
            Assert.IsTrue(handler.TryGetRemainingDuration(handle, 12f, out float remaining));
            Assert.AreEqual(seconds, remaining, 0.0001f);
        }

        private static void AssertStats(TestAttributesComponent stats, float health, float armor)
        {
            Assert.AreEqual(health, stats.health.CurrentValue);
            Assert.AreEqual(armor, stats.armor.CurrentValue);
        }

        [TestCase(false, false, TestName = "FailedRefresh.LateStats.KeepDuration")]
        [TestCase(false, true, TestName = "FailedRefresh.LateStats.ResetDuration")]
        [TestCase(true, false, TestName = "FailedRefresh.RestoredFields.KeepDuration")]
        [TestCase(true, true, TestName = "FailedRefresh.RestoredFields.ResetDuration")]
        public void FailedRefreshRestoresStatsAndAllowsACompleteRetry(
            bool restoreFields,
            bool reset
        )
        {
            EffectHandler handler = CreateTarget();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateShield();
            effect.resetDurationOnReapplication = reset;
            TestAttributesComponent stats = null;
            if (restoreFields)
            {
                stats = handler.gameObject.AddComponent<TestAttributesComponent>();
                stats.health = null;
                stats.armor = null;
            }
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            if (restoreFields)
            {
                stats.ResetAttributes();
            }
            else
            {
                stats = handler.gameObject.AddComponent<TestAttributesComponent>();
            }

            InvalidOperationException failure = new("Interrupted health bonus");
            bool interrupted = false;
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (!interrupted)
                {
                    interrupted = true;
                    throw failure;
                }
            };
            int removed = 0;
            handler.OnEffectRemoved += _ => ++removed;

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            Assert.AreEqual(0, removed);
            AssertRemaining(handler, original, 7f);
            AssertStats(stats, 100f, 50f);
            Assert.AreEqual(2, stats.notifications.Count);
            Assert.AreEqual((Health, 107f, 100f), stats.notifications[1]);
            Assert.IsTrue(tags.HasTag(Shield));

            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f, 40f).Value));
            AssertRemaining(handler, original, reset ? 40f : 7f);
            AssertStats(stats, 107f, 55f);
            Assert.AreEqual(4, stats.notifications.Count);
            float expiry = reset ? 52f : 19f;
            handler.ProcessEffectExpirations(expiry - 1f);
            Assert.IsTrue(original.IsActive);
            handler.ProcessEffectExpirations(expiry);
            Assert.IsFalse(original.IsActive);
            Assert.AreEqual(1, removed);
            AssertStats(stats, 100f, 50f);
            Assert.IsFalse(tags.HasTag(Shield));
        }

        [Test]
        public void InactiveRefreshSeesNewStatsAndRestoresThemBeforeRetry()
        {
            GameObject template = CreateTrackedGameObject(
                nameof(InactiveRefreshSeesNewStatsAndRestoresThemBeforeRetry)
            );
            template.SetActive(false);
            GameObject target = Track(Object.Instantiate(template));
            EffectHandler handler = target.AddComponent<EffectHandler>();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent stats = target.AddComponent<TestAttributesComponent>();

            float observed = 0f;
            InvalidOperationException failure = new("Reject first refresh");
            void Reject(EffectHandle _)
            {
                observed = stats.health.CurrentValue;
                throw failure;
            }

            handler.OnEffectApplied += Reject;
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f)
                )
            );
            handler.OnEffectApplied -= Reject;
            Assert.IsFalse(target.activeInHierarchy);
            Assert.AreEqual(107f, observed);
            AssertStats(stats, 100f, 50f);
            AssertRemaining(handler, original, 7f);

            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f).Value));
            AssertRemaining(handler, original, 9f);
            AssertStats(stats, 107f, 55f);
            target.SetActive(true);
            AssertStats(stats, 107f, 55f);
            original.Remove();
            AssertStats(stats, 100f, 50f);
        }

        [Test]
        public void FailedRefreshStopsNotificationsWhenRollbackDestroysTheRecipient()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            Attribute health = stats.health;
            Attribute armor = stats.armor;
            int removals = 0;
            stats.OnAttributeModified += (_, previous, current) =>
            {
                if (current < previous && ++removals == 1)
                {
                    Object.DestroyImmediate(stats); // UNH-SUPPRESS UNH001: remove the recipient during its first rollback callback
                }
            };
            InvalidOperationException failure = new("Reject refresh");
            handler.OnEffectApplied += _ => throw failure;
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f)
                )
            );
            Assert.IsTrue(stats == null);
            Assert.AreEqual(1, removals);
            Assert.AreEqual(100f, health.CurrentValue);
            Assert.AreEqual(50f, armor.CurrentValue);
            AssertRemaining(handler, original, 7f);
            original.Remove();
            Assert.IsFalse(original.IsActive);
        }

        [Test]
        public void FailedRefreshRemovesOnlyItsNewGrantsOnASharedStat()
        {
            EffectHandler handler = CreateTarget();
            TestAttributesComponent prior =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f, 9f).Value;
            TestAttributesComponent first =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            TestAttributesComponent second =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            first.health = prior.health;
            second.health = prior.health;
            int grants = 0;
            InvalidOperationException failure = new("Last stat failed");
            void InterruptLastGrant(string name, float previous, float current)
            {
                if (
                    string.Equals(name, Armor, StringComparison.Ordinal)
                    && previous < current
                    && ++grants == 2
                )
                {
                    throw failure;
                }
            }

            first.OnAttributeModified += InterruptLastGrant;
            second.OnAttributeModified += InterruptLastGrant;
            effect.duration = 40f;
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f)
                )
            );
            AssertRemaining(handler, original, 7f);
            Assert.AreEqual(2, prior.notifications.Count);
            AssertStats(prior, 107f, 55f);
            AssertStats(first, 107f, 50f);
            AssertStats(second, 107f, 50f);
            Assert.IsTrue(handler.RefreshEffect(original, false, 12f));
            AssertRemaining(handler, original, 9f);

            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f).Value));
            Assert.AreEqual(4, grants);
            AssertRemaining(handler, original, 40f);
            AssertStats(first, 121f, 55f);
            AssertStats(second, 121f, 55f);
            original.Remove();
            AssertStats(prior, 100f, 50f);
            AssertStats(first, 100f, 50f);
            AssertStats(second, 100f, 50f);
        }

        [TestCase(false, TestName = "FailedRefresh.Callback.RemovesHandle")]
        [TestCase(true, TestName = "FailedRefresh.Callback.ReplacesHandle")]
        public void FailedRefreshLeavesAReentrantRemovalIntact(bool replace)
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffect(effect).Value;
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            bool interrupted = false;
            EffectHandle replacement = default;
            InvalidOperationException failure = new("Handle removed");
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (interrupted)
                {
                    return;
                }
                interrupted = true;
                original.Remove();
                if (replace)
                {
                    replacement = handler.ApplyEffect(effect, 5f).Value;
                }
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.TryApplyEffect(effect, 40f, out _)
                )
            );
            Assert.IsFalse(original.IsActive);
            Assert.IsFalse(handler.TryGetRemainingDuration(original, out _));
            Assert.AreEqual(replace, replacement.IsActive);
            Assert.AreEqual(replace, handler.GetComponent<TagHandler>().HasTag(Shield));
            AssertStats(stats, replace ? 107f : 100f, replace ? 55f : 50f);
            replacement.Dispose();
            AssertStats(stats, 100f, 50f);
            Assert.IsFalse(handler.GetComponent<TagHandler>().HasTag(Shield));
        }

        [Test]
        public void FailedRefreshKeepsANewGrantForTheSameHandle()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            bool interrupted = false;
            InvalidOperationException failure = new("Grant replaced");
            stats.OnAttributeModified += (_, _, _) =>
            {
                if (interrupted)
                {
                    return;
                }
                interrupted = true;
                stats.ForceRemoveAttributeModifications(original);
                stats.ForceApplyAttributeModifications(original);
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            AssertRemaining(handler, original, 7f);
            AssertStats(stats, 107f, 55f);
            Assert.AreEqual(4, stats.notifications.Count);
            original.Remove();
            AssertStats(stats, 100f, 50f);
        }

        [TestCase(false, TestName = "FailedRefresh.NestedApplication.KeepsIdenticalTimer")]
        [TestCase(true, TestName = "FailedRefresh.ExplicitRefresh.KeepsIdenticalTimer")]
        public void SuccessfulNestedRefreshOwnsTheTimerEvenWhenItsValueMatches(bool explicitRefresh)
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            bool nested = false;
            InvalidOperationException failure = new("Outer application failed");
            handler.OnEffectApplied += _ =>
            {
                if (nested)
                {
                    return;
                }
                nested = true;
                if (explicitRefresh)
                {
                    Assert.IsTrue(handler.RefreshEffect(original, true, 12f));
                }
                else
                {
                    Assert.IsTrue(
                        original.Equals(handler.ApplyEffectAtTime(effect, 12f, 40f).Value)
                    );
                }
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            AssertRemaining(handler, original, 40f);
            handler.ProcessEffectExpirations(19f);
            Assert.IsTrue(original.IsActive);
            handler.ProcessEffectExpirations(52f);
            Assert.IsFalse(original.IsActive);
        }

        [Test]
        public void FailedRefreshAllowsAnotherRefreshFromARollbackNotification()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent first =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            TestAttributesComponent second =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            bool interrupted = false;
            bool retried = false;
            InvalidOperationException failure = new("Effect notification failed");
            handler.OnEffectApplied += _ =>
            {
                if (!interrupted)
                {
                    interrupted = true;
                    throw failure;
                }
            };
            void RetryOnRemoval(string name, float previous, float current)
            {
                if (retried || previous <= current)
                {
                    return;
                }
                retried = true;
                AssertRemaining(handler, original, 7f);
                AssertStats(first, 100f, 50f);
                AssertStats(second, 100f, 50f);
                Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f, 16f).Value));
            }

            first.OnAttributeModified += RetryOnRemoval;
            second.OnAttributeModified += RetryOnRemoval;
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            Assert.IsTrue(retried);
            AssertRemaining(handler, original, 16f);
            AssertStats(first, 107f, 55f);
            AssertStats(second, 107f, 55f);
            original.Remove();
            AssertStats(first, 100f, 50f);
            AssertStats(second, 100f, 50f);
        }

        [TestCase(true, TestName = "FailedRefresh.OriginalTagsAndCosmetics.Survive")]
        [TestCase(false, TestName = "FailedRefresh.NewTagsAndCosmetics.RollBack")]
        public void FailedRefreshReleasesOnlyTheTagsAndCosmeticsItStarted(bool originalGrants)
        {
            EffectHandler handler = CreateTarget();
            TagHandler tags = handler.GetComponent<TagHandler>();
            GameObject template = CreateTrackedGameObject(Shield, typeof(CosmeticEffectData));
            ProbeCosmeticComponent cosmetic = template.AddComponent<ProbeCosmeticComponent>();
            AttributeEffect effect = CreateShield();
            effect.effectTags.Clear();
            tags.ApplyTag(Shield);
            if (originalGrants)
            {
                effect.effectTags.Add(Shield);
                effect.cosmeticEffects.Add(template.GetComponent<CosmeticEffectData>());
            }

            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            if (!originalGrants)
            {
                effect.effectTags.Add(Shield);
                effect.cosmeticEffects.Add(template.GetComponent<CosmeticEffectData>());
            }

            InvalidOperationException failure = new("Effect listener failed");
            void Interrupt(EffectHandle handle)
            {
                throw failure;
            }

            handler.OnEffectApplied += Interrupt;
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            handler.OnEffectApplied -= Interrupt;
            AssertRemaining(handler, original, 7f);
            Assert.IsTrue(tags.TryGetTagCount(Shield, out int actual));
            Assert.AreEqual(originalGrants ? 2 : 1, actual);
            Assert.AreEqual(1, cosmetic.appliedTargets.Count);
            Assert.AreEqual(originalGrants ? 0 : 1, cosmetic.removedTargets.Count);
            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f, 40f).Value));
            Assert.AreEqual(originalGrants ? 1 : 2, cosmetic.appliedTargets.Count);
            Assert.IsTrue(tags.TryGetTagCount(Shield, out actual));
            Assert.AreEqual(2, actual);
            original.Remove();
            CollectionAssert.AreEqual(cosmetic.appliedTargets, cosmetic.removedTargets);
            Assert.IsTrue(tags.TryGetTagCount(Shield, out actual));
            Assert.AreEqual(1, actual);
        }

        [Test]
        public void FailedRefreshKeepsSuccessfulGrantsFromANestedRefresh()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent first =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            TestAttributesComponent added = null;
            InvalidOperationException failure = new("Outer grant failed");
            first.OnAttributeModified += (_, _, _) =>
            {
                if (added != null)
                {
                    return;
                }
                added = handler.gameObject.AddComponent<TestAttributesComponent>();
                Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f, 15f).Value));
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            AssertRemaining(handler, original, 15f);
            AssertStats(first, 100f, 50f);
            AssertStats(added, 107f, 55f);
            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f).Value));
            AssertStats(first, 107f, 55f);
            AssertStats(added, 107f, 55f);
            original.Remove();
            AssertStats(first, 100f, 50f);
            AssertStats(added, 100f, 50f);
        }

        [Test]
        public void FailedRefreshPreservesTheFirstExceptionWhenRollbackThrows()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            InvalidOperationException failure = new("First failure");
            bool failOnce = true;
            handler.OnEffectApplied += _ =>
            {
                if (failOnce)
                {
                    failOnce = false;
                    throw failure;
                }
            };
            bool cleanupFailed = false;
            stats.OnAttributeModified += (_, previous, current) =>
            {
                if (current < previous && !cleanupFailed)
                {
                    cleanupFailed = true;
                    throw new ArgumentException("Cleanup failed");
                }
            };

            ExpectWallstopLog(
                LogType.Error,
                new Regex("Effect teardown raised a second exception")
            );
            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            Assert.IsTrue(cleanupFailed);
            Assert.AreEqual(4, stats.notifications.Count);
            AssertRemaining(handler, original, 7f);
            AssertStats(stats, 100f, 50f);
            Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f).Value));
            AssertStats(stats, 107f, 55f);
            original.Remove();
            AssertStats(stats, 100f, 50f);
        }

        [Test]
        public void FailedRefreshDoesNotUndoManuallyRenewedTags()
        {
            EffectHandler handler = CreateTarget();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateShield();
            effect.effectTags.Clear();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            effect.effectTags.Add(Shield);
            InvalidOperationException failure = new("After renewing tags");
            handler.OnEffectApplied += _ =>
            {
                Assert.IsTrue(tags.ForceRemoveTags(original));
                tags.ForceApplyTags(original);
                throw failure;
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            AssertRemaining(handler, original, 7f);
            Assert.IsTrue(tags.TryGetTagCount(Shield, out int actual));
            Assert.AreEqual(1, actual);
            original.Remove();
            Assert.IsFalse(tags.HasTag(Shield));
        }

        [Test]
        public void FailedNestedRefreshRestoresTheOriginalExpiry()
        {
            EffectHandler handler = CreateTarget();
            AttributeEffect effect = CreateShield();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            bool nested = false;
            InvalidOperationException failure = new("Nested application failed");
            handler.OnEffectApplied += _ =>
            {
                if (nested)
                {
                    throw failure;
                }
                nested = true;
                Assert.IsTrue(original.Equals(handler.ApplyEffectAtTime(effect, 12f, 18f).Value));
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            AssertRemaining(handler, original, 7f);
            handler.ProcessEffectExpirations(19f);
            Assert.IsFalse(original.IsActive);
            Assert.IsFalse(handler.GetComponent<TagHandler>().HasTag(Shield));
        }

        [TestCase(nameof(TagHandler.ApplyTag), TestName = "FailedRefresh.Rollback.KeepsDirectTag")]
        [TestCase(
            nameof(TagHandler.ForceApplyTags),
            TestName = "FailedRefresh.Rollback.KeepsSameHandleTags"
        )]
        [TestCase(
            nameof(EffectHandler.ApplyEffect),
            TestName = "FailedRefresh.Rollback.KeepsRecursiveRefresh"
        )]
        public void RollbackCannotConsumeTagsRenewedByARemovalCallback(string renewal)
        {
            EffectHandler handler = CreateTarget();
            TagHandler tags = handler.GetComponent<TagHandler>();
            AttributeEffect effect = CreateShield();
            effect.effectTags.Clear();
            EffectHandle original = handler.ApplyEffectAtTime(effect, 10f).Value;
            effect.effectTags.Add(Shield);
            TestAttributesComponent stats =
                handler.gameObject.AddComponent<TestAttributesComponent>();
            InvalidOperationException failure = new("Interrupted grant");
            bool interrupted = false;
            bool renewed = false;
            stats.OnAttributeModified += (_, previous, current) =>
            {
                if (!interrupted)
                {
                    interrupted = true;
                    throw failure;
                }
                if (renewed || previous <= current)
                {
                    return;
                }
                renewed = true;
                Assert.IsEmpty(tags.RemoveTag(Shield));
                if (string.Equals(renewal, nameof(TagHandler.ApplyTag), StringComparison.Ordinal))
                {
                    tags.ApplyTag(Shield);
                }
                else if (
                    string.Equals(
                        renewal,
                        nameof(TagHandler.ForceApplyTags),
                        StringComparison.Ordinal
                    )
                )
                {
                    tags.ForceApplyTags(original);
                }
                else
                {
                    Assert.IsTrue(
                        original.Equals(handler.ApplyEffectAtTime(effect, 12f, 13f).Value)
                    );
                }
            };

            Assert.AreSame(
                failure,
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ApplyEffectAtTime(effect, 12f, 40f)
                )
            );
            Assert.IsTrue(renewed);
            bool retry = string.Equals(
                renewal,
                nameof(EffectHandler.ApplyEffect),
                StringComparison.Ordinal
            );
            bool independent = string.Equals(
                renewal,
                nameof(TagHandler.ApplyTag),
                StringComparison.Ordinal
            );
            AssertRemaining(handler, original, retry ? 13f : 7f);
            AssertStats(stats, retry ? 107f : 100f, retry ? 55f : 50f);
            Assert.IsTrue(tags.TryGetTagCount(Shield, out int count));
            Assert.AreEqual(1, count);
            List<EffectHandle> owners = tags.GetHandlesWithTag(Shield);
            Assert.AreEqual(independent ? 0 : 1, owners.Count);
            if (!independent)
            {
                Assert.IsTrue(original.Equals(owners[0]));
            }
            original.Remove();
            AssertStats(stats, 100f, 50f);
            Assert.IsEmpty(tags.GetHandlesWithTag(Shield));
            Assert.AreEqual(independent, tags.HasTag(Shield));
            Assert.IsEmpty(tags.RemoveTag(Shield));
            Assert.IsFalse(tags.HasTag(Shield));
        }

        [TestCase(0, false)]
        [TestCase(1, false)]
        [TestCase(2, false)]
        [TestCase(0, true)]
        [TestCase(1, true)]
        [TestCase(2, true)]
        public void RemovalCallbackRefreshPreservesOtherExpiredHandles(int refreshMode, bool throws)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(EffectExpirationRefreshTests),
                typeof(EffectHandler)
            );
            EffectHandler handler = entity.GetComponent<EffectHandler>();
            List<EffectHandle> handles = new();
            for (int i = 0; i < 3; ++i)
            {
                AttributeEffect effect = CreateEffect("Expiring" + i, authored =>
                {
                    authored.duration = 5f;
                    authored.resetDurationOnReapplication = true;
                });
                handles.Add(handler.ApplyEffectAtTime(effect, 0f).Value);
            }

            int removedCount = 0;
            handler.OnEffectRemoved += removed =>
            {
                ++removedCount;
                if (removedCount != 1)
                {
                    return;
                }
                foreach (EffectHandle handle in handles)
                {
                    if (handle.id == removed.id)
                    {
                        continue;
                    }
                    if (refreshMode == 0)
                    {
                        Assert.IsTrue(handler.RefreshEffect(handle, false, 10f));
                    }
                    else if (refreshMode == 1)
                    {
                        Assert.IsTrue(
                            handle.Equals(handler.EnsureHandle(handle.effect, true, 10f).Value)
                        );
                    }
                    else
                    {
                        Assert.IsTrue(
                            handle.Equals(handler.ApplyEffectAtTime(handle.effect, 10f).Value)
                        );
                    }
                }
                if (throws)
                {
                    throw new InvalidOperationException("Removal callback failure");
                }
            };

            if (throws)
            {
                Assert.Throws<InvalidOperationException>(() =>
                    handler.ProcessEffectExpirations(10f)
                );
            }
            else
            {
                handler.ProcessEffectExpirations(10f);
            }
            Assert.AreEqual(1, removedCount);
            Assert.AreEqual(2, handler.GetActiveEffects().Count);
            handler.ProcessEffectExpirations(14f);
            Assert.AreEqual(2, handler.GetActiveEffects().Count);
            handler.ProcessEffectExpirations(15f);
            Assert.AreEqual(3, removedCount);
            Assert.IsEmpty(handler.GetActiveEffects());
        }

        private EffectHandler CreateTarget()
        {
            return CreateTrackedGameObject(
                    nameof(EffectExpirationRefreshTests),
                    typeof(EffectHandler)
                )
                .GetComponent<EffectHandler>();
        }

        private AttributeEffect CreateShield()
        {
            AttributeEffect effect = CreateEffect(Shield);
            effect.stackingMode = EffectStackingMode.Refresh;
            effect.duration = 9f;
            effect.resetDurationOnReapplication = true;
            effect.effectTags.Add(Shield);
            effect.modifications.Add(
                new AttributeModification(Health, ModificationAction.Addition, 7f)
            );
            effect.modifications.Add(
                new AttributeModification(Armor, ModificationAction.Addition, 5f)
            );
            return effect;
        }
    }
}
