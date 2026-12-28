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
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>A serializable collection must not keep the entries that were removed from it.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SkipUnderIL2CPP]
    public sealed class RemovedEntryRetentionTests
    {
        private const int AddedCount = 900;
        private const int CollectionPasses = 3;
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

        private static SavedEntry CreateEntry(int id)
        {
            return SavedEntry.Create(id.ToString("D5"), id);
        }

        private static int IdOf(SavedEntry entry)
        {
            return int.Parse(entry.name);
        }

        private static object Create(SavedCollectionKind kind, int savedCount)
        {
            object collection = kind switch
            {
                SavedCollectionKind.HashSet => new SerializableHashSet<SavedEntry>(),
                SavedCollectionKind.SortedSet => new SerializableSortedSet<SavedEntry>(),
                SavedCollectionKind.Dictionary => new SerializableDictionary<SavedEntry, int>(),
                _ => new SerializableSortedDictionary<SavedEntry, int>(),
            };
            for (int id = 0; id < savedCount; ++id)
            {
                Add(collection, CreateEntry(id));
            }

            if (0 <= savedCount)
            {
                ((ISerializationCallbackReceiver)collection).OnBeforeSerialize();
            }

            return collection;
        }

        private static void ReserveStorage(object collection)
        {
            /*
                A retired backing array can stay alive through one stale pointer on Mono.
                Reserve the primary hash tables and addition lists before observing any
                entries so they never copy those entries to a larger buffer.
            */
            switch (collection)
            {
                case SerializableHashSet<SavedEntry> set:
                    set._set.EnsureCapacity(set.Count + AddedCount);
                    if (set.SerializedItems != null)
                    {
                        set._newItemsOrder ??= new List<SavedEntry>(AddedCount);
                    }
                    break;
                case SerializableSortedSet<SavedEntry> sorted when sorted.SerializedItems != null:
                    sorted._newItemsOrder ??= new List<SavedEntry>(AddedCount);
                    break;
                case SerializableDictionary<SavedEntry, int> dictionary:
                    dictionary._dictionary.EnsureCapacity(dictionary.Count + AddedCount);
                    if (dictionary.SerializedKeys != null)
                    {
                        dictionary._newKeysOrder ??= new List<SavedEntry>(AddedCount);
                    }
                    break;
            }
        }

        private static void Add(object collection, SavedEntry entry)
        {
            if (collection is ISet<SavedEntry> set)
            {
                Assert.IsTrue(set.Add(entry));
                return;
            }

            ((IDictionary<SavedEntry, int>)collection).Add(entry, IdOf(entry));
        }

        private static void Remove(object collection, SavedEntry entry)
        {
            bool removed = collection is ISet<SavedEntry> set
                ? set.Remove(entry)
                : ((IDictionary<SavedEntry, int>)collection).Remove(entry);
            Assert.IsTrue(removed);
        }

        private static List<int> SavedIds(object collection)
        {
            ((ISerializationCallbackReceiver)collection).OnBeforeSerialize();
            SavedEntry[] entries = collection switch
            {
                SerializableHashSet<SavedEntry> set => set.SerializedItems,
                SerializableSortedSet<SavedEntry> set => set.SerializedItems,
                SerializableDictionary<SavedEntry, int> dictionary => dictionary.SerializedKeys,
                _ => ((SerializableSortedDictionary<SavedEntry, int>)collection).SerializedKeys,
            };
            List<int> ids = new();
            foreach (SavedEntry entry in entries)
            {
                ids.Add(IdOf(entry));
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
            ReserveStorage(collection);

            // Keep references to entries out of this frame and out of discarded list buffers.
            Span<int> removalIds = stackalloc int[AddedCount];
            return AddAndRemoveEntries(collection, order, keptInterval, keptIds, removalIds);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<WeakReference> AddAndRemoveEntries(
            object collection,
            RemovalOrder order,
            int keptInterval,
            List<int> keptIds,
            Span<int> removalIds
        )
        {
            List<WeakReference> removed = new(AddedCount);
            for (int index = 0; index < AddedCount; ++index)
            {
                // Descending ids, so that the order of addition differs from the sorted order.
                int id = 10_000 - index;
                SavedEntry entry = CreateEntry(id);
                Add(collection, entry);
                if (0 < keptInterval && index % keptInterval == 0)
                {
                    keptIds.Add(id);
                }
                else
                {
                    removalIds[removed.Count] = id;
                    removed.Add(new WeakReference(entry));
                }
            }

            int removedCount = removed.Count;
            if (order == RemovalOrder.Together)
            {
                RemoveTogether(collection, removalIds.Slice(0, removedCount));
            }
            else
            {
                for (int index = 0; index < removedCount; ++index)
                {
                    int position = order switch
                    {
                        RemovalOrder.NewestFirst => removedCount - 1 - index,
                        RemovalOrder.Scattered => index * 7 % removedCount,
                        _ => index,
                    };
                    Remove(collection, CreateEntry(removalIds[position]));
                }
            }

            return removed;
        }

        // Keep the framework's temporary list of matches out of the frame returning the observers.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void RemoveTogether(object collection, ReadOnlySpan<int> removalIds)
        {
            HashSet<int> removedIds = new();
            foreach (int id in removalIds)
            {
                removedIds.Add(id);
            }

            int count = collection switch
            {
                SerializableHashSet<SavedEntry> set => set.RemoveWhere(ShouldRemove),
                SerializableSortedSet<SavedEntry> set => set.RemoveWhere(ShouldRemove),
                _ => 0,
            };
            Assert.AreEqual(removalIds.Length, count);

            bool ShouldRemove(SavedEntry entry)
            {
                return removedIds.Contains(IdOf(entry));
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static List<WeakReference> AddUnsaved(object collection)
        {
            ReserveStorage(collection);
            List<WeakReference> added = new();
            for (int index = 0; index < 100; ++index)
            {
                SavedEntry entry = CreateEntry(1000 + index);
                Add(collection, entry);
                added.Add(new WeakReference(entry));
            }

            return added;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CollectAfterRemoval(int remainingPasses)
        {
            /*
                A stale pointer in the collector's stack frame can keep an entire detached
                tree or buffer alive on Mono. Collect at successive depths as these cleared
                frames unwind so the three scans do not reuse the same stack slots.
            */
            Span<byte> scratch = stackalloc byte[StackAllocation.MaxByteBudget / CollectionPasses];
            scratch.Clear();
            if (1 < remainingPasses)
            {
                CollectAfterRemoval(remainingPasses - 1);
            }

            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        private static int CountAlive(List<WeakReference> references)
        {
            CollectAfterRemoval(CollectionPasses);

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
            Assert.AreEqual(AddedCount, removed.Count);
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

            const int keptCount = (AddedCount + KeptInterval - 1) / KeptInterval;
            Assert.AreEqual(AddedCount - keptCount, removed.Count);
            int alive = CountAlive(removed);
            if (
                collection is SerializableSortedSet<SavedEntry> sorted
                && order == RemovalOrder.Together
            )
            {
                /*
                    Mono kept up to 9 of 855 entries after a partial bulk removal on both
                    2021.3 and 2022.3. Allow two percent for detached tree nodes, but
                    reject even one removed entry in the collection's addition history.
                */
                const int maximumRetainedPercent = 2;
                Assert.LessOrEqual(alive, removed.Count * maximumRetainedPercent / 100);
                if (sorted._newItemsOrder != null)
                {
                    foreach (SavedEntry entry in sorted._newItemsOrder)
                    {
                        Assert.IsTrue(
                            sorted.Contains(entry),
                            $"Removed entry in addition history: {entry}"
                        );
                    }
                }
            }
            else
            {
                Assert.LessOrEqual(alive, StrayReferences);
            }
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

        [Test]
        public void ANullMemberDoesNotReachAComparerThatRefusesIt([Values(2, 100)] int othersCount)
        {
            SerializableHashSet<SavedEntry> quests = new(new NameOnlyComparer());
            quests.OnBeforeSerialize();
            quests.Add(CreateEntry(0));
            quests.Add(null);
            for (int id = 1; id <= othersCount; ++id)
            {
                quests.Add(CreateEntry(id));
            }

            Assert.IsTrue(quests.Remove(CreateEntry(0)));
            Assert.AreEqual(1, quests.RemoveWhere(entry => entry != null && IdOf(entry) == 1));

            quests.OnBeforeSerialize();
            quests.OnBeforeSerialize();
            SavedEntry[] saved = quests.SerializedItems;
            Assert.AreEqual(othersCount, saved.Length);
            Assert.IsTrue(saved[0] == null);
            Assert.AreEqual(2, IdOf(saved[1]));
            Assert.AreEqual(othersCount, IdOf(saved[othersCount - 1]));
        }

        [Test]
        public void ANullMemberThatReturnsIsSavedLast(
            [Values(false, true)] bool sorted,
            [Values(3, 100)] int othersCount
        )
        {
            SerializableHashSet<string> hashSet = new();
            SerializableSortedSet<string> sortedSet = new();
            ISet<string> set = sorted ? sortedSet : hashSet;
            ISerializationCallbackReceiver receiver = sorted ? sortedSet : hashSet;
            receiver.OnBeforeSerialize();
            set.Add(null);
            List<string> expected = new();
            for (int index = 0; index < othersCount; ++index)
            {
                string name = (othersCount - index).ToString("D3");
                set.Add(name);
                expected.Add(name);
            }

            Assert.IsTrue(set.Remove(expected[0]));
            expected.RemoveAt(0);
            int removed = sorted
                ? sortedSet.RemoveWhere(name => name == null)
                : hashSet.RemoveWhere(name => name == null);
            Assert.AreEqual(1, removed);
            Assert.IsTrue(set.Add(null));
            expected.Add(null);

            receiver.OnBeforeSerialize();
            CollectionAssert.AreEqual(
                expected,
                sorted ? sortedSet.SerializedItems : hashSet.SerializedItems
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void MixedRemovalsKeepTheOrderOfTheOthers(bool sorted)
        {
            object collection = Create(
                sorted ? SavedCollectionKind.SortedSet : SavedCollectionKind.HashSet,
                savedCount: 0
            );
            List<int> expected = new();
            for (int index = 0; index < 400; ++index)
            {
                Add(collection, CreateEntry(1000 - index));
                expected.Add(1000 - index);
            }

            for (int pass = 0; pass < 100; ++pass)
            {
                int single = expected[pass];
                Remove(collection, CreateEntry(single));
                expected.RemoveAt(pass);
                int other = expected[expected.Count / 2];
                Predicate<SavedEntry> isOther = entry => IdOf(entry) == other;
                int removed = collection is SerializableHashSet<SavedEntry> hashSet
                    ? hashSet.RemoveWhere(isOther)
                    : ((SerializableSortedSet<SavedEntry>)collection).RemoveWhere(isOther);
                Assert.AreEqual(1, removed);
                expected.Remove(other);
            }

            CollectionAssert.AreEqual(expected, SavedIds(collection));
        }

        [Test]
        public void MixedRemovalsDoNotRebuildTheAdditionHistory()
        {
            const int count = 1000;
            const int passes = 20;
            NameOnlyComparer comparer = new();
            SerializableHashSet<SavedEntry> set = new(comparer);
            set.OnBeforeSerialize();
            for (int id = 0; id < count; ++id)
            {
                set.Add(CreateEntry(id));
            }

            Assert.IsTrue(set.Remove(CreateEntry(0)));
            int before = comparer.HashCount;
            for (int pass = 1; pass <= passes; ++pass)
            {
                int other = count - pass;
                Assert.IsTrue(set.Remove(CreateEntry(pass)));
                Assert.AreEqual(1, set.RemoveWhere(entry => IdOf(entry) == other));
            }

            // One pass looks up each addition in the set once; a rebuild would hash them all again.
            Assert.Less(comparer.HashCount - before, passes * count * 3 / 2);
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
    }
}
