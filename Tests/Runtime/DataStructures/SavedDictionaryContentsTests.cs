// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using NUnit.Framework;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Tests.Core;

    /// <summary>What a dictionary saves is what it holds, in every save path.</summary>
    [TestFixture]
    [NUnit.Framework.Category("Fast")]
    [SkipUnderIL2CPP]
    public sealed class SavedDictionaryContentsTests
    {
        private const int SequenceCount = 400;
        private const int StepCount = 24;

        private static readonly string[] Names = { "a", "b", "c", "d", "e", "f", "g", "h" };

        private static void RunSequences<TDictionary, TKey>(
            Func<TDictionary> create,
            Func<IDictionary<TKey, int>> createReference,
            Func<TDictionary, TKey[]> keysOf,
            Func<TDictionary, int[]> valuesOf,
            Func<string, int, TKey> createKey,
            Func<TKey, string> nameOf,
            StringComparison comparison,
            bool tracksAdditions,
            Func<TDictionary, IDictionary<TKey, int>> storageOf = null,
            Action<TKey, string> rename = null
        )
            where TDictionary : class,
                IDictionary<TKey, int>,
                IDictionary,
                ISerializationCallbackReceiver
        {
            bool keepsComparerAcrossLoads = comparison == StringComparison.Ordinal;
            for (int seed = 0; seed < SequenceCount; ++seed)
            {
                PcgRandom random = new(seed);
                SavedCollectionModel model = new(comparison);
                TDictionary dictionary = create();
                IDictionary<TKey, int> reference = createReference();
                int revision = 0;
                model.Note($"seed {seed}:");
                for (int step = 0; step < StepCount; ++step)
                {
                    string name = Names[random.Next(Names.Length)];
                    ++revision;
                    TKey key = createKey(name, revision);
                    switch (random.Next(storageOf == null ? 12 : 16))
                    {
                        case 0:
                        case 1:
                        case 2:
                        case 3:
                            model.Note($"[{key}]={revision}");
                            NoteAddition(name, key);
                            reference[key] = revision;
                            dictionary[key] = revision;
                            break;
                        case 4:
                            model.Note($"boxed[{key}]={revision}");
                            NoteAddition(name, key);
                            reference[key] = revision;
                            ((IDictionary)dictionary)[key] = revision;
                            break;
                        case 5:
                            if (!reference.ContainsKey(key))
                            {
                                model.Note($"+{key}={revision}");
                                NoteAddition(name, key);
                                reference.Add(key, revision);
                                dictionary.Add(key, revision);
                            }

                            break;
                        case 6:
                        case 7:
                            model.Note($"-{name}");
                            model.Removed(name);
                            Assert.AreEqual(reference.Remove(key), dictionary.Remove(key));
                            break;
                        case 8:
                            model.Note($"boxed-{name}");
                            model.Removed(name);
                            reference.Remove(key);
                            ((IDictionary)dictionary).Remove(key);
                            break;
                        case 12:
                            model.Note($"stored[{key}]={revision}");
                            model.ForgetAdditionOrder();
                            reference[key] = revision;
                            storageOf(dictionary)[key] = revision;
                            break;
                        case 13:
                            model.Note($"stored-{name}");
                            model.ForgetAdditionOrder();
                            reference.Remove(key);
                            storageOf(dictionary).Remove(key);
                            break;
                        case 14:
                            string newName = Names[random.Next(Names.Length)];
                            model.Note($"rename({name},{newName})");
                            model.ForgetSavedOrder();
                            RemoveAndRename(name, newName);
                            break;
                        case 15:
                            TKey[] keys = keysOf(dictionary);
                            if (keys is { Length: > 0 })
                            {
                                int source = random.Next(keys.Length);
                                int target = random.Next(keys.Length);
                                model.Note($"overwrite({source},{target})");
                                model.ForgetSavedOrder();
                                keys[target] = keys[source];
                            }

                            break;
                        default:
                            int path = random.Next(7);
                            if (path == 6)
                            {
                                model.Note("clear");
                                model.ForgetSavedOrder();
                                reference.Clear();
                                ((ICollection<KeyValuePair<TKey, int>>)dictionary).Clear();
                            }
                            else
                            {
                                dictionary = Save(path);
                            }

                            break;
                    }
                }

                dictionary = Save(0);
                Save(1);

                void RemoveAndRename(string oldName, string newName)
                {
                    foreach (TKey candidate in new List<TKey>(storageOf(dictionary).Keys))
                    {
                        if (string.Equals(nameOf(candidate), oldName, comparison))
                        {
                            reference.Remove(candidate);
                            storageOf(dictionary).Remove(candidate);
                            rename(candidate, newName);
                        }
                    }
                }

                void NoteAddition(string addedName, TKey addedKey)
                {
                    if (tracksAdditions && !reference.ContainsKey(addedKey))
                    {
                        model.Added(addedName);
                    }
                }

                TDictionary Save(int path)
                {
                    TDictionary saved = dictionary;
                    switch (path % 3)
                    {
                        case 0:
                            model.Note("json");
                            saved = Serializer.JsonDeserialize<TDictionary>(
                                Serializer.JsonStringify(dictionary)
                            );
                            break;
                        case 1:
                            model.Note("proto");
                            saved = Serializer.ProtoDeserialize<TDictionary>(
                                Serializer.ProtoSerialize(dictionary)
                            );
                            break;
                        default:
                            model.Note("unity");
                            dictionary.OnBeforeSerialize();
                            dictionary.OnAfterDeserialize();
                            break;
                    }

                    TKey[] savedKeys = keysOf(saved) ?? Array.Empty<TKey>();
                    int[] savedValues = valuesOf(saved) ?? Array.Empty<int>();
                    Assert.AreEqual(savedKeys.Length, savedValues.Length);
                    List<string> savedEntries = new();
                    for (int index = 0; index < savedKeys.Length; ++index)
                    {
                        savedEntries.Add($"{savedKeys[index]}={savedValues[index]}");
                    }

                    model.VerifyEntries("Saved", Describe(reference), savedEntries);
                    model.VerifyEntries("Live", Describe(reference), Describe(dictionary));
                    model.VerifyOrder(NamesOf(reference.Keys), NamesOf(savedKeys));
                    return keepsComparerAcrossLoads ? saved : dictionary;
                }

                List<string> NamesOf(IEnumerable<TKey> keys)
                {
                    List<string> names = new();
                    foreach (TKey candidate in keys)
                    {
                        names.Add(nameOf(candidate));
                    }

                    return names;
                }
            }
        }

        private static List<string> Describe<TKey>(IDictionary<TKey, int> entries)
        {
            List<string> described = new();
            foreach (KeyValuePair<TKey, int> entry in entries)
            {
                described.Add($"{entry.Key}={entry.Value}");
            }

            return described;
        }

        private static void VerifyRenamedKey(
            ISerializationCallbackReceiver inventory,
            IDictionary<SavedEntry, int> storage,
            Func<SavedEntry[]> savedKeys,
            Func<int[]> savedValues
        )
        {
            SavedEntry map = SavedEntry.Create("map", 1);
            storage.Add(SavedEntry.Create("bow", 1), 1);
            storage.Add(map, 2);
            inventory.OnBeforeSerialize();
            storage.Remove(map);
            map.name = "bow";
            storage.Add(SavedEntry.Create("key", 1), 3);
            inventory.OnBeforeSerialize();

            VerifySavedPairs(new[] { "bow=1", "key=3" }, savedKeys(), savedValues());
        }

        private static void VerifyOverwrittenKey(
            ISerializationCallbackReceiver inventory,
            IDictionary<SavedEntry, int> storage,
            Func<SavedEntry[]> savedKeys,
            Func<int[]> savedValues
        )
        {
            storage.Add(SavedEntry.Create("bow", 1), 1);
            storage.Add(SavedEntry.Create("key", 1), 2);
            for (int overwritten = 0; overwritten < 2; ++overwritten)
            {
                inventory.OnBeforeSerialize();
                savedKeys()[overwritten] = savedKeys()[1 - overwritten];
                inventory.OnBeforeSerialize();
                VerifySavedPairs(new[] { "bow=1", "key=2" }, savedKeys(), savedValues());
            }
        }

        private static void VerifyValuesSavedWithTheirKeys<TDictionary>(
            TDictionary dictionary,
            Func<string[]> savedValues
        )
            where TDictionary : IDictionary<string, int>, ISerializationCallbackReceiver
        {
            dictionary["a"] = 1;
            dictionary["b"] = 2;
            dictionary.OnBeforeSerialize();
            dictionary.Remove("a");
            dictionary.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { "b=2" }, savedValues());

            dictionary["c"] = 3;
            dictionary["d"] = 4;
            dictionary.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { "b=2", "c=3", "d=4" }, savedValues());
        }

        private static void VerifySaveDuringASave<TDictionary>(
            TDictionary scores,
            CallbackEqualityComparer comparer,
            Func<int[]> keys,
            Func<int[]> values
        )
            where TDictionary : IDictionary<int, int>, ISerializationCallbackReceiver
        {
            scores[1] = 10;
            scores[2] = 20;
            scores[3] = 30;
            scores.OnBeforeSerialize();
            comparer.onEquals = ReplaceAndSave;
            scores.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.AreEqual(new[] { 1, 2, 3 }, keys());
            CollectionAssert.AreEqual(new[] { 10, 20, 31 }, values());

            comparer.onEquals = RemoveAndSave;
            scores.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.AreEqual(new[] { 1, 3 }, keys());
            CollectionAssert.AreEqual(new[] { 10, 31 }, values());

            comparer.onEquals = ClearAndSave;
            scores.OnBeforeSerialize();
            Assert.IsTrue(comparer.onEquals == null);
            CollectionAssert.IsEmpty(keys());
            CollectionAssert.IsEmpty(values());

            void ReplaceAndSave(int _)
            {
                comparer.onEquals = null;
                scores[3] = 31;
                scores.OnBeforeSerialize();
            }

            void RemoveAndSave(int _)
            {
                comparer.onEquals = null;
                scores.Remove(2);
                scores.OnBeforeSerialize();
            }

            void ClearAndSave(int _)
            {
                comparer.onEquals = null;
                scores.Clear();
                scores.OnBeforeSerialize();
            }
        }

        private static void VerifySavedPairs(string[] expected, SavedEntry[] keys, int[] values)
        {
            List<string> saved = new();
            for (int index = 0; index < keys.Length; ++index)
            {
                saved.Add($"{keys[index].name}={values[index]}");
            }

            CollectionAssert.AreEquivalent(expected, saved);
        }

        [Test]
        public void DictionarySavesEveryEntryWhenARemovedKeyTakesTheNameOfAnother()
        {
            SerializableDictionary<SavedEntry, int> hashed = new();
            VerifyRenamedKey(
                hashed,
                hashed._dictionary,
                () => hashed.SerializedKeys,
                () => hashed.SerializedValues
            );
            SerializableSortedDictionary<SavedEntry, int> sorted = new();
            VerifyRenamedKey(
                sorted,
                sorted._dictionary,
                () => sorted.SerializedKeys,
                () => sorted.SerializedValues
            );
        }

        [Test]
        public void DictionarySavesEveryEntryWhenASavedKeyWasOverwritten()
        {
            SerializableDictionary<SavedEntry, int> hashed = new();
            VerifyOverwrittenKey(
                hashed,
                hashed._dictionary,
                () => hashed.SerializedKeys,
                () => hashed.SerializedValues
            );
            SerializableSortedDictionary<SavedEntry, int> sorted = new();
            VerifyOverwrittenKey(
                sorted,
                sorted._dictionary,
                () => sorted.SerializedKeys,
                () => sorted.SerializedValues
            );
        }

        [Test]
        public void DictionarySavesItsEntriesAfterAComparerSavedDuringASave()
        {
            CallbackEqualityComparer comparer = new();
            SerializableDictionary<int, int> hashed = new(new Dictionary<int, int>(comparer));
            VerifySaveDuringASave(
                hashed,
                comparer,
                () => hashed.SerializedKeys,
                () => hashed.SerializedValues
            );
            SerializableSortedDictionary<int, int> sorted = new(
                new SortedDictionary<int, int>(comparer)
            );
            VerifySaveDuringASave(
                sorted,
                comparer,
                () => sorted.SerializedKeys,
                () => sorted.SerializedValues
            );
        }

        [Test]
        public void DictionaryStoresEachValueAfterItsKey()
        {
            KeyedValueDictionary hashed = new();
            VerifyValuesSavedWithTheirKeys(hashed, () => hashed.SerializedValues);
        }

        [Test]
        public void SortedDictionaryStoresEachValueAfterItsKey()
        {
            KeyedValueSortedDictionary sorted = new();
            VerifyValuesSavedWithTheirKeys(sorted, () => sorted.SerializedValues);
        }

        [Test]
        public void DictionarySavesAnEqualReplacementKey()
        {
            SerializableDictionary<SavedEntry, int> quests = new()
            {
                { SavedEntry.Create("dragon", 1), 1 },
            };
            quests.OnBeforeSerialize();
            quests.Remove(SavedEntry.Create("dragon", 0));
            quests[SavedEntry.Create("dragon", 9)] = 5;

            quests.OnBeforeSerialize();
            Assert.AreEqual(9, quests.SerializedKeys[0].revision);
            Assert.AreEqual(5, quests.SerializedValues[0]);
        }

        [Test]
        public void SortedDictionarySavesAnEqualReplacementKey()
        {
            SerializableSortedDictionary<SavedEntry, int> quests = new()
            {
                { SavedEntry.Create("dragon", 1), 1 },
            };
            quests.OnBeforeSerialize();
            quests.Remove(SavedEntry.Create("dragon", 0));
            quests[SavedEntry.Create("dragon", 9)] = 5;

            quests.OnBeforeSerialize();
            Assert.AreEqual(9, quests.SerializedKeys[0].revision);
            Assert.AreEqual(5, quests.SerializedValues[0]);
        }

        [Test]
        public void IgnoreCaseDictionarySavesTheKeyItHolds()
        {
            SerializableDictionary<string, int> scores = new(
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { ["ada"] = 1 }
            );
            scores.OnBeforeSerialize();
            scores.Remove("ADA");
            scores["Ada"] = 2;

            scores.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { "Ada" }, scores.SerializedKeys);
        }

        [Test]
        public void DictionaryLoadedWithANullKeySavesAfterAChange()
        {
            const string Json = "{\"_keys\":[\"a\",null],\"_values\":[1,2]}";
            SerializableDictionary<string, int> loaded = Serializer.JsonDeserialize<
                SerializableDictionary<string, int>
            >(Json);
            loaded["b"] = 5;

            loaded.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { "a", "b" }, loaded.SerializedKeys);
            CollectionAssert.AreEqual(new[] { 1, 5 }, loaded.SerializedValues);
        }

        [Test]
        public void SortedDictionaryLoadedWithANullKeySavesAfterAChange()
        {
            const string Json = "{\"_keys\":[\"a\",null],\"_values\":[1,2]}";
            SerializableSortedDictionary<string, int> loaded = Serializer.JsonDeserialize<
                SerializableSortedDictionary<string, int>
            >(Json);
            loaded["b"] = 5;

            loaded.OnBeforeSerialize();
            CollectionAssert.AreEqual(new[] { "a", "b" }, loaded.SerializedKeys);
            CollectionAssert.AreEqual(new[] { 1, 5 }, loaded.SerializedValues);
        }

        [Test]
        public void UpdatingAValueKeepsTheSerializedArrays()
        {
            SerializableDictionary<string, int> scores = new() { { "ada", 1 }, { "grace", 2 } };
            scores.OnBeforeSerialize();
            string[] keys = scores.SerializedKeys;
            int[] values = scores.SerializedValues;
            scores["ada"] = 7;

            scores.OnBeforeSerialize();
            Assert.AreSame(keys, scores.SerializedKeys);
            Assert.AreSame(values, scores.SerializedValues);
            CollectionAssert.AreEqual(new[] { 7, 2 }, values);
        }

        // Walking a sorted collection allocates a small stack.
        [TestCase(false, 0)]
        [TestCase(true, 1000)]
        public void SavingAnUnchangedDictionaryDoesNotAllocateForEachEntry(bool sorted, long limit)
        {
            ThreadAllocationCounter.IgnoreWhenUnavailable();
            SerializableDictionary<int, int> dictionary = new();
            SerializableSortedDictionary<int, int> sortedDictionary = new();
            for (int index = 0; index < 1000; ++index)
            {
                dictionary.Add(index, index);
                sortedDictionary.Add(index, index);
            }

            Action save = sorted
                ? sortedDictionary.OnBeforeSerialize
                : dictionary.OnBeforeSerialize;
            save();
            save();
            Assert.LessOrEqual(ThreadAllocationCounter.MinimumAllocatedBytes(save), limit);
        }

        [Test]
        public void DictionarySequencesSaveWhatTheyHold()
        {
            RunSequences<SerializableDictionary<SavedEntry, int>, SavedEntry>(
                () => new SerializableDictionary<SavedEntry, int>(),
                () => new Dictionary<SavedEntry, int>(),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                tracksAdditions: true
            );
        }

        [Test]
        public void SortedDictionarySequencesSaveWhatTheyHold()
        {
            RunSequences<SerializableSortedDictionary<SavedEntry, int>, SavedEntry>(
                () => new SerializableSortedDictionary<SavedEntry, int>(),
                () => new SortedDictionary<SavedEntry, int>(),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                tracksAdditions: false
            );
        }

        [Test]
        public void DictionarySequencesWithStorageEditsSaveWhatTheyHold()
        {
            RunSequences<SerializableDictionary<SavedEntry, int>, SavedEntry>(
                () => new SerializableDictionary<SavedEntry, int>(),
                () => new Dictionary<SavedEntry, int>(),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                tracksAdditions: true,
                storageOf: dictionary => dictionary._dictionary,
                rename: (entry, name) => entry.name = name
            );
        }

        [Test]
        public void SortedDictionarySequencesWithStorageEditsSaveWhatTheyHold()
        {
            RunSequences<SerializableSortedDictionary<SavedEntry, int>, SavedEntry>(
                () => new SerializableSortedDictionary<SavedEntry, int>(),
                () => new SortedDictionary<SavedEntry, int>(),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                SavedEntry.Create,
                entry => entry.name,
                StringComparison.Ordinal,
                tracksAdditions: false,
                storageOf: dictionary => dictionary._dictionary,
                rename: (entry, name) => entry.name = name
            );
        }

        [Test]
        public void IgnoreCaseDictionarySequencesSaveWhatTheyHold()
        {
            RunSequences<SerializableDictionary<string, int>, string>(
                () =>
                    new SerializableDictionary<string, int>(
                        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    ),
                () => new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                (name, revision) => revision % 2 == 0 ? name : name.ToUpperInvariant(),
                entry => entry,
                StringComparison.OrdinalIgnoreCase,
                tracksAdditions: true
            );
        }

        [Test]
        public void IgnoreCaseSortedDictionarySequencesSaveWhatTheyHold()
        {
            RunSequences<SerializableSortedDictionary<string, int>, string>(
                () =>
                    new SerializableSortedDictionary<string, int>(
                        new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase)
                    ),
                () => new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase),
                dictionary => dictionary.SerializedKeys,
                dictionary => dictionary.SerializedValues,
                (name, revision) => revision % 2 == 0 ? name : name.ToUpperInvariant(),
                entry => entry,
                StringComparison.OrdinalIgnoreCase,
                tracksAdditions: false
            );
        }

        /* Its saved values name the saved key at the same position. */
        private sealed class KeyedValueDictionary : SerializableDictionaryBase<string, int, string>
        {
            protected override void SetValue(string[] cache, int index, int value)
            {
                cache[index] = $"{SerializedKeys[index]}={value}";
            }

            protected override int GetValue(string[] cache, int index)
            {
                return int.Parse(cache[index].Split('=')[1], CultureInfo.InvariantCulture);
            }
        }

        /* Its saved values name the saved key at the same position. */
        private sealed class KeyedValueSortedDictionary
            : SerializableSortedDictionaryBase<string, int, string>
        {
            protected override void SetValue(string[] cache, int index, int value)
            {
                cache[index] = $"{SerializedKeys[index]}={value}";
            }

            protected override int GetValue(string[] cache, int index)
            {
                return int.Parse(cache[index].Split('=')[1], CultureInfo.InvariantCulture);
            }
        }
    }
}
