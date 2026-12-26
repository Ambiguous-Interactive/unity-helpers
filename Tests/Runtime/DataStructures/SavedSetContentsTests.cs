// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections.Generic;
    using NUnit.Framework;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>What a set saves is what it holds, in every save path.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SkipUnderIL2CPP]
    public sealed class SavedSetContentsTests
    {
        private const int SequenceCount = 400;
        private const int StepCount = 24;

        private static readonly string[] Names = { "a", "b", "c", "d", "e", "f", "g", "h" };

        // More additions between two saves than a collection searches one by one.
        private static readonly string[] ManyNames = CreateNames(120);

        private static string[] CreateNames(int count)
        {
            string[] names = new string[count];
            for (int index = 0; index < count; ++index)
            {
                names[index] = $"n{index}";
            }

            return names;
        }

        private static IEnumerable<TestCaseData> BulkRemovals()
        {
            yield return new TestCaseData(
                (Action<ISet<string>>)(set => set.ExceptWith(new[] { "map" }))
            ).SetName("{m}.ExceptWith");
            yield return new TestCaseData(
                (Action<ISet<string>>)(set => set.IntersectWith(new[] { "sword", "key" }))
            ).SetName("{m}.IntersectWith");
            yield return new TestCaseData(
                (Action<ISet<string>>)(set => set.SymmetricExceptWith(new[] { "map" }))
            ).SetName("{m}.SymmetricExceptWith");
        }

        private static void VerifyStorageReplacement<TStorage>(TStorage storage)
            where TStorage : ISet<SavedEntry>, new()
        {
            storage.Add(SavedEntry.Create("dragon", 1));
            SharedStorageSet<TStorage, SavedEntry> quests = new(storage);
            quests.OnBeforeSerialize();
            storage.Clear();
            storage.Add(SavedEntry.Create("dragon", 9));
            quests.OnBeforeSerialize();
            Assert.AreEqual(9, quests.SerializedItems[0].revision);
        }

        private static void VerifyRenamedEntry<TStorage>(TStorage storage)
            where TStorage : ISet<SavedEntry>, new()
        {
            SavedEntry map = SavedEntry.Create("map", 1);
            storage.Add(SavedEntry.Create("bow", 1));
            storage.Add(map);
            SharedStorageSet<TStorage, SavedEntry> inventory = new(storage);
            inventory.OnBeforeSerialize();
            storage.Remove(map);
            map.name = "bow";
            storage.Add(SavedEntry.Create("key", 1));
            inventory.OnBeforeSerialize();

            CollectionAssert.AreEquivalent(
                new[] { "bow", "key" },
                Array.ConvertAll(inventory.SerializedItems, entry => entry.name)
            );
        }

        private static void VerifyOverwrittenItem<TStorage, T>(
            SerializableSetBase<T, TStorage> set,
            T first,
            T second
        )
            where TStorage : ISet<T>, new()
        {
            set.Add(first);
            set.Add(second);
            for (int overwritten = 0; overwritten < 2; ++overwritten)
            {
                set.OnBeforeSerialize();
                set.SerializedItems[overwritten] = set.SerializedItems[1 - overwritten];
                set.OnBeforeSerialize();
                CollectionAssert.AreEquivalent(new[] { first, second }, set.SerializedItems);
            }
        }

        private static void RunSequences<TSet, TStorage, T>(
            Func<TSet> create,
            Func<TStorage> createReference,
            Func<string, int, T> createEntry,
            Func<T, string> nameOf,
            StringComparison comparison,
            string[] names,
            int sequenceCount,
            bool editsStorage = false,
            Action<T, string> rename = null
        )
            where TSet : SerializableSetBase<T, TStorage>
            where TStorage : ISet<T>, new()
        {
            bool keepsComparerAcrossLoads = comparison == StringComparison.Ordinal;
            for (int seed = 0; seed < sequenceCount; ++seed)
            {
                PcgRandom random = new(seed);
                SavedCollectionModel model = new(comparison);
                TSet set = create();
                TStorage reference = createReference();
                int revision = 0;
                model.Note($"seed {seed}:");
                for (int step = 0; step < StepCount; ++step)
                {
                    string name = names[random.Next(names.Length)];
                    switch (random.Next(editsStorage ? 16 : 12))
                    {
                        case 0:
                        case 1:
                        case 2:
                        case 3:
                            T added = NextEntry(name);
                            model.Note($"+{added}");
                            AddToReference(added);
                            set.Add(added);
                            break;
                        case 4:
                        case 5:
                            T removed = NextEntry(name);
                            model.Note($"-{name}");
                            model.Removed(name);
                            Assert.AreEqual(reference.Remove(removed), set.Remove(removed));
                            break;
                        case 6:
                            List<T> united = NextEntries("union");
                            foreach (T entry in united)
                            {
                                AddToReference(entry);
                            }
                            set.UnionWith(united);
                            break;
                        case 7:
                            List<T> excluded = NextEntries("except");
                            reference.ExceptWith(excluded);
                            set.ExceptWith(excluded);
                            model.ForgetAdditionOrder();
                            break;
                        case 8:
                            List<T> kept = NextEntries("intersect");
                            reference.IntersectWith(kept);
                            set.IntersectWith(kept);
                            model.ForgetAdditionOrder();
                            break;
                        case 9:
                            List<T> toggled = NextEntries("toggle");
                            reference.SymmetricExceptWith(toggled);
                            set.SymmetricExceptWith(toggled);
                            model.ForgetAdditionOrder();
                            break;
                        case 10:
                            model.Note($"where({name})");
                            model.Removed(name);
                            Assert.AreEqual(
                                reference.Remove(NextEntry(name)) ? 1 : 0,
                                set.RemoveWhere(entry =>
                                    string.Equals(nameOf(entry), name, comparison)
                                )
                            );
                            break;
                        case 12:
                            T stored = NextEntry(name);
                            model.Note($"stored+{stored}");
                            model.ForgetAdditionOrder();
                            Assert.AreEqual(reference.Add(stored), set._set.Add(stored));
                            break;
                        case 13:
                            model.Note($"stored-{name}");
                            model.ForgetAdditionOrder();
                            reference.Remove(NextEntry(name));
                            set._set.Remove(NextEntry(name));
                            break;
                        case 14:
                            string newName = names[random.Next(names.Length)];
                            model.Note($"rename({name},{newName})");
                            model.ForgetSavedOrder();
                            RemoveAndRename(name, newName);
                            break;
                        case 15:
                            T[] items = set.SerializedItems;
                            if (items is { Length: > 0 })
                            {
                                int source = random.Next(items.Length);
                                int target = random.Next(items.Length);
                                model.Note($"overwrite({source},{target})");
                                model.ForgetSavedOrder();
                                items[target] = items[source];
                            }

                            break;
                        default:
                            int path = random.Next(7);
                            if (path == 6)
                            {
                                model.Note("clear");
                                model.ForgetAdditionOrder();
                                reference.Clear();
                                set.Clear();
                            }
                            else
                            {
                                set = Save(path);
                            }

                            break;
                    }
                }

                set = Save(0);
                Save(1);

                T NextEntry(string entryName)
                {
                    ++revision;
                    return createEntry(entryName, revision);
                }

                void RemoveAndRename(string oldName, string newName)
                {
                    foreach (T entry in set.ToArray())
                    {
                        if (string.Equals(nameOf(entry), oldName, comparison))
                        {
                            reference.Remove(entry);
                            set._set.Remove(entry);
                            rename?.Invoke(entry, newName);
                        }
                    }
                }

                List<T> NextEntries(string operation)
                {
                    List<T> entries = new();
                    foreach (string candidate in names)
                    {
                        if (random.Next(3) == 0)
                        {
                            entries.Add(NextEntry(candidate));
                        }
                    }

                    model.Note($"{operation}({string.Join(",", entries)})");
                    return entries;
                }

                void AddToReference(T entry)
                {
                    if (reference.Add(entry))
                    {
                        model.Added(nameOf(entry));
                    }
                }

                TSet Save(int path)
                {
                    TSet saved = set;
                    switch (path % 3)
                    {
                        case 0:
                            model.Note("json");
                            saved = SaveThroughJson<TSet, TStorage, T>(set);
                            break;
                        case 1:
                            model.Note("proto");
                            saved = SaveThroughProtobuf<TSet, TStorage, T>(set);
                            break;
                        default:
                            model.Note("unity");
                            set.OnBeforeSerialize();
                            set.OnAfterDeserialize();
                            break;
                    }

                    T[] savedEntries = saved.ToPersistedOrderArray();
                    model.VerifyEntries("Saved", Describe(reference), Describe(savedEntries));
                    model.VerifyEntries("Live", Describe(reference), Describe(set.ToArray()));
                    model.VerifyOrder(NamesOf(reference), NamesOf(savedEntries));
                    return keepsComparerAcrossLoads ? saved : set;
                }

                List<string> NamesOf(IEnumerable<T> entries)
                {
                    List<string> found = new();
                    foreach (T entry in entries)
                    {
                        found.Add(nameOf(entry));
                    }

                    return found;
                }
            }
        }

        private static List<string> Describe<T>(IEnumerable<T> entries)
        {
            List<string> described = new();
            foreach (T entry in entries)
            {
                described.Add(entry.ToString());
            }

            return described;
        }

        private static TSet SaveThroughJson<TSet, TStorage, T>(TSet set)
            where TSet : SerializableSetBase<T, TStorage>
            where TStorage : ISet<T>, new()
        {
            return Serializer.JsonDeserialize<TSet>(Serializer.JsonStringify(set));
        }

        private static TSet SaveThroughProtobuf<TSet, TStorage, T>(TSet set)
            where TSet : SerializableSetBase<T, TStorage>
            where TStorage : ISet<T>, new()
        {
            return Serializer.ProtoDeserialize<TSet>(Serializer.ProtoSerialize(set));
        }

        private static void VerifySaveDuringASave<TStorage>(
            SerializableSetBase<int, TStorage> set,
            CallbackEqualityComparer comparer
        )
            where TStorage : ISet<int>, new()
        {
            set.UnionWith(new[] { 1, 2, 3 });
            set.OnBeforeSerialize();
            comparer.onEquals = RemoveAndSave;
            set.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.AreEqual(new[] { 1, 3 }, set.SerializedItems);

            comparer.onEquals = ClearAndSave;
            set.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.IsEmpty(set.SerializedItems);

            void RemoveAndSave(int _)
            {
                comparer.onEquals = null;
                set.Remove(2);
                set.OnBeforeSerialize();
            }

            void ClearAndSave(int _)
            {
                comparer.onEquals = null;
                set.Clear();
                set.OnBeforeSerialize();
            }
        }

        private static void VerifyOwnEnumerator<TStorage>(TStorage storage)
            where TStorage : ISet<int>, new()
        {
            SharedStorageSet<TStorage, int> set = new(storage) { _items = new[] { 2 } };
            set.OnAfterDeserialize();
            storage.UnionWith(new[] { 1, 3, 4 });
            set.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { 2, 4, 3, 1 }, set.SerializedItems);

            set.Remove(4);
            set.Add(5);
            set.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { 2, 3, 1, 5 }, set.SerializedItems);
        }

        [TestCaseSource(nameof(BulkRemovals))]
        public void HashSetKeepsMembersAddedBeforeABulkRemoval(Action<ISet<string>> removeMap)
        {
            SerializableHashSet<string> inventory = new() { "sword", "map" };
            inventory.OnBeforeSerialize();
            inventory.Add("key");
            removeMap(inventory);
            inventory.Add("bow");

            CollectionAssert.AreEqual(
                new[] { "sword", "key", "bow" },
                SaveThroughJson<SerializableHashSet<string>, HashSet<string>, string>(inventory)
                    .ToPersistedOrderArray()
            );
        }

        [TestCaseSource(nameof(BulkRemovals))]
        public void SortedSetKeepsMembersAddedBeforeABulkRemoval(Action<ISet<string>> removeMap)
        {
            SerializableSortedSet<string> inventory = new() { "sword", "map" };
            inventory.OnBeforeSerialize();
            inventory.Add("key");
            removeMap(inventory);
            inventory.Add("bow");

            CollectionAssert.AreEqual(
                new[] { "sword", "key", "bow" },
                SaveThroughProtobuf<SerializableSortedSet<string>, SortedSet<string>, string>(
                        inventory
                    )
                    .ToPersistedOrderArray()
            );
        }

        [Test]
        public void HashSetSavesAnEqualReplacementInstance()
        {
            SerializableHashSet<SavedEntry> quests = new() { SavedEntry.Create("dragon", 1) };
            quests.OnBeforeSerialize();
            quests.Remove(SavedEntry.Create("dragon", 0));
            quests.Add(SavedEntry.Create("dragon", 9));

            Assert.AreEqual(
                9,
                SaveThroughJson<SerializableHashSet<SavedEntry>, HashSet<SavedEntry>, SavedEntry>(
                        quests
                    )
                    .ToPersistedOrderArray()[0]
                    .revision
            );
            quests.OnAfterDeserialize();
            foreach (SavedEntry quest in quests)
            {
                Assert.AreEqual(9, quest.revision);
            }
        }

        [Test]
        public void SetSavesAReplacementThatWasMadeInItsStorage()
        {
            VerifyStorageReplacement(new HashSet<SavedEntry>());
            VerifyStorageReplacement(new SortedSet<SavedEntry>());
        }

        [Test]
        public void SetSavesEveryEntryWhenARemovedOneTakesTheNameOfAnother()
        {
            VerifyRenamedEntry(new HashSet<SavedEntry>());
            VerifyRenamedEntry(new SortedSet<SavedEntry>());
        }

        [Test]
        public void SetSavesEveryEntryWhenASavedOneWasOverwritten()
        {
            SavedEntry bow = SavedEntry.Create("bow", 1);
            SavedEntry key = SavedEntry.Create("key", 1);
            VerifyOverwrittenItem(new SerializableHashSet<SavedEntry>(), bow, key);
            VerifyOverwrittenItem(new SerializableSortedSet<SavedEntry>(), bow, key);
            VerifyOverwrittenItem(new SerializableHashSet<int>(), 1, 2);
            VerifyOverwrittenItem(new SerializableSortedSet<int>(), 1, 2);
        }

        [Test]
        public void SetSavesItsMembersAfterAComparerSavedDuringASave()
        {
            CallbackEqualityComparer comparer = new();
            VerifySaveDuringASave(new SerializableHashSet<int>(comparer), comparer);
            VerifySaveDuringASave(
                new SharedStorageSet<SortedSet<int>, int>(new SortedSet<int>(comparer)),
                comparer
            );
        }

        [Test]
        public void SetSavesAStorageInTheOrderOfItsOwnEnumerator()
        {
            VerifyOwnEnumerator(new ReversedHashSet());
            VerifyOwnEnumerator(new ReversedSortedSet());
        }

        [Test]
        public void SetSavesItsAdditionsWhenAComparerSavesDuringTheirLookup()
        {
            CallbackEqualityComparer comparer = new();
            SerializableHashSet<int> set = new(comparer) { 1, 2 };
            set.OnBeforeSerialize();
            set.Add(3);
            set.Add(4);
            comparer.onEquals = SaveAtTheNewestAddition;

            set.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3, 4 }, set.SerializedItems);

            void SaveAtTheNewestAddition(int item)
            {
                if (item == 4)
                {
                    comparer.onEquals = null;
                    set.OnBeforeSerialize();
                }
            }
        }

        [Test]
        public void SetSavesAStorageThatCannotBeCopied()
        {
            SharedStorageSet<ListedSet, int> set = new(new ListedSet()) { _items = new[] { 2, 1 } };
            set.OnAfterDeserialize();
            set.Add(3);
            set.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { 2, 1, 3 }, set.SerializedItems);

            set.Remove(1);
            set.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { 2, 3 }, set.SerializedItems);
        }

        [Test]
        public void SetKeepsItsSavedOrderAfterAnotherSave()
        {
            SerializableHashSet<int> hashSet = new() { 1, 2, 3 };
            hashSet.OnBeforeSerialize();
            hashSet.Remove(1);
            hashSet.Add(4);
            SerializableSortedSet<int> sortedSet = new() { 2, 3 };
            sortedSet.OnBeforeSerialize();
            sortedSet.Add(1);
            for (int save = 0; save < 3; ++save)
            {
                hashSet.OnBeforeSerialize();
                sortedSet.OnBeforeSerialize();
                CollectionAssert.AreEqual(new[] { 2, 3, 4 }, hashSet.SerializedItems);
                CollectionAssert.AreEqual(new[] { 2, 3, 1 }, sortedSet.SerializedItems);
            }
        }

        [Test]
        public void SortedSetSavesEntriesThatAreEqualButOrderedApart()
        {
            SerializableSortedSet<SavedRankedEntry> scores = new()
            {
                SavedRankedEntry.Create("ada", 1),
            };
            scores.OnBeforeSerialize();
            scores.Add(SavedRankedEntry.Create("ada", 2));

            Assert.AreEqual(2, scores.Count);
            SavedRankedEntry[] saved = SaveThroughJson<
                SerializableSortedSet<SavedRankedEntry>,
                SortedSet<SavedRankedEntry>,
                SavedRankedEntry
            >(scores)
                .ToPersistedOrderArray();
            Assert.AreEqual(2, saved.Length);
            Assert.AreEqual(1, saved[0].rank);
            Assert.AreEqual(2, saved[1].rank);
        }

        [Test]
        public void SortedSetSavesOneEntryForAnEquallyRankedReplacement()
        {
            SerializableSortedSet<SavedRankedEntry> scores = new()
            {
                SavedRankedEntry.Create("ada", 1),
            };
            scores.OnBeforeSerialize();
            scores.Remove(SavedRankedEntry.Create("anyone", 1));
            scores.Add(SavedRankedEntry.Create("grace", 1));

            scores.OnBeforeSerialize();
            Assert.AreEqual(1, scores.SerializedItems.Length);
            Assert.AreEqual("grace", scores.SerializedItems[0].name);
        }

        [Test]
        public void InspectorAdditionsSurviveAlongsideTrackedAdditions()
        {
            SerializableHashSet<int> set = new() { 1 };
            set.OnBeforeSerialize();
            set.Add(2);
            ISerializableSetInspector inspector = set;
            Assert.IsTrue(inspector.TryAddElement(3, out _));

            set.OnBeforeSerialize();
            CollectionAssert.AreEquivalent(new[] { 1, 2, 3 }, set.SerializedItems);
            Assert.AreEqual(1, set.SerializedItems[0]);
        }

        [Test]
        public void RemoveWhereAsksThePredicateOncePerMember()
        {
            SerializableHashSet<int> set = new() { 1, 2, 3 };
            int calls = 0;

            Assert.AreEqual(1, set.RemoveWhere(IsTwo));
            Assert.AreEqual(3, calls);
            set.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { 1, 3 }, set.SerializedItems);

            bool IsTwo(int value)
            {
                ++calls;
                return value == 2;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void HashSetSequencesSaveWhatTheyHold(bool manyNames)
        {
            RunSequences<SerializableHashSet<SavedEntry>, HashSet<SavedEntry>, SavedEntry>(
                () => new SerializableHashSet<SavedEntry>(),
                () => new HashSet<SavedEntry>(),
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                manyNames ? ManyNames : Names,
                manyNames ? 40 : SequenceCount
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SortedSetSequencesSaveWhatTheyHold(bool manyNames)
        {
            RunSequences<SerializableSortedSet<SavedEntry>, SortedSet<SavedEntry>, SavedEntry>(
                () => new SerializableSortedSet<SavedEntry>(),
                () => new SortedSet<SavedEntry>(),
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                manyNames ? ManyNames : Names,
                manyNames ? 40 : SequenceCount
            );
        }

        [Test]
        public void HashSetSequencesWithStorageEditsSaveWhatTheyHold()
        {
            RunSequences<SerializableHashSet<SavedEntry>, HashSet<SavedEntry>, SavedEntry>(
                () => new SerializableHashSet<SavedEntry>(),
                () => new HashSet<SavedEntry>(),
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                Names,
                SequenceCount,
                editsStorage: true,
                rename: (entry, name) => entry.name = name
            );
        }

        [Test]
        public void SortedSetSequencesWithStorageEditsSaveWhatTheyHold()
        {
            RunSequences<SerializableSortedSet<SavedEntry>, SortedSet<SavedEntry>, SavedEntry>(
                () => new SerializableSortedSet<SavedEntry>(),
                () => new SortedSet<SavedEntry>(),
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                Names,
                SequenceCount,
                editsStorage: true,
                rename: (entry, name) => entry.name = name
            );
        }

        [Test]
        public void ValueSetSequencesWithStorageEditsSaveWhatTheyHold()
        {
            RunSequences<SerializableHashSet<int>, HashSet<int>, int>(
                () => new SerializableHashSet<int>(),
                () => new HashSet<int>(),
                (name, _) => name[0],
                entry => ((char)entry).ToString(),
                StringComparison.Ordinal,
                Names,
                SequenceCount,
                editsStorage: true
            );
            RunSequences<SerializableSortedSet<int>, SortedSet<int>, int>(
                () => new SerializableSortedSet<int>(),
                () => new SortedSet<int>(),
                (name, _) => name[0],
                entry => ((char)entry).ToString(),
                StringComparison.Ordinal,
                Names,
                SequenceCount,
                editsStorage: true
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void IgnoreCaseHashSetSequencesSaveWhatTheyHold(bool manyNames)
        {
            RunSequences<SerializableHashSet<string>, HashSet<string>, string>(
                () => new SerializableHashSet<string>(StringComparer.OrdinalIgnoreCase),
                () => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                (name, revision) => revision % 2 == 0 ? name : name.ToUpperInvariant(),
                entry => entry,
                StringComparison.OrdinalIgnoreCase,
                manyNames ? ManyNames : Names,
                manyNames ? 40 : SequenceCount
            );
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SavingAReplacedMemberDoesNotAllocateForEachMember(bool sorted)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            SerializableHashSet<int> hashSet = new();
            SerializableSortedSet<int> sortedSet = new();
            for (int index = 0; index < 1000; ++index)
            {
                hashSet.Add(index);
                sortedSet.Add(index);
            }

            Action save = sorted ? SaveSortedSet : SaveHashSet;
            save();
            save();
            Assert.Less(ThreadAllocationCounter.MinimumAllocatedBytes(save), 1000);

            void SaveHashSet()
            {
                hashSet.Remove(5);
                hashSet.Add(5);
                hashSet.OnBeforeSerialize();
            }

            void SaveSortedSet()
            {
                sortedSet.Remove(5);
                sortedSet.Add(5);
                sortedSet.OnBeforeSerialize();
            }
        }

        // Walking a sorted collection allocates a small stack.
        [TestCase(false, 0)]
        [TestCase(true, 1000)]
        public void SavingAnUnchangedSetDoesNotAllocateForEachMember(bool sorted, long limit)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            SerializableHashSet<int> hashSet = new();
            SerializableSortedSet<int> sortedSet = new();
            for (int index = 0; index < 1000; ++index)
            {
                hashSet.Add(index);
                sortedSet.Add(index);
            }

            Action save = sorted ? sortedSet.OnBeforeSerialize : hashSet.OnBeforeSerialize;
            save();
            save();
            Assert.LessOrEqual(ThreadAllocationCounter.MinimumAllocatedBytes(save), limit);
        }

        /* Lets its owner change the storage without a call to the set. */
        private sealed class SharedStorageSet<TStorage, T> : SerializableSetBase<T, TStorage>
            where TStorage : ISet<T>, new()
        {
            public SharedStorageSet(TStorage storage)
                : base(storage) { }
        }
    }
}
