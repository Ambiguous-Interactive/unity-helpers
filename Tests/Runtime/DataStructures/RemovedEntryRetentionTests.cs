// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>A serializable collection must not keep the entries that were removed from it.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SkipUnderIL2CPP]
    public sealed class RemovedEntryRetentionTests
    {
        private const int AddedCount = 900;
        private const int KeptInterval = 20;

        // The conservative collector can see an old reference on the stack.
        private const int StrayReferences = 8;

        private static readonly SavedCollectionKind[] Kinds =
        {
            SavedCollectionKind.HashSet,
            SavedCollectionKind.SortedSet,
            SavedCollectionKind.Dictionary,
            SavedCollectionKind.SortedDictionary,
        };

        private static readonly RemovalOrder[] Orders =
        {
            RemovalOrder.NewestFirst,
            RemovalOrder.OldestFirst,
            RemovalOrder.Scattered,
            RemovalOrder.Together,
        };

        private static IEnumerable<TestCaseData> Removals()
        {
            foreach (SavedCollectionKind kind in Kinds)
            {
                foreach (RemovalOrder order in Orders)
                {
                    if (order == RemovalOrder.Together && !IsSet(kind))
                    {
                        continue;
                    }

                    yield return new TestCaseData(kind, order, -1).SetName(
                        $"{{m}}.{kind}.{order}.NeverSaved"
                    );
                    yield return new TestCaseData(kind, order, 0).SetName(
                        $"{{m}}.{kind}.{order}.SavedEmpty"
                    );
                    yield return new TestCaseData(kind, order, 500).SetName(
                        $"{{m}}.{kind}.{order}.SavedFull"
                    );
                }
            }
        }

        private static bool IsSet(SavedCollectionKind kind)
        {
            return kind == SavedCollectionKind.HashSet || kind == SavedCollectionKind.SortedSet;
        }

        private static object Create(SavedCollectionKind kind, int savedCount)
        {
            object collection = kind switch
            {
                SavedCollectionKind.HashSet => new SerializableHashSet<Entry>(),
                SavedCollectionKind.SortedSet => new SerializableSortedSet<Entry>(),
                SavedCollectionKind.Dictionary => new SerializableDictionary<Entry, int>(),
                _ => new SerializableSortedDictionary<Entry, int>(),
            };
            for (int id = 0; id < savedCount; ++id)
            {
                Add(collection, new Entry(id));
            }

            if (0 <= savedCount)
            {
                ((ISerializationCallbackReceiver)collection).OnBeforeSerialize();
            }

            return collection;
        }

        private static void Add(object collection, Entry entry)
        {
            if (collection is ISet<Entry> set)
            {
                Assert.IsTrue(set.Add(entry));
                return;
            }

            ((IDictionary<Entry, int>)collection).Add(entry, entry.Id);
        }

        private static void Remove(object collection, Entry entry)
        {
            bool removed = collection is ISet<Entry> set
                ? set.Remove(entry)
                : ((IDictionary<Entry, int>)collection).Remove(entry);
            Assert.IsTrue(removed);
        }

        private static List<int> SavedIds(object collection)
        {
            ((ISerializationCallbackReceiver)collection).OnBeforeSerialize();
            Entry[] entries = collection switch
            {
                SerializableHashSet<Entry> set => set.SerializedItems,
                SerializableSortedSet<Entry> set => set.SerializedItems,
                SerializableDictionary<Entry, int> dictionary => dictionary.SerializedKeys,
                _ => ((SerializableSortedDictionary<Entry, int>)collection).SerializedKeys,
            };
            List<int> ids = new();
            foreach (Entry entry in entries)
            {
                ids.Add(entry.Id);
            }

            return ids;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<WeakReference> AddAndRemove(
            object collection,
            RemovalOrder order,
            int keptInterval,
            List<int> keptIds
        )
        {
            List<Entry> entries = new();
            for (int index = 0; index < AddedCount; ++index)
            {
                // Descending ids, so that the order of addition differs from the sorted order.
                Entry entry = new(10_000 - index);
                Add(collection, entry);
                if (0 < keptInterval && index % keptInterval == 0)
                {
                    keptIds.Add(entry.Id);
                }
                else
                {
                    entries.Add(entry);
                }
            }

            List<WeakReference> removed = new();
            int removedCount = entries.Count;
            for (int index = 0; index < removedCount; ++index)
            {
                int position = order switch
                {
                    RemovalOrder.NewestFirst => removedCount - 1 - index,
                    RemovalOrder.Scattered => index * 7 % removedCount,
                    _ => index,
                };
                Entry entry = entries[position];
                removed.Add(new WeakReference(entry));
                if (order != RemovalOrder.Together)
                {
                    Remove(collection, new Entry(entry.Id));
                }
            }

            if (order == RemovalOrder.Together)
            {
                HashSet<int> removedIds = new();
                foreach (Entry entry in entries)
                {
                    removedIds.Add(entry.Id);
                }

                int count = collection switch
                {
                    SerializableHashSet<Entry> set => set.RemoveWhere(entry =>
                        removedIds.Contains(entry.Id)
                    ),
                    SerializableSortedSet<Entry> set => set.RemoveWhere(entry =>
                        removedIds.Contains(entry.Id)
                    ),
                    _ => 0,
                };
                Assert.AreEqual(removedCount, count);
            }

            entries.Clear();
            return removed;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<WeakReference> AddUnsaved(object collection)
        {
            List<WeakReference> added = new();
            for (int index = 0; index < 100; ++index)
            {
                Entry entry = new(1000 + index);
                Add(collection, entry);
                added.Add(new WeakReference(entry));
            }

            return added;
        }

        private static int CountAlive(List<WeakReference> references)
        {
            for (int pass = 0; pass < 3; ++pass)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            int alive = 0;
            foreach (WeakReference reference in references)
            {
                if (reference.IsAlive)
                {
                    ++alive;
                }
            }

            return alive;
        }

        [TestCaseSource(nameof(Removals))]
        public void RemovedAdditionsAreNotKeptAlive(
            SavedCollectionKind kind,
            RemovalOrder order,
            int savedCount
        )
        {
            object collection = Create(kind, savedCount);
            List<WeakReference> removed = AddAndRemove(
                collection,
                order,
                keptInterval: 0,
                new List<int>()
            );

            Assert.LessOrEqual(CountAlive(removed), StrayReferences);
            GC.KeepAlive(collection);
        }

        [TestCaseSource(nameof(Removals))]
        public void RemovedAdditionsLeaveTheOthersInOrder(
            SavedCollectionKind kind,
            RemovalOrder order,
            int savedCount
        )
        {
            object collection = Create(kind, savedCount);
            List<int> expected = new();
            for (int id = 0; id < savedCount; ++id)
            {
                expected.Add(id);
            }

            List<WeakReference> removed = AddAndRemove(collection, order, KeptInterval, expected);

            Assert.LessOrEqual(CountAlive(removed), StrayReferences);
            List<int> saved = SavedIds(collection);
            if (savedCount < 0 || kind == SavedCollectionKind.SortedDictionary)
            {
                CollectionAssert.AreEquivalent(expected, saved);
                return;
            }

            CollectionAssert.AreEqual(expected, saved);
        }

        [TestCase(SavedCollectionKind.HashSet)]
        [TestCase(SavedCollectionKind.SortedSet)]
        [TestCase(SavedCollectionKind.Dictionary)]
        [TestCase(SavedCollectionKind.SortedDictionary)]
        public void LoadingAgainReleasesUnsavedAdditions(SavedCollectionKind kind)
        {
            object collection = Create(kind, savedCount: 3);
            List<WeakReference> added = AddUnsaved(collection);

            ((ISerializationCallbackReceiver)collection).OnAfterDeserialize();

            Assert.LessOrEqual(CountAlive(added), StrayReferences);
            CollectionAssert.AreEqual(new[] { 0, 1, 2 }, SavedIds(collection));
        }

        [TestCase(SavedCollectionKind.HashSet)]
        [TestCase(SavedCollectionKind.Dictionary)]
        public void ReplacingTheOldestAdditionsDoesNotAllocateForEachEntry(SavedCollectionKind kind)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            SerializableHashSet<int> set = new() { -1 };
            SerializableDictionary<int, int> dictionary = new() { { -1, 0 } };
            set.OnBeforeSerialize();
            dictionary.OnBeforeSerialize();
            Action replace =
                kind == SavedCollectionKind.HashSet ? ReplaceInSet : ReplaceInDictionary;
            replace();

            // One lease of a pooled dictionary costs a few bytes; 200 entries must add nothing.
            Assert.Less(ThreadAllocationCounter.MinimumAllocatedBytes(replace), 200);

            void ReplaceInSet()
            {
                for (int id = 0; id < 200; ++id)
                {
                    set.Add(id);
                }

                for (int id = 0; id < 200; ++id)
                {
                    set.Remove(id);
                }
            }

            void ReplaceInDictionary()
            {
                for (int id = 0; id < 200; ++id)
                {
                    dictionary.Add(id, id);
                }

                for (int id = 0; id < 200; ++id)
                {
                    dictionary.Remove(id);
                }
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ANullMemberKeepsItsPlaceAmongManyAdditions(bool sorted)
        {
            SerializableHashSet<string> hashSet = new();
            SerializableSortedSet<string> sortedSet = new();
            ISet<string> set = sorted ? sortedSet : hashSet;
            ISerializationCallbackReceiver receiver = sorted ? sortedSet : hashSet;
            receiver.OnBeforeSerialize();
            for (int index = 0; index < 100; ++index)
            {
                set.Add(index.ToString());
            }

            set.Add(null);
            for (int index = 100; index < 200; ++index)
            {
                set.Add(index.ToString());
            }

            for (int index = 0; index < 99; ++index)
            {
                Assert.IsTrue(set.Remove(index.ToString()));
                Assert.IsTrue(set.Remove((199 - index).ToString()));
            }

            receiver.OnBeforeSerialize();
            CollectionAssert.AreEqual(
                new[] { "99", null, "100" },
                sorted ? sortedSet.SerializedItems : hashSet.SerializedItems
            );
        }

        private sealed class Entry : IEquatable<Entry>, IComparable<Entry>
        {
            public int Id { get; }

            public Entry(int id)
            {
                Id = id;
            }

            public bool Equals(Entry other)
            {
                return other != null && Id == other.Id;
            }

            public override bool Equals(object obj)
            {
                return Equals(obj as Entry);
            }

            public override int GetHashCode()
            {
                return Id;
            }

            public int CompareTo(Entry other)
            {
                return other == null ? 1 : Id.CompareTo(other.Id);
            }
        }
    }
}
