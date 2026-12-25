// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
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
            Assert.AreEqual(9, quests.SerializedKeys[0].Revision);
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
            Assert.AreEqual(9, quests.SerializedKeys[0].Revision);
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

        [Test]
        public void AddingAndRemovingDoesNotGrowTheAdditionHistory()
        {
            SerializableDictionary<string, int> scores = new(
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            );
            for (int index = 0; index < 5000; ++index)
            {
                scores["key"] = index;
                scores.Remove("KEY");
            }

            Assert.AreEqual(0, scores.Count);
            Assert.Less(scores._newKeysOrder.Count, 100);
        }

        [Test]
        public void RemovingEveryUnsavedKeyReleasesTheAdditionHistory()
        {
            SerializableDictionary<int, int> scores = new();
            for (int index = 0; index < 5000; ++index)
            {
                scores.Add(index, index);
            }

            for (int index = 4999; 0 <= index; --index)
            {
                Assert.IsTrue(scores.Remove(index));
            }

            Assert.Less(scores._newKeysOrder.Count, 100);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void SavingAnUnchangedDictionaryDoesNotAllocate(bool sorted)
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
            Assert.AreEqual(0, ThreadAllocationCounter.MinimumAllocatedBytes(save));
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
                entry => entry.Name,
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
                entry => entry.Name,
                StringComparison.Ordinal,
                tracksAdditions: false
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

        private static void RunSequences<TDictionary, TKey>(
            Func<TDictionary> create,
            Func<IDictionary<TKey, int>> createReference,
            Func<TDictionary, TKey[]> keysOf,
            Func<TDictionary, int[]> valuesOf,
            Func<string, int, TKey> createKey,
            Func<TKey, string> nameOf,
            StringComparison comparison,
            bool tracksAdditions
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
                    switch (random.Next(12))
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
    }
}
