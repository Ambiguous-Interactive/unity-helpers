// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Helper
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Tests.Core;

    [TestFixture]
    [Category("Fast")]
    public sealed class GameObjectTagFilterTests : CommonTestBase
    {
        private static string FindMissingTag()
        {
            const string prefix = nameof(GameObjectTagFilterTests) + "Removed";
            string candidate = prefix;
            int suffix = 0;
            while (IsRegistered(candidate))
            {
                ++suffix;
                candidate = prefix + suffix.ToString(CultureInfo.InvariantCulture);
            }
            return candidate;
        }

        private static bool IsRegistered(string name)
        {
            // Unity throws for an undefined name. A null result means no active object uses it.
            try
            {
                _ = GameObject.FindWithTag(name);
                return true;
            }
            catch (UnityException)
            {
                return false;
            }
        }

        [TestCase("Player", true, TestName = "Tag.FirstMatch")]
        [TestCase("MainCamera", true, TestName = "Tag.LastMatch")]
        [TestCase("Respawn", true, TestName = "Tag.Duplicate")]
        [TestCase("Untagged", false, TestName = "Tag.NoMatch")]
        public void MatchesTheOwnerOnBothEntryPoints(string tag, bool expected)
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            target.tag = tag;
            BoxCollider2D contact = target.AddComponent<BoxCollider2D>();
            List<string> names = new() { "Player", "Respawn", "Respawn", "MainCamera" };
            GameObjectTagFilter filter = new(names);

            Assert.That(filter.InvalidTagCount, Is.Zero);
            Assert.AreEqual(expected, filter.Matches(target));
            Assert.AreEqual(expected, filter.Matches(contact));
            CollectionAssert.AreEqual(
                new[] { "Player", "Respawn", "Respawn", "MainCamera" },
                names
            );
        }

        [Test]
        public void SkipsInvalidNamesWithoutMatchingTheDefaultTagOrDroppingLaterNames()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            string removed = FindMissingTag();
            string[] names =
            {
                null,
                string.Empty,
                removed,
                "Untagged\0suffix",
                "\uD800",
                "\uDC00",
                "Player",
                removed,
            };
            GameObjectTagFilter filter = new(names);

            Assert.AreEqual(7, filter.InvalidTagCount);
            Assert.IsFalse(filter.Matches(target));
            Assert.IsFalse(filter.Matches(target.transform));
            target.tag = "Player";
            Assert.IsTrue(filter.Matches(target));
            Assert.IsTrue(filter.Matches(target.transform));
        }

        [Test]
        public void MissingEmptyAndInvalidListsMatchNothing()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            GameObjectTagFilter missing = new(null);
            GameObjectTagFilter empty = new(Array.Empty<string>());
            GameObjectTagFilter invalid = new(new[] { FindMissingTag(), null, string.Empty });
            Assert.That(missing.InvalidTagCount, Is.Zero);
            Assert.That(empty.InvalidTagCount, Is.Zero);
            Assert.AreEqual(3, invalid.InvalidTagCount);
            foreach (GameObjectTagFilter filter in new[] { missing, empty, invalid })
            {
                Assert.IsFalse(filter.Matches(target));
                Assert.IsFalse(filter.Matches(target.transform));
            }
        }

        [Test]
        public void KeepsTheOriginalNamesAndObservesLiveTagChanges()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            Collider2D contact = target.AddComponent<BoxCollider2D>();
            List<string> names = new() { "Player" };
            GameObjectTagFilter original = new(names.AsReadOnly());
            names[0] = "Untagged";
            GameObjectTagFilter revised = new(names);
            names.Clear();

            Assert.IsTrue(revised.Matches(contact));
            Assert.IsFalse(original.Matches(contact));
            target.tag = "Player";
            Assert.IsTrue(original.Matches(target));
            Assert.IsFalse(revised.Matches(target));
            target.tag = "Untagged";
            Assert.IsFalse(original.Matches(contact));
            Assert.IsTrue(revised.Matches(contact));
        }

        [Test]
        public void ChecksTheCurrentOwnerAcrossDisableAndComponentRemoval()
        {
            GameObject parent = Track(new GameObject(nameof(parent)));
            parent.tag = "Player";
            GameObject child = Track(new GameObject(nameof(child)));
            child.transform.SetParent(parent.transform);
            Collider2D contact = child.AddComponent<BoxCollider2D>();
            GameObjectTagFilter filter = new(new[] { "Player" });

            Assert.IsFalse(filter.Matches(contact));
            parent.SetActive(false);
            child.tag = "Player";
            Assert.IsTrue(filter.Matches(contact));
            parent.SetActive(true);
            Assert.IsTrue(filter.Matches(contact));
            UnityEngine.Object.DestroyImmediate(contact); // UNH-SUPPRESS: A removed collider can leave its owner alive.
            Assert.IsTrue(contact == null);
            Assert.IsFalse(filter.Matches(contact));
            Assert.IsTrue(filter.Matches(child));
        }

        [Test]
        public void MissingAndDestroyedTargetsDoNotMatch()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            Component contact = target.AddComponent<BoxCollider2D>();
            GameObjectTagFilter filter = new(new[] { "Untagged" });
            Assert.IsFalse(filter.Matches((GameObject)null));
            Assert.IsFalse(filter.Matches((Component)null));
            Assert.IsTrue(filter.Matches(contact));
            DestroyTrackedObjects();
            Assert.IsTrue(target == null);
            Assert.IsTrue(contact == null);
            Assert.IsFalse(filter.Matches(contact));
            Assert.IsFalse(filter.Matches(target));
            GameObject replacement = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            Assert.IsTrue(filter.Matches(replacement));
        }

        [Test]
        public void RetainsTheLastNameAfterALongInvalidPrefix()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            string[] names = new string[10001];
            names[names.Length - 1] = "Untagged";
            GameObjectTagFilter filter = new(names);
            Assert.AreEqual(names.Length - 1, filter.InvalidTagCount);
            Assert.IsTrue(filter.Matches(target));
        }

        [Test]
        public void MatchesWhitespaceOnlyTagExactlyWhenRegistered()
        {
            const string name = "   ";
            bool registered = IsRegistered(name);

            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            GameObjectTagFilter filter = new(new[] { name });
            if (registered)
            {
                target.tag = name;
                Assert.AreEqual(name, target.tag);
            }

            Assert.AreEqual(registered ? 0 : 1, filter.InvalidTagCount);
            Assert.AreEqual(registered, filter.Matches(target));
            Assert.AreEqual(registered, filter.Matches(target.transform));
        }

        [Test]
        public void DoesNotTrimOrFoldNames()
        {
            GameObject target = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            target.tag = "Player";
            string[] names = { " Player", "Player ", "player", "   " };
            GameObjectTagFilter filter = new(names);
            Assert.IsFalse(filter.Matches(target));
            Assert.IsFalse(filter.Matches(target.transform));
        }

#if UNITY_5_3_OR_NEWER
        [Test]
        public void RepeatedChecksUseNoManagedAllocationsAfterSetup()
        {
            const int iterations = 64;
            const int capacity = 2048;
            object[] retained = new object[iterations];
            object existing = new();
            int cursor = 0;
            Action allocate = () => retained[cursor++ % iterations] = new object();
            Action reuse = () => retained[cursor++ % iterations] = existing;
            long control = ProfilerAllocationCounter.Measure(allocate, iterations, capacity);
            if (control == 0)
            {
                Assert.Ignore("The recorder did not observe new objects.");
            }
            Assert.AreEqual(iterations, control);
            Assert.AreNotSame(retained[0], retained[1]);
            Assert.That(ProfilerAllocationCounter.Measure(reuse, iterations, capacity), Is.Zero);
            Assert.AreSame(existing, retained[0]);

            GameObject hit = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            GameObject miss = Track(new GameObject(nameof(GameObjectTagFilterTests)));
            hit.tag = "Player";
            Collider2D contact = hit.AddComponent<BoxCollider2D>();
            GameObjectTagFilter filter = new(new[] { FindMissingTag(), "Respawn", "Player" });
            const int warmup = 8;
            int accepted = 0;
            Action check = () =>
            {
                bool matchesContact = filter.Matches(contact);
                bool matchesOther = filter.Matches(miss);
                if (matchesContact && !matchesOther)
                {
                    ++accepted;
                }
            };
            long measured = ProfilerAllocationCounter.Measure(check, iterations, capacity, warmup);
            Assert.AreEqual(
                warmup + iterations * ProfilerAllocationCounter.MinimumSampleCount,
                accepted
            );
            Assert.That(measured, Is.Zero);
        }
#endif
    }
}
