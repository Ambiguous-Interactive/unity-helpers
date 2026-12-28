// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags
{
    using System.Collections;
    using System.Collections.Generic;
    using NUnit.Framework;
    using UnityEngine;
    using UnityEngine.TestTools;
    using WallstopStudios.UnityHelpers.Tags;
    using WallstopStudios.UnityHelpers.Tests.Tags.Helpers;

    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    public sealed class TagHandlerTests : TagsTestBase
    {
        private const string StunnedTag = "Stunned";
        private const string MarkedTag = "Marked";
        private const string RootedTag = "Rooted";

        [SetUp]
        public void SetUp()
        {
            ResetEffectHandleId();
        }

        [TestCase(null, TestName = "InvalidTag.Null.IsRejected")]
        [TestCase("", TestName = "InvalidTag.Empty.IsRejected")]
        public void InvalidTagsDoNotChangeState(string tag)
        {
            GameObject entity = CreateTrackedGameObject("BlankTag", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();
            int events = 0;
            handler.OnTagAdded += _ => ++events;
            handler.ApplyTag(tag);
            Assert.That(handler.GetActiveTags(), Is.Empty);
            Assert.That(handler.HasTag(tag), Is.False);
            Assert.That(handler.TryGetTagCount(tag, out int count), Is.False);
            Assert.That(count, Is.EqualTo(0));
            Assert.That(events, Is.EqualTo(0));
        }

        [TestCase(null, TestName = "InvalidTrackedTag.Null.IsRejected")]
        [TestCase("", TestName = "InvalidTrackedTag.Empty.IsRejected")]
        public void InvalidTrackedTagsDoNotHideValidTags(string tag)
        {
            GameObject entity = CreateTrackedGameObject("TrackedBlankTag", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();
            AttributeEffect effect = CreateEffect("BlankAndValidTags", item =>
            {
                item.effectTags.Add(tag);
                item.effectTags.Add(MarkedTag);
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);
            int events = 0;
            handler.OnTagAdded += _ => ++events;
            handler.ForceApplyTags(handle);
            Assert.That(handler.GetActiveTags(), Is.EqualTo(new[] { MarkedTag }));
            Assert.That(handler.HasTag(tag), Is.False);
            Assert.That(handler.TryGetTagCount(tag, out int count), Is.False);
            Assert.That(count, Is.EqualTo(0));
            Assert.That(events, Is.EqualTo(1));
            Assert.That(handler.ForceRemoveTags(handle), Is.True);
            Assert.That(handler.GetActiveTags(), Is.Empty);
        }

        [UnityTest]
        public IEnumerator ApplyAndRemoveTagRaisesEvents()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            List<string> added = new();
            List<(string tag, uint count)> changed = new();
            List<string> removed = new();

            handler.OnTagAdded += tag => added.Add(tag);
            handler.OnTagCountChanged += (tag, count) => changed.Add((tag, count));
            handler.OnTagRemoved += tag => removed.Add(tag);

            handler.ApplyTag("Buff");
            handler.ApplyTag("Buff");
            handler.ApplyTag("Buff");
            handler.RemoveTag("Buff");

            Assert.AreEqual(new[] { "Buff" }, added);
            Assert.AreEqual(2, changed.Count);
            Assert.AreEqual(("Buff", 2U), changed[0]);
            Assert.AreEqual(("Buff", 3U), changed[1]);
            Assert.AreEqual(new[] { "Buff" }, removed);
            yield return null;
        }

        [UnityTest]
        public IEnumerator RemoveTagAllInstancesClearsWithEvents()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            int removedCount = 0;
            handler.OnTagRemoved += _ => ++removedCount;

            handler.ApplyTag("Buff");
            handler.RemoveTag("Buff");

            Assert.IsFalse(handler.HasTag("Buff"));
            Assert.AreEqual(1, removedCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ForceApplyTagsIgnoresDuplicateHandles()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.effectTags.Add("Buff");
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            int addedCount = 0;
            handler.OnTagAdded += _ => ++addedCount;
            handler.ForceApplyTags(handle);
            handler.ForceApplyTags(handle);

            Assert.AreEqual(1, addedCount);
            yield return null;
        }

        [UnityTest]
        public IEnumerator ForceRemoveTagsReturnsExpectedResult()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.effectTags.Add("Buff");
            });
            EffectHandle handle = EffectHandle.CreateInstance(effect);

            handler.ForceApplyTags(handle);
            Assert.IsTrue(handler.ForceRemoveTags(handle));
            Assert.IsFalse(handler.ForceRemoveTags(handle));
            yield return null;
        }

        [UnityTest]
        public IEnumerator HasAllTagsAndHasNoneTagSupport()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            handler.ApplyTag("Buff");
            handler.ApplyTag("Shield");

            Assert.IsTrue(handler.HasAllTags(new[] { "Buff" }));
            List<string> required = new() { "Buff", "Shield" };
            Assert.IsTrue(handler.HasAllTags(required));
            Assert.IsFalse(handler.HasAllTags(new[] { "Buff", "Missing" }));

            List<string> none = new() { "Missing", "Other" };
            Assert.IsTrue(handler.HasNoneOfTags(none));
            none[1] = "Buff";
            Assert.IsFalse(handler.HasNoneOfTags(none));
            yield return null;
        }

        [UnityTest]
        public IEnumerator TryGetTagCountAndActiveTagsPopulateBuffer()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            handler.ApplyTag("Buff");
            handler.ApplyTag("Buff");
            handler.ApplyTag("Shield");

            Assert.IsTrue(handler.TryGetTagCount("Buff", out int buffCount));
            Assert.AreEqual(2, buffCount);
            Assert.IsFalse(handler.TryGetTagCount("Missing", out int missingCount));
            Assert.AreEqual(0, missingCount);

            List<string> active = new();
            handler.GetActiveTags(active);
            CollectionAssert.AreEquivalent(new[] { "Buff", "Shield" }, active);
            yield return null;
        }

        [UnityTest]
        public IEnumerator GetHandlesWithTagTracksHandleLifecycle()
        {
            GameObject entity = CreateTrackedGameObject("Entity", typeof(TestAttributesComponent));
            TagHandler handler = entity.GetComponent<TagHandler>();
            EffectHandler effectHandler = entity.GetComponent<EffectHandler>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.effectTags.Add("Buff");
            });
            EffectHandle handle = effectHandler.ApplyEffect(effect).Value;

            List<EffectHandle> handles = new();
            Assert.AreNotEqual(0, handler.GetHandlesWithTag("Buff", handles).Count);
            Assert.AreEqual(1, handles.Count);
            Assert.IsTrue(handle.Equals(handles[0]));

            handles.Clear();
            handler.RemoveTag("Buff");
            Assert.AreEqual(0, handler.GetHandlesWithTag("Buff", handles).Count);

            handles.Clear();
            effectHandler.RemoveEffect(handle);
            Assert.AreEqual(0, handler.GetHandlesWithTag("Buff", handles).Count);
            yield return null;
        }

        [Test]
        public void GetHandlesWithTagClearsBufferForInvalidTag()
        {
            GameObject entity = CreateTrackedGameObject("Tagged", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();
            List<EffectHandle> handles = new() { default };

            Assert.AreSame(handles, handler.GetHandlesWithTag(null, handles));
            CollectionAssert.IsEmpty(handles);

            handles.Add(default);
            Assert.AreSame(handles, handler.GetHandlesWithTag(string.Empty, handles));
            CollectionAssert.IsEmpty(handles);
        }

        [UnityTest]
        public IEnumerator GetActiveTagsReturnsNewBufferWhenNeeded()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            handler.ApplyTag("Buff");
            handler.ApplyTag("Shield");

            List<string> firstCall = handler.GetActiveTags();
            Assert.IsTrue(firstCall != null, "GetActiveTags should return non-null list");
            CollectionAssert.AreEquivalent(new[] { "Buff", "Shield" }, firstCall);

            List<string> reusable = new() { "Sentinel" };
            List<string> secondCall = handler.GetActiveTags(reusable);
            Assert.AreSame(reusable, secondCall);
            CollectionAssert.AreEquivalent(new[] { "Buff", "Shield" }, secondCall);
            Assert.IsFalse(secondCall.Contains("Sentinel"));
            yield return null;
        }

        [UnityTest]
        public IEnumerator RemoveTagReturnsContributingHandles()
        {
            GameObject entity = CreateTrackedGameObject("Entity", typeof(TestAttributesComponent));
            yield return null;
            TagHandler handler = entity.GetComponent<TagHandler>();
            EffectHandler effectHandler = entity.GetComponent<EffectHandler>();

            AttributeEffect effect = CreateEffect("Buff", e =>
            {
                e.effectTags.Add("Buff");
            });
            EffectHandle handle = effectHandler.ApplyEffect(effect).Value;

            List<EffectHandle> removed = handler.RemoveTag("Buff");
            Assert.AreEqual(1, removed.Count);
            Assert.IsTrue(handle.Equals(removed[0]));
            Assert.IsFalse(handler.HasTag("Buff"));
            Assert.AreEqual(0, handler.GetHandlesWithTag("Buff").Count);

            List<EffectHandle> empty = handler.RemoveTag("Missing");
            Assert.IsTrue(
                empty != null,
                "RemoveTag should return non-null list even for missing tag"
            );
            Assert.AreEqual(0, empty.Count);
            yield return null;
        }

        /// <summary>
        /// The documented usage hands RemoveTag a cached buffer, so an OnTagRemoved subscriber
        /// that dispels a second condition re-enters with the very list the outer call is walking.
        /// </summary>
        [TestCase(true, true, true, null, false, TestName = "RemoveTag.Mixed.Shared")]
        [TestCase(true, false, true, null, false, TestName = "RemoveTag.Loose.Shared")]
        [TestCase(false, true, true, null, false, TestName = "RemoveTag.Tracked.Shared")]
        [TestCase(true, true, false, null, false, TestName = "RemoveTag.Mixed.Independent")]
        [TestCase(true, false, false, null, false, TestName = "RemoveTag.Loose.Independent")]
        [TestCase(true, true, true, StunnedTag, false, TestName = "RemoveTag.Mixed.OuterFailure")]
        [TestCase(true, false, true, RootedTag, false, TestName = "RemoveTag.Loose.NestedFailure")]
        [TestCase(true, true, true, null, true, TestName = "RemoveTag.Mixed.InactiveDestruction")]
        public void RemovalRestoresTheOuterResultAfterTheFinalNotification(
            bool loose,
            bool tracked,
            bool shared,
            string throwingTag,
            bool destroy
        )
        {
            GameObject owner = CreateTrackedGameObject("Tags");
            if (destroy)
            {
                owner.SetActive(false);
                owner = Track(Object.Instantiate(owner));
            }
            TagHandler handler = owner.AddComponent<TagHandler>();
            AttributeEffect stun = CreateEffect("Stun", e => e.effectTags.Add(StunnedTag));
            AttributeEffect root = CreateEffect("Root", e => e.effectTags.Add(RootedTag));
            EffectHandle first = EffectHandle.CreateInstance(stun);
            EffectHandle second = EffectHandle.CreateInstance(root);
            if (loose)
            {
                handler.ApplyTag(StunnedTag);
            }
            if (tracked)
            {
                handler.ForceApplyTags(first);
            }
            handler.ForceApplyTags(second);
            Assert.IsTrue(handler.TryGetTagCount(StunnedTag, out int initial));
            Assert.AreEqual(loose && tracked ? 2 : 1, initial);

            List<EffectHandle> outer = new() { second };
            List<EffectHandle> nested = shared ? outer : new List<EffectHandle>();
            List<string> order = new();
            System.InvalidOperationException failure = new("Interrupted dispel");
            bool nestedResult = false;
            void OnRemoved(string key)
            {
                order.Add(key);
                if (string.Equals(key, StunnedTag, System.StringComparison.Ordinal))
                {
                    try
                    {
                        Assert.AreSame(nested, handler.RemoveTag(RootedTag, nested));
                    }
                    finally
                    {
                        nestedResult = nested.Count == 1 && nested[0].Equals(second);
                    }
                }
                else if (destroy)
                {
                    Object.DestroyImmediate(owner); // UNH-SUPPRESS UNH001: retire the owner before the outer callback returns
                }
                if (string.Equals(key, throwingTag, System.StringComparison.Ordinal))
                {
                    throw failure;
                }
            }

            handler.OnTagRemoved += OnRemoved;
            try
            {
                if (throwingTag == null)
                {
                    Assert.AreSame(outer, handler.RemoveTag(StunnedTag, outer));
                }
                else
                {
                    Assert.AreSame(
                        failure,
                        Assert.Throws<System.InvalidOperationException>(() =>
                            handler.RemoveTag(StunnedTag, outer)
                        )
                    );
                }
            }
            finally
            {
                handler.OnTagRemoved -= OnRemoved;
            }

            Assert.IsTrue(nestedResult);
            CollectionAssert.AreEqual(new[] { StunnedTag, RootedTag }, order);
            if (destroy)
            {
                Assert.IsTrue(handler == null);
            }
            Assert.IsFalse(handler.HasTag(StunnedTag));
            Assert.IsFalse(handler.HasTag(RootedTag));
            Assert.IsEmpty(handler.GetHandlesWithTag(StunnedTag));
            Assert.IsEmpty(handler.GetHandlesWithTag(RootedTag));
            Assert.IsFalse(handler.ForceRemoveTags(first));
            Assert.IsFalse(handler.ForceRemoveTags(second));
            CollectionAssert.AreEqual(
                tracked ? new[] { first } : System.Array.Empty<EffectHandle>(),
                outer
            );
        }

        [Test]
        public void RemovalPreservesTheFirstFailureAndRestoresItsBufferAfterASecondFailure()
        {
            TagHandler handler = CreateTrackedGameObject("Tags", typeof(TagHandler))
                .GetComponent<TagHandler>();
            AttributeEffect stun = CreateEffect("Stun", e => e.effectTags.Add(StunnedTag));
            AttributeEffect root = CreateEffect("Root", e => e.effectTags.Add(RootedTag));
            EffectHandle first = EffectHandle.CreateInstance(stun);
            EffectHandle second = EffectHandle.CreateInstance(root);
            handler.ApplyTag(StunnedTag);
            handler.ForceApplyTags(first);
            handler.ForceApplyTags(second);
            List<EffectHandle> buffer = new();
            System.InvalidOperationException failure = new("Failed on the tracked tag");
            void FailOnCount(string tag, uint count)
            {
                throw failure;
            }
            void FailAfterNestedRemoval(string tag)
            {
                if (string.Equals(tag, StunnedTag, System.StringComparison.Ordinal))
                {
                    handler.RemoveTag(RootedTag, buffer);
                    throw new System.ArgumentException("Failed on the last removal");
                }
            }

            handler.OnTagCountChanged += FailOnCount;
            handler.OnTagRemoved += FailAfterNestedRemoval;
            try
            {
                ExpectWallstopLog(
                    LogType.Error,
                    new System.Text.RegularExpressions.Regex(
                        "Effect teardown raised a second exception"
                    )
                );
                Assert.AreSame(
                    failure,
                    Assert.Throws<System.InvalidOperationException>(() =>
                        handler.RemoveTag(StunnedTag, buffer)
                    )
                );
            }
            finally
            {
                handler.OnTagRemoved -= FailAfterNestedRemoval;
                handler.OnTagCountChanged -= FailOnCount;
            }
            Assert.IsEmpty(handler.GetActiveTags());
            CollectionAssert.AreEqual(new[] { first }, buffer);
        }

        [UnityTest]
        public IEnumerator RemoveTagSurvivesAReentrantCallSharingTheBuffer()
        {
            GameObject entity = CreateTrackedGameObject("Tags", typeof(TagHandler));
            TagHandler handler = entity.GetComponent<TagHandler>();

            AttributeEffect stunAndMark = CreateEffect("StunAndMark", e =>
            {
                e.effectTags.Add(StunnedTag);
                e.effectTags.Add(MarkedTag);
            });
            AttributeEffect stun = CreateEffect("Stun", e =>
            {
                e.effectTags.Add(StunnedTag);
            });
            AttributeEffect root = CreateEffect("Root", e =>
            {
                e.effectTags.Add(RootedTag);
            });

            EffectHandle stunAndMarkHandle = EffectHandle.CreateInstance(stunAndMark);
            EffectHandle stunHandle = EffectHandle.CreateInstance(stun);
            handler.ForceApplyTags(stunAndMarkHandle);
            handler.ForceApplyTags(stunHandle);
            handler.ForceApplyTags(EffectHandle.CreateInstance(root));

            List<EffectHandle> shared = new();
            int reentryCount = 0;
            handler.OnTagRemoved += removedTag =>
            {
                if (!string.Equals(removedTag, MarkedTag, System.StringComparison.Ordinal))
                {
                    return;
                }

                ++reentryCount;
                _ = handler.RemoveTag(RootedTag, shared);
            };

            List<EffectHandle> dispelled = handler.RemoveTag(StunnedTag, shared);

            Assert.AreEqual(1, reentryCount);
            Assert.IsFalse(handler.HasTag(StunnedTag));
            Assert.IsFalse(handler.HasTag(MarkedTag));
            Assert.IsFalse(handler.HasTag(RootedTag));
            Assert.AreSame(shared, dispelled);
            CollectionAssert.AreEqual(new[] { stunAndMarkHandle, stunHandle }, dispelled);
            yield return null;
        }
    }
}
