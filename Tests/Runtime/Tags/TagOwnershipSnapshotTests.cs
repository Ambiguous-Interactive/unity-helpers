// MIT License - Copyright (c) 2026 wallstop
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
    using Object = UnityEngine.Object;

    [TestFixture]
    [Category("Fast")]
    public sealed class TagOwnershipSnapshotTests : TagsTestBase
    {
        private const string OwnedTag = "Owned";
        private const string OtherTag = "Other";
        private const string InnerTag = "Inner";

        /// <summary>Repeated application and removal reuse warmed tag storage.</summary>
        [Test]
        public void RemovingAnEffectWithMultipleTagsAllocatesNothingAfterWarmup()
        {
            const int iterations = 32;
            const int capacity = 256;
            const int warmup = 8;
            byte[] retained = null;
            long control = ProfilerAllocationCounter.Measure(
                () => retained = new byte[4096],
                iterations,
                capacity,
                warmup
            );
            GC.KeepAlive(retained);
            if (control == 0)
            {
                Assert.Ignore("The profiler did not observe retained arrays.");
            }
            Assert.LessOrEqual(iterations, control);

            TagHandler tags = CreateTrackedGameObject(
                    nameof(TagOwnershipSnapshotTests),
                    typeof(TagHandler)
                )
                .GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag);
            effect.effectTags.Add(OwnedTag);
            effect.effectTags.Add(OtherTag);
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            int notifications = 0;
            tags.OnTagRemoved += _ => ++notifications;
            int removals = 0;
            void Exercise()
            {
                tags.ForceApplyTags(handle);
                if (tags.ForceRemoveTags(handle))
                {
                    ++removals;
                }
            }

            long events = ProfilerAllocationCounter.Measure(Exercise, iterations, capacity, warmup);
            Assert.AreEqual(0, events);
            Assert.AreEqual(
                warmup + iterations * ProfilerAllocationCounter.MinimumSampleCount,
                removals
            );
            Assert.AreEqual(2 * removals, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
            Assert.IsEmpty(tags.GetHandlesWithTag(OwnedTag));
            Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
        }

        [TestCase(false, false, TestName = "LaterTag.Removal.KeepsDirectReplacement")]
        [TestCase(true, false, TestName = "LaterTag.Removal.KeepsTrackedReplacement")]
        [TestCase(false, true, TestName = "LaterTag.NestedFailure.KeepsDirectReplacement")]
        [TestCase(true, true, TestName = "LaterTag.NestedFailure.KeepsTrackedReplacement")]
        public void RemovingOneTagCannotConsumeTheReplacementForALaterTag(bool tracked, bool nested)
        {
            TagHandler tags = CreateTrackedGameObject(
                    nameof(TagOwnershipSnapshotTests),
                    typeof(TagHandler)
                )
                .GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag);
            effect.effectTags.Add(OwnedTag);
            effect.effectTags.Add(OtherTag);
            EffectHandle first = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(first);
            AttributeEffect inner = CreateEffect(InnerTag);
            inner.effectTags.Add(InnerTag);
            inner.effectTags.Add(OtherTag);
            EffectHandle second = EffectHandle.CreateInstance(inner);
            if (nested)
            {
                tags.ForceApplyTags(second);
                tags.ApplyTag(OtherTag);
            }
            System.InvalidOperationException failure = new("Nested removal failed");
            int renewals = 0;
            tags.OnTagRemoved += tag =>
            {
                if (nested && string.Equals(tag, OwnedTag, StringComparison.Ordinal))
                {
                    Assert.IsTrue(tags.ForceRemoveTags(second));
                    return;
                }
                if (!string.Equals(tag, nested ? InnerTag : OwnedTag, StringComparison.Ordinal))
                {
                    return;
                }
                ++renewals;
                Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
                Assert.IsEmpty(tags.RemoveTag(OtherTag));
                if (tracked)
                {
                    effect.effectTags.Clear();
                    effect.effectTags.Add(OtherTag);
                    tags.ForceApplyTags(first);
                }
                else
                {
                    tags.ApplyTag(OtherTag);
                }
                if (nested)
                {
                    throw failure;
                }
            };

            if (nested)
            {
                Assert.AreSame(
                    failure,
                    Assert.Throws<System.InvalidOperationException>(() =>
                        tags.ForceRemoveTags(first)
                    )
                );
            }
            else
            {
                Assert.IsTrue(tags.ForceRemoveTags(first));
            }

            Assert.AreEqual(1, renewals);
            Assert.IsTrue(tags.TryGetTagCount(OtherTag, out int current));
            Assert.AreEqual(1, current);
            List<EffectHandle> owners = tags.GetHandlesWithTag(OtherTag);
            Assert.AreEqual(tracked ? 1 : 0, owners.Count);
            if (tracked)
            {
                Assert.IsTrue(first.Equals(owners[0]));
            }
            Assert.AreEqual(tracked, tags.ForceRemoveTags(first));
            Assert.AreEqual(!tracked, tags.HasTag(OtherTag));
            Assert.IsEmpty(tags.RemoveTag(OtherTag));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [Test]
        public void AReplacementEffectKeepsTheTagItAcquiredDuringRemoval()
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(EffectHandler)
            );
            EffectHandler handler = entity.GetComponent<EffectHandler>();
            TagHandler tags = entity.GetComponent<TagHandler>();
            AttributeEffect initial = CreateEffect(OwnedTag);
            initial.effectTags.Add(OwnedTag);
            initial.effectTags.Add(OtherTag);
            AttributeEffect replacement = CreateEffect(OtherTag);
            replacement.effectTags.Add(OtherTag);
            EffectHandle first = handler.ApplyEffect(initial).Value;
            EffectHandle second = default;
            tags.OnTagRemoved += tag =>
            {
                if (string.Equals(tag, OwnedTag, StringComparison.Ordinal))
                {
                    Assert.IsFalse(first.IsActive);
                    Assert.IsEmpty(tags.RemoveTag(OtherTag));
                    second = handler.ApplyEffect(replacement).Value;
                }
            };

            first.Remove();
            Assert.IsTrue(second.IsActive);
            CollectionAssert.AreEqual(new[] { second }, handler.GetActiveEffects());
            CollectionAssert.AreEqual(new[] { second }, tags.GetHandlesWithTag(OtherTag));
            Assert.IsTrue(tags.TryGetTagCount(OtherTag, out int count));
            Assert.AreEqual(1, count);
            second.Remove();
            Assert.IsEmpty(tags.GetActiveTags());
            Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
            Assert.IsEmpty(handler.GetActiveEffects());
        }

        [Test]
        public void DuplicateTagRemovalPreservesTheNewCountDuringANotification()
        {
            TagHandler tags = CreateTrackedGameObject(
                    nameof(TagOwnershipSnapshotTests),
                    typeof(TagHandler)
                )
                .GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag);
            effect.effectTags.Add(OwnedTag);
            effect.effectTags.Add(OwnedTag);
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(handle);
            List<uint> observed = new();
            tags.OnTagCountChanged += (tag, count) =>
            {
                Assert.IsTrue(tags.TryGetTagCount(tag, out int actual));
                Assert.AreEqual((int)count, actual);
                observed.Add(count);
                if (observed.Count == 1)
                {
                    Assert.IsEmpty(tags.RemoveTag(tag));
                    tags.ForceApplyTags(handle);
                }
            };

            Assert.IsTrue(tags.ForceRemoveTags(handle));
            CollectionAssert.AreEqual(new uint[] { 1, 2, 3, 2 }, observed);
            Assert.IsTrue(tags.TryGetTagCount(OwnedTag, out int remaining));
            Assert.AreEqual(2, remaining);
            Assert.AreEqual(1, tags.GetHandlesWithTag(OwnedTag).Count);
            Assert.IsTrue(tags.ForceRemoveTags(handle));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [Test]
        public void DestructionDuringRemovalClearsPendingAndRenewedTags()
        {
            TagHandler tags = CreateTrackedGameObject(
                    nameof(TagOwnershipSnapshotTests),
                    typeof(TagHandler)
                )
                .GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag);
            effect.effectTags.Add(OwnedTag);
            effect.effectTags.Add(OtherTag);
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(handle);
            int notifications = 0;
            tags.OnTagRemoved += tag =>
            {
                ++notifications;
                Assert.AreEqual(OwnedTag, tag);
                tags.ForceApplyTags(handle);
                Object.DestroyImmediate(tags); // UNH-SUPPRESS: exercise destruction during removal.
            };

            Assert.IsTrue(tags.ForceRemoveTags(handle));
            Assert.AreEqual(1, notifications);
            Assert.IsFalse(tags.ForceRemoveTags(handle));
            Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        [TestCase(true, true)]
        public void RemovalUsesAppliedTagsAfterAuthoringChanges(
            bool destroysAsset,
            bool removeByTag
        )
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            tags.ApplyTag(OtherTag);
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OwnedTag);
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(handle);
            if (destroysAsset)
            {
                Object.DestroyImmediate(effect); // UNH-SUPPRESS: destroyed asset is the input under test.
            }
            else
            {
                effect.effectTags.Clear();
                effect.effectTags.Add(OtherTag);
            }

            Assert.AreEqual(1, tags.GetHandlesWithTag(OwnedTag).Count);
            Assert.AreEqual(handle.id, tags.GetHandlesWithTag(OwnedTag)[0].id);
            List<EffectHandle> enumerated = new();
            foreach (EffectHandle matching in tags.EnumerateHandlesWithTag(OwnedTag))
            {
                enumerated.Add(matching);
            }
            Assert.AreEqual(1, enumerated.Count);
            Assert.AreEqual(handle.id, enumerated[0].id);
            Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
            if (removeByTag)
            {
                Assert.AreEqual(1, tags.RemoveTag(OwnedTag).Count);
            }
            else
            {
                Assert.IsTrue(tags.ForceRemoveTags(handle));
            }
            Assert.IsFalse(tags.HasTag(OwnedTag));
            Assert.IsTrue(tags.TryGetTagCount(OtherTag, out int count));
            Assert.AreEqual(1, count);
        }

        [TestCase(0, false, false)]
        [TestCase(0, true, false)]
        [TestCase(1, false, false)]
        [TestCase(1, true, false)]
        [TestCase(2, false, false)]
        [TestCase(2, true, false)]
        [TestCase(0, false, true)]
        [TestCase(0, true, true)]
        [TestCase(1, false, true)]
        [TestCase(1, true, true)]
        [TestCase(2, false, true)]
        [TestCase(2, true, true)]
        public void TagRemovalPreservesApplicationsCreatedDuringCallbacks(
            int replacementMode,
            bool matchesRemovedTag,
            bool throws
        )
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            for (int i = 0; i < 2; ++i)
            {
                AttributeEffect effect = CreateEffect(OwnedTag + i, authored =>
                    authored.effectTags.Add(OwnedTag)
                );
                tags.ForceApplyTags(EffectHandle.CreateInstance(effect));
            }
            string survivingTag = matchesRemovedTag ? OwnedTag : OtherTag;
            AttributeEffect replacement = CreateEffect(nameof(replacement), authored =>
                authored.effectTags.Add(survivingTag)
            );
            EffectHandle survivor = default;
            bool replaced = false;
            tags.OnTagCountChanged += (changed, count) =>
            {
                if (
                    replaced
                    || !string.Equals(changed, OwnedTag, System.StringComparison.Ordinal)
                    || count != 1u
                )
                {
                    return;
                }
                replaced = true;
                EffectHandle remaining = tags.GetHandlesWithTag(OwnedTag)[0];
                if (replacementMode != 2)
                {
                    Assert.IsTrue(tags.ForceRemoveTags(remaining));
                }
                if (replacementMode == 0)
                {
                    remaining.effect.effectTags.Clear();
                    remaining.effect.effectTags.Add(survivingTag);
                    survivor = remaining;
                }
                else
                {
                    survivor = EffectHandle.CreateInstance(replacement);
                }
                tags.ForceApplyTags(survivor);
                if (throws)
                {
                    throw new System.InvalidOperationException("Removal callback failed");
                }
            };

            if (throws)
            {
                Assert.Throws<System.InvalidOperationException>(() => tags.RemoveTag(OwnedTag));
            }
            else
            {
                Assert.AreEqual(2, tags.RemoveTag(OwnedTag).Count);
            }
            Assert.IsTrue(replaced);
            Assert.IsTrue(tags.TryGetTagCount(survivingTag, out int count));
            Assert.AreEqual(1, count);
            List<EffectHandle> owners = tags.GetHandlesWithTag(survivingTag);
            Assert.AreEqual(1, owners.Count);
            Assert.AreEqual(survivor.id, owners[0].id);
            Assert.AreEqual(matchesRemovedTag, tags.HasTag(OwnedTag));
            Assert.IsTrue(tags.ForceRemoveTags(survivor));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void UntrackedCleanupPreservesCallbackOwnedCounts(bool throws)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            tags.ApplyTag(OwnedTag);
            tags.ApplyTag(OwnedTag);
            AttributeEffect original = CreateEffect(nameof(original), authored =>
                authored.effectTags.Add(OwnedTag)
            );
            tags.ForceApplyTags(EffectHandle.CreateInstance(original));
            AttributeEffect replacement = CreateEffect(nameof(replacement), authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OwnedTag);
            });
            EffectHandle survivor = EffectHandle.CreateInstance(replacement);
            bool replaced = false;
            tags.OnTagCountChanged += (changed, count) =>
            {
                if (
                    !string.Equals(changed, OwnedTag, System.StringComparison.Ordinal)
                    || count != 2u
                )
                {
                    return;
                }
                if (!replaced)
                {
                    replaced = true;
                    tags.ForceApplyTags(survivor);
                }
                else if (throws)
                {
                    throw new System.InvalidOperationException(
                        "Untracked cleanup notification failed"
                    );
                }
            };
            if (throws)
            {
                Assert.Throws<System.InvalidOperationException>(() => tags.RemoveTag(OwnedTag));
            }
            else
            {
                Assert.AreEqual(1, tags.RemoveTag(OwnedTag).Count);
            }
            Assert.IsTrue(replaced);
            Assert.IsTrue(tags.TryGetTagCount(OwnedTag, out int count));
            Assert.AreEqual(2, count);
            Assert.AreEqual(1, tags.GetHandlesWithTag(OwnedTag).Count);
            Assert.AreEqual(survivor.id, tags.GetHandlesWithTag(OwnedTag)[0].id);
            Assert.IsTrue(tags.ForceRemoveTags(survivor));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReapplyingSameHandleDuringApplicationRetainsOnlyNewOwnership(bool throws)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add("Unapplied");
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            bool replaced = false;
            tags.OnTagAdded += added =>
            {
                if (replaced || !string.Equals(added, OwnedTag, System.StringComparison.Ordinal))
                {
                    return;
                }
                replaced = true;
                Assert.IsTrue(tags.ForceRemoveTags(handle));
                effect.effectTags.Clear();
                effect.effectTags.Add(OtherTag);
                tags.ForceApplyTags(handle);
                if (throws)
                {
                    throw new System.InvalidOperationException("Original application failed");
                }
            };
            if (throws)
            {
                Assert.Throws<System.InvalidOperationException>(() => tags.ForceApplyTags(handle));
            }
            else
            {
                tags.ForceApplyTags(handle);
            }
            Assert.IsFalse(tags.HasTag(OwnedTag));
            Assert.IsFalse(tags.HasTag("Unapplied"));
            Assert.IsTrue(tags.TryGetTagCount(OtherTag, out int count));
            Assert.AreEqual(1, count);
            Assert.IsTrue(tags.ForceRemoveTags(handle));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [Test]
        public void FailedApplicationUnwindsOriginalTagsAfterCallbackChangesAsset()
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            tags.ApplyTag(OtherTag);
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
                authored.effectTags.Add(OwnedTag)
            );
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.OnTagAdded += added =>
            {
                effect.effectTags.Clear();
                effect.effectTags.Add(OtherTag);
                throw new System.InvalidOperationException("Application failed");
            };
            Assert.Throws<System.InvalidOperationException>(() => tags.ForceApplyTags(handle));
            Assert.IsFalse(tags.HasTag(OwnedTag));
            Assert.IsTrue(tags.TryGetTagCount(OtherTag, out int count));
            Assert.AreEqual(1, count);
            Assert.IsFalse(tags.ForceRemoveTags(handle));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void DestructionDuringApplicationStopsRemainingNotifications(bool tracked)
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OtherTag);
            });
            int notifications = 0;
            tags.OnTagAdded += added =>
            {
                ++notifications;
                Object.DestroyImmediate(tags); // UNH-SUPPRESS: exercise destruction during a callback.
            };
            if (tracked)
            {
                tags.ForceApplyTags(EffectHandle.CreateInstance(effect));
            }
            else
            {
                tags.ForceApplyEffect(effect);
            }
            Assert.AreEqual(1, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
            tags.ApplyTag(InnerTag);
            Assert.AreEqual(1, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [UnityTest]
        public IEnumerator DirectApplicationReleasesTagsWhenTheTargetNeverAwakens()
        {
            TagHandler tags = CreateInactiveTags();
            TagHandler survivor = CreateInactiveTags();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
                authored.effectTags.Add(OwnedTag)
            );
            EffectHandle first = EffectHandle.CreateInstance(effect);
            EffectHandle second = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(first);
            tags.ForceApplyTags(second);
            survivor.ForceApplyTags(first);
            Assert.IsTrue(tags.ForceRemoveTags(first));
            Assert.IsTrue(tags.HasTag(OwnedTag));

            Object.Destroy(tags.gameObject); // UNH-SUPPRESS UNH001: confirm cleanup before teardown on an unawakened target
            yield return WaitUntilDestroyed(tags);
            for (int frame = 0; frame < 30 && tags.HasTag(OwnedTag); ++frame)
            {
                yield return null;
            }

            Assert.IsTrue(tags == null);
            Assert.IsFalse(tags.HasTag(OwnedTag));
            Assert.IsEmpty(tags.GetHandlesWithTag(OwnedTag));
            Assert.IsFalse(tags.ForceRemoveTags(second));
            Assert.IsTrue(survivor.HasTag(OwnedTag));
            survivor.gameObject.SetActive(true);
            Assert.IsTrue(survivor.ForceRemoveTags(first));
            Assert.IsFalse(survivor.HasTag(OwnedTag));
        }

        [TestCase(true, false, false, TestName = "InactiveTag.Tracked.Component")]
        [TestCase(true, false, true, TestName = "InactiveTag.Tracked.Target")]
        [TestCase(false, false, false, TestName = "InactiveTag.Loose.Component")]
        [TestCase(false, false, true, TestName = "InactiveTag.Loose.Target")]
        [TestCase(true, true, false, TestName = "InactiveTag.Count.Component")]
        [TestCase(true, true, true, TestName = "InactiveTag.Count.Target")]
        public void InactiveTagApplicationStopsWhenASubscriberDestroysItsOwner(
            bool tracked,
            bool increaseCount,
            bool destroyTarget
        )
        {
            TagHandler tags = CreateInactiveTags();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OtherTag);
            });
            if (increaseCount)
            {
                tags.ApplyTag(OwnedTag);
            }

            int notifications = 0;
            void OnChange(string tag)
            {
                if (++notifications == 1)
                {
                    Assert.AreEqual(OwnedTag, tag);
                    Object owner = destroyTarget ? (Object)tags.gameObject : tags;
                    Object.DestroyImmediate(owner); // UNH-SUPPRESS: exercise destruction before Awake.
                }
            }

            tags.OnTagAdded += OnChange;
            tags.OnTagCountChanged += (tag, count) => OnChange(tag);
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            if (tracked)
            {
                tags.ForceApplyTags(handle);
            }
            else
            {
                tags.ForceApplyEffect(effect);
            }

            Assert.AreEqual(1, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
            Assert.IsFalse(tags.ForceRemoveTags(handle));
            tags.ApplyTag(InnerTag);
            tags.ForceApplyTags(handle);
            tags.ForceApplyEffect(effect);
            Assert.AreEqual(1, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
        }

        [TestCase(false, false, TestName = "InactiveTag.Removal.Component")]
        [TestCase(true, false, TestName = "InactiveTag.Removal.Target")]
        [TestCase(false, true, TestName = "InactiveTag.Removal.FailingComponent")]
        [TestCase(true, true, TestName = "InactiveTag.Removal.FailingTarget")]
        public void InactiveTagRemovalReleasesDetachedOwnershipAfterDestruction(
            bool destroyTarget,
            bool fail
        )
        {
            TagHandler tags = CreateInactiveTags();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OtherTag);
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(handle);
            InvalidOperationException subscriberFailure = new("Removal interrupted");
            int notifications = 0;
            tags.OnTagRemoved += removed =>
            {
                if (++notifications == 1)
                {
                    Assert.AreEqual(OwnedTag, removed);
                    Object owner = destroyTarget ? (Object)tags.gameObject : tags;
                    Object.DestroyImmediate(owner); // UNH-SUPPRESS: destroy while the detached lease is in use.
                    if (fail)
                    {
                        throw subscriberFailure;
                    }
                }
            };
            if (fail)
            {
                Assert.AreSame(
                    subscriberFailure,
                    Assert.Throws<InvalidOperationException>(() => tags.ForceRemoveTags(handle))
                );
            }
            else
            {
                Assert.IsTrue(tags.ForceRemoveTags(handle));
            }

            Assert.AreEqual(1, notifications);
            Assert.IsEmpty(tags.GetActiveTags());
            Assert.IsFalse(tags.ForceRemoveTags(handle));
        }

        [Test]
        public void UntrackedApplicationSnapshotsTagsBeforeCallbacks()
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OtherTag);
            });
            tags.OnTagAdded += added => effect.effectTags.Clear();
            Assert.DoesNotThrow(() => tags.ForceApplyEffect(effect));
            Assert.IsTrue(tags.HasTag(OwnedTag));
            Assert.IsTrue(tags.HasTag(OtherTag));
        }

        [TestCase(" ", 2)]
        [TestCase("\t", 2)]
        [TestCase("\u2003", 2)]
        [TestCase(" padded ", 2)]
        [TestCase(OwnedTag, 10_000)]
        public void SnapshotPreservesLiteralAndDuplicateTagsOwnedByAnotherSource(
            string tag,
            int duplicates
        )
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            tags.ApplyTag(tag);
            AttributeEffect effect = CreateEffect(OwnedTag);
            for (int i = 0; i < duplicates; ++i)
            {
                effect.effectTags.Add(tag);
            }
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.ForceApplyTags(handle);
            Assert.IsTrue(tags.TryGetTagCount(tag, out int applied));
            Assert.AreEqual(duplicates + 1, applied);
            effect.effectTags.Clear();
            Assert.IsTrue(tags.ForceRemoveTags(handle));
            Assert.IsTrue(tags.TryGetTagCount(tag, out int remaining));
            Assert.AreEqual(1, remaining);
        }

        [Test]
        public void ApplicationCallbackCannotReplaceRemainingTagsOrExposeUnappliedOwnership()
        {
            GameObject entity = CreateTrackedGameObject(
                nameof(TagOwnershipSnapshotTests),
                typeof(TagHandler)
            );
            TagHandler tags = entity.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect(OwnedTag, authored =>
            {
                authored.effectTags.Add(OwnedTag);
                authored.effectTags.Add(OtherTag);
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            tags.OnTagAdded += added =>
            {
                if (!string.Equals(added, OwnedTag, System.StringComparison.Ordinal))
                {
                    return;
                }
                Assert.IsEmpty(tags.GetHandlesWithTag(OtherTag));
                foreach (EffectHandle matching in tags.EnumerateHandlesWithTag(OtherTag))
                {
                    Assert.Fail(
                        "An unapplied tag must have no contributing handle: " + matching.id
                    );
                }
                effect.effectTags.Clear();
            };
            Assert.DoesNotThrow(() => tags.ForceApplyTags(handle));
            Assert.IsTrue(tags.HasTag(OwnedTag));
            Assert.IsTrue(tags.HasTag(OtherTag));
            Assert.IsTrue(tags.ForceRemoveTags(handle));
            Assert.IsEmpty(tags.GetActiveTags());
        }

        private TagHandler CreateInactiveTags()
        {
            GameObject template = CreateTrackedGameObject(nameof(TagOwnershipSnapshotTests));
            template.SetActive(false);
            GameObject target = Track(Object.Instantiate(template));
            Assert.IsFalse(target.activeInHierarchy);
            return target.AddComponent<TagHandler>();
        }
    }
}
