// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Portions of this file are adapted from Unity-Serializable-Dictionary by JDSherbert, MIT License,
// https://github.com/JDSherbert/Unity-Serializable-Dictionary. The design of those portions is the
// original author's. See docs/project/third-party-notices.md.

namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
    using WallstopStudios.UnityHelpers.Utils;
#if !WALLSTOP_PROTO_ONLY
    using System.IO;
    using ProtoBuf;
    using WallstopStudios.UnityHelpers.Core.Serialization;
#endif

#if UNITY_EDITOR
    using UnityEditor;
#endif

    /// <summary>
    /// Lets the Inspector ask a dictionary whether its values live in the boxed array, which is the
    /// only way to tell "the boxed array is empty because this shape does not use it" from "the boxed
    /// array is empty because nothing has been added yet".
    /// </summary>
    /// <remarks>
    /// Unity declares the boxed array on EVERY dictionary -- a <c>[SerializeField]</c> cannot be
    /// conditional -- so the drawer sees a resolvable, empty property for both cases and cannot
    /// distinguish them from <c>SerializedProperty</c> alone. Implemented by both
    /// the unsorted and the sorted base, which do not share a class hierarchy.
    /// </remarks>
    internal interface ISerializableDictionaryBoxedValues
    {
        bool UsesBoxedValues { get; }
    }

    /// <summary>
    /// Provides the shared infrastructure for Unity-friendly serializable dictionary implementations.
    /// Manages the synchronized key and value arrays that Unity, ProtoBuf, and JSON rely on,
    /// while exposing a runtime dictionary for fast lookups and mutations.
    /// Derive from the generic base to create strongly typed dictionaries that stay editable in the inspector.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// public sealed class WeaponDefinition
    /// {
    ///     public string DisplayName;
    /// }
    ///
    /// [Serializable]
    /// public sealed class WeaponDefinitionCache : SerializableDictionary.Cache<WeaponDefinition>
    /// {
    /// }
    /// [Serializable]
    /// public sealed class WeaponDictionary
    ///     : SerializableDictionaryBase<int, WeaponDefinition, WeaponDefinitionCache>
    /// {
    ///     protected override WeaponDefinition GetValue(WeaponDefinitionCache[] cache, int index)
    ///     {
    ///         return cache[index].Data;
    ///     }
    ///     protected override void SetValue(WeaponDefinitionCache[] cache, int index, WeaponDefinition value)
    ///     {
    ///         cache[index] = new WeaponDefinitionCache { Data = value };
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    [Serializable]
    public abstract class SerializableDictionaryBase
    {
        /// <summary>
        /// Produces a JSON string that mirrors the serialized key and value arrays, which is useful for debugging.
        /// </summary>
        /// <returns>A JSON representation of the dictionary contents.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilityLookup = new AbilityDictionary();
        /// abilityLookup["Dash"] = dashDefinition;
        /// string preview = abilityLookup.ToString();
        /// Debug.Log(preview);
        /// ]]></code>
        /// </example>
        public override string ToString()
        {
            return this.ToJson();
        }

        internal abstract void EditorAfterDeserialize();

        /// <summary>
        /// Rebuilds the runtime dictionary from the managed key/value arrays the CALLER has just
        /// written, rather than from whatever Unity last serialized.
        /// </summary>
        /// <remarks>
        /// The two differ only for a value type whose values live in the boxed array: there,
        /// <see cref="EditorAfterDeserialize"/> must refill the values array from the boxed one,
        /// while a caller that has just populated the values array itself needs that refill
        /// skipped or its write is overwritten by a copy that is stale until the next serialize.
        /// </remarks>
        internal abstract void EditorAfterDeserializeFromManagedArrays();

        /// <summary>
        /// Syncs the runtime dictionary state to the serialized arrays (_keys and _values).
        /// This is the inverse of EditorAfterDeserialize - it writes runtime state to serialized state.
        /// Used by editor code when directly modifying the dictionary and needing to persist changes.
        /// </summary>
        internal abstract void EditorSyncSerializedArrays();

#if !WALLSTOP_PROTO_ONLY
        [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
        protected internal class Dictionary<TKey, TValue>
            : System.Collections.Generic.Dictionary<TKey, TValue>
        {
#if !WALLSTOP_PROTO_ONLY
            static Dictionary()
            {
                ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer<
                    Dictionary<TKey, TValue>,
                    TKey,
                    TValue
                >(() => new Dictionary<TKey, TValue>());
            }
#endif

            /// <summary>
            /// Creates an empty runtime dictionary that uses the default equality comparer.
            /// </summary>
            /// <example>
            /// <code><![CDATA[
            /// protected sealed class AbilityDictionary
            ///     : SerializableDictionaryBase<string, AbilityDefinition, AbilityCache>
            /// {
            ///     public AbilityDictionary()
            ///         : base(new Dictionary<string, AbilityDefinition>())
            ///     {
            ///     }
            /// }
            /// ]]></code>
            /// </example>
            public Dictionary() { }

            /// <summary>
            /// Creates an empty runtime dictionary keyed by the given comparer.
            /// </summary>
            /// <param name="comparer">The comparer that decides which keys are the same.</param>
            /// <remarks>
            /// This type shadows <see cref="System.Collections.Generic.Dictionary{TKey, TValue}"/>
            /// inside every subclass, so without this overload the documented way to seed a comparer --
            /// <c>base(new Dictionary&lt;string, T&gt;(StringComparer.OrdinalIgnoreCase))</c> -- did not
            /// compile there at all.
            /// </remarks>
            /// <example>
            /// <code><![CDATA[
            /// public AbilityDictionary()
            ///     : base(new Dictionary<string, AbilityDefinition>(StringComparer.OrdinalIgnoreCase))
            /// {
            /// }
            /// ]]></code>
            /// </example>
            public Dictionary(IEqualityComparer<TKey> comparer)
                : base(comparer) { }

            /// <summary>
            /// Creates a runtime dictionary pre-populated with entries from another dictionary.
            /// </summary>
            /// <param name="dictionary">The source collection to copy.</param>
            /// <example>
            /// <code><![CDATA[
            /// IDictionary<string, AbilityDefinition> seed = new Dictionary<string, AbilityDefinition>();
            /// Dictionary<string, AbilityDefinition> runtimeDictionary =
            ///     new Dictionary<string, AbilityDefinition>(seed);
            /// ]]></code>
            /// </example>
            public Dictionary(IDictionary<TKey, TValue> dictionary)
                : base(dictionary) { }

            /// <summary>
            /// Creates a runtime dictionary pre-populated from another dictionary and keyed by the
            /// given comparer.
            /// </summary>
            /// <param name="dictionary">The source collection to copy.</param>
            /// <param name="comparer">The comparer to key the copy by.</param>
            /// <remarks>
            /// The copy constructor above cannot carry a comparer: the framework overload it forwards
            /// to substitutes the default one, so a case-insensitive source produced a case-sensitive
            /// copy.
            /// </remarks>
            public Dictionary(
                IDictionary<TKey, TValue> dictionary,
                IEqualityComparer<TKey> comparer
            )
                : base(dictionary, comparer) { }

            /// <summary>
            /// Rehydrates the dictionary from a <see cref="SerializationInfo"/> payload.
            /// </summary>
            /// <param name="serializationInfo">Serialized data describing the dictionary.</param>
            /// <param name="streamingContext">Context about the serialization source or destination.</param>
            /// <example>
            /// <code><![CDATA[
            /// SerializationInfo info = new SerializationInfo(typeof(Dictionary<string, AbilityDefinition>), new FormatterConverter());
            /// StreamingContext context = new StreamingContext(StreamingContextStates.File);
            /// Dictionary<string, AbilityDefinition> runtimeDictionary = new Dictionary<string, AbilityDefinition>(info, context);
            /// ]]></code>
            /// </example>
            public Dictionary(
                SerializationInfo serializationInfo,
                StreamingContext streamingContext
            )
                : base(serializationInfo, streamingContext) { }
        }

        [Serializable]
        public abstract class Cache { }
    }

    /// <summary>
    /// Shared implementation for Unity serializable dictionaries that keeps serialized key/value arrays synchronized with the runtime <see cref="Dictionary{TKey,TValue}"/>.
    /// Override <see cref="SetValue"/> and <see cref="GetValue"/> to control how values move between serialized caches and the live map.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// public sealed class AbilityDefinition : ScriptableObject
    /// {
    ///     public string Id;
    /// }
    ///
    /// [Serializable]
    /// public sealed class AbilityCache : SerializableDictionary.Cache<AbilityDefinition>
    /// {
    /// }
    ///
    /// [Serializable]
    /// public sealed class AbilityDictionary
    ///     : SerializableDictionaryBase<string, AbilityDefinition, AbilityCache>
    /// {
    ///     public AbilityDictionary()
    ///         : base(new Dictionary<string, AbilityDefinition>(StringComparer.OrdinalIgnoreCase))
    ///     {
    ///     }
    ///
    ///     protected override AbilityDefinition GetValue(AbilityCache[] cache, int index)
    ///     {
    ///         return cache[index].Data;
    ///     }
    ///
    ///     protected override void SetValue(AbilityCache[] cache, int index, AbilityDefinition value)
    ///     {
    ///         cache[index] = new AbilityCache { Data = value };
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    /// <typeparam name="TKey">Dictionary key type.</typeparam>
    /// <typeparam name="TValue">Dictionary value type.</typeparam>
    /// <typeparam name="TValueCache">Serialized value cache type.</typeparam>
    [Serializable]
#pragma warning disable WPROTO030 // Served through SerializableDictionaryProtoWrapper.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(IgnoreListHandling = true)]
#endif
#pragma warning restore WPROTO030
    public abstract class SerializableDictionaryBase<TKey, TValue, TValueCache>
        : SerializableDictionaryBase,
            IDictionary<TKey, TValue>,
            IDictionary,
            ISerializationCallbackReceiver,
            IDeserializationCallback,
            ISerializable,
            IReadOnlyDictionary<TKey, TValue>,
            ISerializableDictionaryBoxedValues
    {
        /// <summary>
        /// Whether Unity refuses <c>TValueCache[]</c> in a way that boxing each element repairs.
        /// </summary>
        /// <remarks>
        /// Exactly the two shapes Unity drops for nesting: an array element type, and
        /// <see cref="List{T}"/>. Other unserializable value types -- interfaces, dictionaries,
        /// classes without <see cref="SerializableAttribute"/> -- are not repaired by boxing either,
        /// because the box's own field would be just as unserializable, so they must keep reporting
        /// the Inspector error rather than silently switching to a field that stores nothing.
        /// </remarks>
        private static readonly bool RequiresBoxedValues =
            IsCollectionUnityRefusesToNest(typeof(TValueCache))
            && !IsCollectionUnityRefusesToNest(NestedElementType(typeof(TValueCache)));

        protected internal bool PreserveSerializedEntries => _preserveSerializedEntries;

        protected internal bool HasDuplicatesOrNulls => _hasDuplicatesOrNulls;

        protected internal TKey[] SerializedKeys => _keys;

        protected internal TValueCache[] SerializedValues => _values;

        bool ISerializableDictionaryBoxedValues.UsesBoxedValues => RequiresBoxedValues;

#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        [JsonIgnore]
        protected internal Dictionary<TKey, TValue> _dictionary;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1, OverwriteList = true)]
#endif
        protected internal TKey[] _keys;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2, OverwriteList = true)]
#endif
        protected internal TValueCache[] _values;

        /// <summary>
        /// Parallel backing array used only when Unity refuses to serialize <see cref="_values"/>.
        /// </summary>
        /// <remarks>
        /// Unity drops an array whose element type is itself a collection, so a
        /// <c>SerializableDictionary&lt;TKey, List&lt;T&gt;&gt;</c> declares a <c>List&lt;T&gt;[]</c>
        /// that never reaches the asset. Boxing each value in a one-field serializable class makes
        /// the collection a field of a class rather than an array element, which Unity accepts.
        /// This field is <em>populated</em> only for the value types that need it, so every other
        /// dictionary keeps storing its values in <see cref="_values"/> and stays readable by older
        /// package versions. Unity still <em>declares</em> it on every dictionary -- a serialized
        /// field cannot be conditional -- so the format cost is one empty array per dictionary and
        /// nothing else. ProtoBuf and JSON ignore it because both serialize <see cref="_values"/>
        /// directly and neither has the nesting restriction.
        /// </remarks>
        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        [JsonIgnore]
        protected internal SerializableDictionary.Cache<TValueCache>[] _boxedValues;

        [NonSerialized]
        protected internal bool _preserveSerializedEntries;

        [NonSerialized]
        protected internal bool _hasDuplicatesOrNulls;

        /// <summary>
        /// Tracks keys added since the last serialization cycle, in insertion order.
        /// This is used to preserve the order in which entries were added during the next serialization.
        /// </summary>
        [NonSerialized]
        protected internal List<TKey> _newKeysOrder;

        // Takes over from _newKeysOrder when a removal would have to search a long list.
        [NonSerialized]
        private AdditionIndex<TKey> _additionIndex;

        // Counts finished saves, so that a save notices one that a comparer made in the meantime.
        [NonSerialized]
        private int _finishedSaves;

        protected SerializableDictionaryBase()
        {
            _dictionary = new Dictionary<TKey, TValue>();
        }

        /// <remarks>
        /// The comparer travels with the entries. <c>new Dictionary&lt;TKey, TValue&gt;(IDictionary)</c>
        /// alone would silently substitute the default comparer, which made the documented way to build
        /// a case-insensitive serializable dictionary - seeding it with
        /// <c>new Dictionary&lt;string, T&gt;(StringComparer.OrdinalIgnoreCase)</c> - do nothing at all.
        /// </remarks>
        protected SerializableDictionaryBase(IDictionary<TKey, TValue> dictionary)
        {
            _dictionary = dictionary is System.Collections.Generic.Dictionary<TKey, TValue> concrete
                ? new Dictionary<TKey, TValue>(concrete, concrete.Comparer)
                : new Dictionary<TKey, TValue>(dictionary);
        }

        protected SerializableDictionaryBase(
            SerializationInfo serializationInfo,
            StreamingContext streamingContext
        )
        {
            _dictionary = new Dictionary<TKey, TValue>(serializationInfo, streamingContext);
        }

        private static bool IsCollectionUnityRefusesToNest(Type type)
        {
            return type != null
                && (
                    type.IsArray
                    || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
                );
        }

        private static Type NestedElementType(Type collectionType)
        {
            if (collectionType.IsArray)
            {
                return collectionType.GetElementType();
            }

            Type[] arguments = collectionType.IsGenericType
                ? collectionType.GetGenericArguments()
                : Array.Empty<Type>();
            return arguments.Length == 1 ? arguments[0] : null;
        }

        private static void LogNullReferenceSkip(string component, int index)
        {
#if UNITY_EDITOR
            if (!EditorShouldLog())
            {
                return;
            }
#endif

            Debug.LogWarning(
                $"SerializableDictionary<{typeof(TKey).FullName}, {typeof(TValue).FullName}> skipped serialized entry at index {index} because the {component} reference was null."
            );
        }

        /// <summary>
        /// Rebuilds the runtime dictionary from the serialized key/value arrays after Unity or ProtoBuf deserialization.
        /// </summary>
        /// <remarks>
        /// Invoked automatically by Unity; call it manually only when deserializing outside of Unity's pipeline.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// dictionary.OnAfterDeserialize();
        /// IReadOnlyDictionary<TKey, TValue> restored = dictionary;
        /// ]]></code>
        /// </example>
        public void OnAfterDeserialize()
        {
            OnAfterDeserializeInternal(suppressWarnings: false, rehydrateBoxedValues: true);
        }

        internal override void EditorAfterDeserialize()
        {
            // Collection-valued dictionaries restore the boxed array, so refill values before rebuilding.
            OnAfterDeserializeInternal(suppressWarnings: true, rehydrateBoxedValues: true);
        }

        internal override void EditorAfterDeserializeFromManagedArrays()
        {
            // Inspector edits already updated values; rehydrating from the stale boxed array would discard them.
            OnAfterDeserializeInternal(suppressWarnings: true, rehydrateBoxedValues: false);
        }

        internal override void EditorSyncSerializedArrays()
        {
            _preserveSerializedEntries = false;
            OnBeforeSerialize();
        }

        private void OnAfterDeserializeInternal(bool suppressWarnings, bool rehydrateBoxedValues)
        {
            ClearAdditions();
            if (rehydrateBoxedValues)
            {
                RehydrateValuesFromBoxedCache();
            }

            bool keysAndValuesPresent =
                _keys != null && _values != null && _keys.Length == _values.Length;

            if (!keysAndValuesPresent)
            {
                _keys = null;
                _values = null;
                _boxedValues = null;
                _preserveSerializedEntries = false;
                _hasDuplicatesOrNulls = false;
                return;
            }

            _dictionary.Clear();
            // Duplicate detection must use the dictionary comparer or entries can disappear silently.
            HashSet<TKey> observedKeys = new(_dictionary.Comparer);
            bool hasDuplicateKeys = false;
            bool encounteredNullReference = false;
            bool keySupportsNullCheck =
                !ObjectsTypeTraits<TKey>.IsValueType || ObjectsTypeTraits<TKey>.IsUnityObject;
            int length = _keys.Length;

            for (int index = 0; index < length; ++index)
            {
                TKey key = _keys[index];
                TValue value = GetValue(_values, index);

                if (keySupportsNullCheck && ReferenceEquals(key, null))
                {
                    encounteredNullReference = true;
                    if (!suppressWarnings)
                    {
                        LogNullReferenceSkip("key", index);
                    }
                    continue;
                }

                if (!hasDuplicateKeys && !observedKeys.Add(key))
                {
                    hasDuplicateKeys = true;
                }

                _dictionary[key] = value;
            }

            // Preserve Inspector order across reloads; only runtime mutations invalidate it.
            _preserveSerializedEntries = true;

            _hasDuplicatesOrNulls = hasDuplicateKeys || encounteredNullReference;
        }

#if UNITY_EDITOR
        private static bool EditorShouldLog()
        {
            try
            {
                return EditorApplication.isPlayingOrWillChangePlaymode;
            }
            catch (UnityException)
            {
                return false;
            }
        }
#endif

        public ICollection<TKey> Keys => _dictionary.Keys;

        public ICollection<TValue> Values => _dictionary.Values;

        public int Count => _dictionary.Count;

        public bool IsReadOnly => ((IDictionary<TKey, TValue>)_dictionary).IsReadOnly;

        /// <summary>
        /// Gets or sets a value associated with the provided key in the runtime dictionary.
        /// Updates invalidate the serialized cache so Unity and ProtoBuf can pick up the changes.
        /// </summary>
        /// <param name="key">The key of the entry to access.</param>
        /// <returns>The stored value.</returns>
        /// <exception cref="KeyNotFoundException">Thrown when the key is absent.</exception>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilityLookup = new AbilityDictionary();
        /// abilityLookup["Dash"] = dashDefinition;
        /// AbilityDefinition dash = abilityLookup["Dash"];
        /// ]]></code>
        /// </example>
        public TValue this[TKey key]
        {
            get
            {
                if (_dictionary.TryGetValue(key, out TValue value))
                {
                    return value;
                }

                throw new KeyNotFoundException($"No value is stored under {key}.");
            }
            set
            {
                bool isNewKey = !_dictionary.ContainsKey(key);
                _dictionary[key] = value;
                if (isNewKey)
                {
                    TrackNewKey(key);
                }
                MarkSerializationCacheDirty();
            }
        }

        /// <summary>
        /// Indicates whether the non-generic <see cref="IDictionary"/> wrapper has a fixed size (it does not).
        /// </summary>
        public bool IsFixedSize => ((IDictionary)_dictionary).IsFixedSize;

        /// <summary>
        /// Indicates whether access to the dictionary is synchronized (thread-safe).
        /// </summary>
        public bool IsSynchronized => ((IDictionary)_dictionary).IsSynchronized;

        /// <summary>
        /// Provides an object that can be used to synchronize access when required by legacy APIs.
        /// </summary>
        public object SyncRoot => ((IDictionary)_dictionary).SyncRoot;

        /// <summary>
        /// Gets or sets entries through the non-generic <see cref="IDictionary"/> interface.
        /// </summary>
        /// <param name="key">The boxed key.</param>
        /// <returns>The boxed value associated with the key.</returns>
        public object this[object key]
        {
            get => ((IDictionary)_dictionary)[key];
            set
            {
                bool isNewKey = !((IDictionary)_dictionary).Contains(key);
                ((IDictionary)_dictionary)[key] = value;
                if (isNewKey && key is TKey typedKey)
                {
                    TrackNewKey(typedKey);
                }
                MarkSerializationCacheDirty();
            }
        }
        IEnumerable<TValue> IReadOnlyDictionary<TKey, TValue>.Values => Values;

        IEnumerable<TKey> IReadOnlyDictionary<TKey, TValue>.Keys => Keys;

        ICollection IDictionary.Keys => _dictionary.Keys;

        ICollection IDictionary.Values => _dictionary.Values;

        /// <summary>
        /// Packs the runtime dictionary contents into the serialized key/value arrays prior to Unity or ProtoBuf serialization.
        /// </summary>
        /// <remarks>
        /// <para>
        /// When a serialized array already exists from a previous deserialization, this method preserves its
        /// order while synchronizing with the runtime dictionary. This ensures that the user-defined order of elements
        /// as shown in the Unity inspector is maintained across domain reloads and serialization cycles.
        /// </para>
        /// <para>
        /// The synchronization process:
        /// <list type="bullet">
        /// <item><description>Existing entries: Kept in their original order if still in the dictionary</description></item>
        /// <item><description>Removed entries: Filtered out from the arrays</description></item>
        /// <item><description>New entries: Appended to the end of the arrays in insertion order</description></item>
        /// </list>
        /// </para>
        /// </remarks>
        /// <example>
        /// <code>
        /// dictionary.OnBeforeSerialize();
        /// var keys = dictionary.SerializedKeys;
        /// </code>
        /// </example>
        public void OnBeforeSerialize()
        {
            OnBeforeSerializeCore();
            MirrorValuesToBoxedCache();
        }

        /// <summary>
        /// Replaces this dictionary's contents with another dictionary.
        /// </summary>
        /// <param name="dictionary">Source dictionary.</param>
        public void CopyFrom(IDictionary<TKey, TValue> dictionary)
        {
            _dictionary ??= new Dictionary<TKey, TValue>();
            _dictionary.Clear();
            foreach (
                KeyValuePair<TKey, TValue> pair in dictionary.AsValueDictionaryEnumerableRequired()
            )
            {
                _dictionary[pair.Key] = pair.Value;
            }

            ClearAdditions();
            _keys = null;
            _values = null;
            _boxedValues = null;
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Creates a new <see cref="global::System.Collections.Generic.Dictionary{TKey, TValue}"/> populated with this dictionary's contents.
        /// </summary>
        /// <returns>A copy of the dictionary's current state.</returns>
        public global::System.Collections.Generic.Dictionary<TKey, TValue> ToDictionary()
        {
            global::System.Collections.Generic.Dictionary<TKey, TValue> copy = new(
                _dictionary,
                _dictionary.Comparer
            );
            return copy;
        }

        /// <summary>
        /// Creates a new array containing all keys in the dictionary's natural iteration order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns keys in the order determined by the underlying <see cref="Dictionary{TKey, TValue}"/>'s iteration order.
        /// This matches the behavior of <see cref="Dictionary{TKey, TValue}.Keys"/> and standard dictionary semantics.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{TKey}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve keys in their user-defined serialization order (as shown in the Unity inspector),
        /// use <see cref="ToPersistedOrderKeysArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all keys in dictionary iteration order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// scores["Alice"] = 100;
        /// scores["Bob"] = 85;
        /// string[] keyArray = scores.ToKeysArray();
        /// ]]></code>
        /// </example>
        public TKey[] ToKeysArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<TKey>();
            }

            TKey[] result = new TKey[count];
            _dictionary.Keys.CopyTo(result, 0);
            return result;
        }

        /// <summary>
        /// Creates a new array containing all keys in their user-defined serialization order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns keys in the order they appear in the serialized backing array, which reflects
        /// the user-defined order from the Unity inspector. This order is preserved across domain
        /// reloads and serialization cycles.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{TKey}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve keys in the dictionary's natural iteration order, use <see cref="ToKeysArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all keys in serialization order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// // After inspector reordering, keys might be in a custom order
        /// string[] keyArray = scores.ToPersistedOrderKeysArray(); // Returns keys in inspector order
        /// ]]></code>
        /// </example>
        public TKey[] ToPersistedOrderKeysArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<TKey>();
            }

            bool arraysValid =
                _preserveSerializedEntries
                && _keys != null
                && _values != null
                && _keys.Length == count;
            if (!arraysValid)
            {
                OnBeforeSerialize();
            }

            TKey[] result = new TKey[count];
            Array.Copy(_keys, result, count);
            return result;
        }

        /// <summary>
        /// Creates a new array containing all values in the dictionary's natural iteration order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns values in the order determined by the underlying <see cref="Dictionary{TKey, TValue}"/>'s iteration order.
        /// The value at index <c>i</c> corresponds to the key at index <c>i</c> from <see cref="ToKeysArray"/>.
        /// This matches the behavior of <see cref="Dictionary{TKey, TValue}.Values"/> and standard dictionary semantics.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{TValue}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve values in their user-defined serialization order (as shown in the Unity inspector),
        /// use <see cref="ToPersistedOrderValuesArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all values in dictionary iteration order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// scores["Alice"] = 100;
        /// scores["Bob"] = 85;
        /// int[] valueArray = scores.ToValuesArray();
        /// ]]></code>
        /// </example>
        public TValue[] ToValuesArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<TValue>();
            }

            TValue[] result = new TValue[count];
            _dictionary.Values.CopyTo(result, 0);
            return result;
        }

        /// <summary>
        /// Creates a new array containing all values in their user-defined serialization order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns values in the order they appear in the serialized backing array, which reflects
        /// the user-defined order from the Unity inspector. Values are aligned with keys - the value
        /// at index <c>i</c> corresponds to the key at index <c>i</c> from <see cref="ToPersistedOrderKeysArray"/>.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{TValue}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve values in the dictionary's natural iteration order, use <see cref="ToValuesArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all values in serialization order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// // After inspector reordering, values are aligned with their persisted key order
        /// int[] valueArray = scores.ToPersistedOrderValuesArray(); // Returns values in inspector order
        /// ]]></code>
        /// </example>
        public TValue[] ToPersistedOrderValuesArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<TValue>();
            }

            bool arraysValid =
                _preserveSerializedEntries
                && _keys != null
                && _values != null
                && _values.Length == count;
            if (!arraysValid)
            {
                OnBeforeSerialize();
            }

            TValue[] result = new TValue[count];
            for (int i = 0; i < count; ++i)
            {
                result[i] = GetValue(_values, i);
            }

            return result;
        }

        /// <summary>
        /// Creates a new array containing all key-value pairs in the dictionary's natural iteration order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns pairs in the order determined by the underlying <see cref="Dictionary{TKey, TValue}"/>'s iteration order.
        /// This matches the behavior of enumerating a <see cref="Dictionary{TKey, TValue}"/> and standard dictionary semantics.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{T}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve key-value pairs in their user-defined serialization order (as shown in the Unity inspector),
        /// use <see cref="ToPersistedOrderArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all key-value pairs in dictionary iteration order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// scores["Alice"] = 100;
        /// scores["Bob"] = 85;
        /// KeyValuePair<string, int>[] pairArray = scores.ToArray();
        /// ]]></code>
        /// </example>
        public KeyValuePair<TKey, TValue>[] ToArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<KeyValuePair<TKey, TValue>>();
            }

            KeyValuePair<TKey, TValue>[] result = new KeyValuePair<TKey, TValue>[count];
            int index = 0;
            foreach (KeyValuePair<TKey, TValue> pair in _dictionary)
            {
                result[index++] = pair;
            }

            return result;
        }

        /// <summary>
        /// Creates a new array containing all key-value pairs in their user-defined serialization order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns pairs in the order they appear in the serialized backing arrays, which reflects
        /// the user-defined order from the Unity inspector. This order is preserved across domain
        /// reloads and serialization cycles.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the dictionary.
        /// For empty dictionaries, <see cref="Array.Empty{T}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve key-value pairs in the dictionary's natural iteration order, use <see cref="ToArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all key-value pairs in serialization order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> scores = new SerializableDictionary<string, int>();
        /// // After inspector reordering, pairs are in a custom order
        /// KeyValuePair<string, int>[] pairArray = scores.ToPersistedOrderArray(); // Returns pairs in inspector order
        /// ]]></code>
        /// </example>
        public KeyValuePair<TKey, TValue>[] ToPersistedOrderArray()
        {
            int count = _dictionary.Count;
            if (count == 0)
            {
                return Array.Empty<KeyValuePair<TKey, TValue>>();
            }

            bool arraysValid =
                _preserveSerializedEntries
                && _keys != null
                && _values != null
                && _keys.Length == count
                && _values.Length == count;
            if (!arraysValid)
            {
                OnBeforeSerialize();
            }

            KeyValuePair<TKey, TValue>[] result = new KeyValuePair<TKey, TValue>[count];
            for (int i = 0; i < count; ++i)
            {
                result[i] = new KeyValuePair<TKey, TValue>(_keys[i], GetValue(_values, i));
            }

            return result;
        }

        /// <summary>
        /// Adds a new key/value pair to the runtime dictionary and marks the serialized cache as dirty so Unity can persist the change.
        /// </summary>
        /// <param name="key">The key to insert.</param>
        /// <param name="value">The value associated with the key.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// abilities.Add("Dash", dashDefinition);
        /// ]]></code>
        /// </example>
        public void Add(TKey key, TValue value)
        {
            _dictionary.Add(key, value);
            TrackNewKey(key);
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Attempts to add a new entry without throwing when the key already exists.
        /// </summary>
        /// <param name="key">The key to insert.</param>
        /// <param name="value">The value associated with the key.</param>
        /// <returns><c>true</c> when the entry was added.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// bool added = abilities.TryAdd("Dash", dashDefinition);
        /// ]]></code>
        /// </example>
        public bool TryAdd(TKey key, TValue value)
        {
            bool added = _dictionary.TryAdd(key, value);
            if (added)
            {
                TrackNewKey(key);
                MarkSerializationCacheDirty();
            }

            return added;
        }

        /// <summary>
        /// Determines whether the runtime dictionary already contains the specified key.
        /// </summary>
        /// <param name="key">The key to locate.</param>
        /// <returns><c>true</c> when the key exists.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// bool hasDash = abilities.ContainsKey("Dash");
        /// ]]></code>
        /// </example>
        public bool ContainsKey(TKey key)
        {
            return _dictionary.ContainsKey(key);
        }

        /// <summary>
        /// Removes an entry by key and invalidates the serialized cache if the key existed.
        /// </summary>
        /// <param name="key">The key to remove.</param>
        /// <returns><c>true</c> when an entry was removed.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// bool removed = abilities.Remove("Dash");
        /// ]]></code>
        /// </example>
        public bool Remove(TKey key)
        {
            bool removed = _dictionary.Remove(key);
            if (removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedKey(key);
            }

            return removed;
        }

        /// <summary>
        /// Removes an entry and outputs the value that was previously stored.
        /// </summary>
        /// <param name="key">The key to remove.</param>
        /// <param name="value">Receives the removed value when successful.</param>
        /// <returns><c>true</c> when the key was found.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// AbilityDefinition removed;
        /// bool removedEntry = abilities.Remove("Dash", out removed);
        /// ]]></code>
        /// </example>
        public bool Remove(TKey key, out TValue value)
        {
            bool removed = _dictionary.Remove(key, out value);
            if (removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedKey(key);
            }

            return removed;
        }

        /// <summary>
        /// Retrieves a value without throwing when the key is missing.
        /// </summary>
        /// <param name="key">The key to locate.</param>
        /// <param name="value">Outputs the located value.</param>
        /// <returns><c>true</c> when the key exists.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// AbilityDefinition dash;
        /// if (abilities.TryGetValue("Dash", out dash))
        /// {
        ///     dash.Activate();
        /// }
        /// ]]></code>
        /// </example>
        public bool TryGetValue(TKey key, out TValue value)
        {
            return _dictionary.TryGetValue(key, out value);
        }

        /// <summary>
        /// Adds a <see cref="KeyValuePair{TKey, TValue}"/> to the dictionary via the <see cref="ICollection{T}"/> interface.
        /// </summary>
        /// <param name="item">The entry to add.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// KeyValuePair<string, AbilityDefinition> entry = new KeyValuePair<string, AbilityDefinition>("Dash", dashDefinition);
        /// abilities.Add(entry);
        /// ]]></code>
        /// </example>
        public void Add(KeyValuePair<TKey, TValue> item)
        {
            ((IDictionary<TKey, TValue>)_dictionary).Add(item);
            TrackNewKey(item.Key);
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Removes all entries from the dictionary and clears the serialized arrays.
        /// </summary>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// abilities.Clear();
        /// ]]></code>
        /// </example>
        public void Clear()
        {
            _dictionary.Clear();
            ClearAdditions();

            _keys = null;
            _values = null;
            _boxedValues = null;
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Determines whether the dictionary contains the provided key/value pair.
        /// </summary>
        /// <param name="item">The entry to look for.</param>
        /// <returns><c>true</c> when both the key and value match.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// KeyValuePair<string, AbilityDefinition> entry = new KeyValuePair<string, AbilityDefinition>("Dash", dashDefinition);
        /// bool present = abilities.Contains(entry);
        /// ]]></code>
        /// </example>
        public bool Contains(KeyValuePair<TKey, TValue> item)
        {
            return ((IDictionary<TKey, TValue>)_dictionary).Contains(item);
        }

        /// <summary>
        /// Copies the contents of the dictionary into the provided array, which is useful when interoperating with legacy APIs.
        /// </summary>
        /// <param name="array">The destination array.</param>
        /// <param name="arrayIndex">The index to start copying into.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// KeyValuePair<string, AbilityDefinition>[] snapshot = new KeyValuePair<string, AbilityDefinition>[abilities.Count];
        /// abilities.CopyTo(snapshot, 0);
        /// ]]></code>
        /// </example>
        public void CopyTo(KeyValuePair<TKey, TValue>[] array, int arrayIndex)
        {
            ((IDictionary<TKey, TValue>)_dictionary).CopyTo(array, arrayIndex);
        }

        /// <summary>
        /// Removes the specified key/value pair only when both components match the stored entry.
        /// </summary>
        /// <param name="item">The entry to remove.</param>
        /// <returns><c>true</c> when the pair existed.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// KeyValuePair<string, AbilityDefinition> entry = new KeyValuePair<string, AbilityDefinition>("Dash", dashDefinition);
        /// bool removed = abilities.Remove(entry);
        /// ]]></code>
        /// </example>
        public bool Remove(KeyValuePair<TKey, TValue> item)
        {
            bool removed = ((IDictionary<TKey, TValue>)_dictionary).Remove(item);
            if (removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedKey(item.Key);
            }

            return removed;
        }

        /// <summary>
        /// Returns a struct enumerator that iterates over key/value pairs without allocations.
        /// </summary>
        /// <returns>An enumerator positioned before the first entry.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// foreach (KeyValuePair<string, AbilityDefinition> entry in abilities)
        /// {
        ///     Debug.Log(entry.Key);
        /// }
        /// ]]></code>
        /// </example>
        public Enumerator GetEnumerator()
        {
            return new Enumerator(_dictionary.GetEnumerator());
        }

        /// <summary>
        /// Adds a boxed key/value pair through the non-generic interface.
        /// </summary>
        /// <param name="key">The boxed key.</param>
        /// <param name="value">The boxed value.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// IDictionary boxed = abilities;
        /// boxed.Add((object)"Dash", dashDefinition);
        /// ]]></code>
        /// </example>
        public void Add(object key, object value)
        {
            ((IDictionary)_dictionary).Add(key, value);
            if (key is TKey typedKey)
            {
                TrackNewKey(typedKey);
            }
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Determines whether the dictionary contains the provided boxed key.
        /// </summary>
        /// <param name="key">The key to locate.</param>
        /// <returns><c>true</c> when the key exists.</returns>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// IDictionary boxed = abilities;
        /// bool hasDash = boxed.Contains((object)"Dash");
        /// ]]></code>
        /// </example>
        public bool Contains(object key)
        {
            return ((IDictionary)_dictionary).Contains(key);
        }

        /// <summary>
        /// Removes a boxed entry and marks the serialized cache as dirty when something is deleted.
        /// </summary>
        /// <param name="key">The boxed key to remove.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// IDictionary boxed = abilities;
        /// boxed.Remove((object)"Dash");
        /// ]]></code>
        /// </example>
        public void Remove(object key)
        {
            IDictionary dictionary = _dictionary;
            bool existed = dictionary.Contains(key);
            dictionary.Remove(key);
            if (existed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedKey((TKey)key);
            }
        }

        /// <summary>
        /// Copies the dictionary contents into a non-generic array, matching <see cref="System.Collections.ICollection.CopyTo(System.Array, int)"/>.
        /// </summary>
        /// <param name="array">The destination array.</param>
        /// <param name="index">The starting index inside <paramref name="array"/>.</param>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// DictionaryEntry[] entries = new DictionaryEntry[abilities.Count];
        /// IDictionary boxed = abilities;
        /// boxed.CopyTo(entries, 0);
        /// ]]></code>
        /// </example>
        public void CopyTo(Array array, int index)
        {
            ((IDictionary)_dictionary).CopyTo(array, index);
        }

        /// <summary>
        /// Completes deserialization after <see cref="SerializationInfo"/> data has been applied.
        /// </summary>
        /// <param name="sender">Reserved for future use.</param>
        public void OnDeserialization(object sender)
        {
            ((IDeserializationCallback)_dictionary).OnDeserialization(sender);
        }

        /// <summary>
        /// Writes the serialized representation of the dictionary into a <see cref="SerializationInfo"/> instance.
        /// </summary>
        /// <param name="info">The serialization store to populate.</param>
        /// <param name="context">Context for the serialization process.</param>
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            _dictionary.GetObjectData(info, context);
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoBeforeSerialization]
#endif
        protected internal void OnProtoBeforeSerialization()
        {
            OnBeforeSerialize();
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterSerialization]
#endif
        protected internal void OnProtoAfterSerialization()
        {
            if (_preserveSerializedEntries)
            {
                return;
            }

            _keys = null;
            _values = null;
            _boxedValues = null;
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterDeserialization]
#endif
        protected internal void OnProtoAfterDeserialization()
        {
            OnAfterDeserializeInternal(suppressWarnings: false, rehydrateBoxedValues: false);
        }

        protected abstract void SetValue(TValueCache[] cache, int index, TValue value);

        protected abstract TValue GetValue(TValueCache[] cache, int index);

        /// <summary>
        /// Restores <see cref="_values"/> from <see cref="_boxedValues"/> when Unity serialized the
        /// boxed field instead. Every later read -- duplicate detection, order-preserving sync,
        /// <see cref="GetValue"/> -- then works against <see cref="_values"/> unchanged.
        /// </summary>
        private void RehydrateValuesFromBoxedCache()
        {
            if (!RequiresBoxedValues || _boxedValues == null)
            {
                return;
            }

            int length = _boxedValues.Length;
            TValueCache[] rehydrated = new TValueCache[length];
            for (int index = 0; index < length; ++index)
            {
                SerializableDictionary.Cache<TValueCache> box = _boxedValues[index];
                rehydrated[index] = box == null ? default : box.Data;
            }

            _values = rehydrated;
        }

        /// <summary>
        /// Copies <see cref="_values"/> into <see cref="_boxedValues"/> so Unity has a field it
        /// will actually write. Boxes are reused in place, so a serialization cycle that changes
        /// no entry allocates nothing.
        /// </summary>
        private void MirrorValuesToBoxedCache()
        {
            if (!RequiresBoxedValues)
            {
                return;
            }

            if (_values == null)
            {
                _boxedValues = null;
                return;
            }

            int length = _values.Length;
            if (_boxedValues == null || _boxedValues.Length != length)
            {
                _boxedValues = new SerializableDictionary.Cache<TValueCache>[length];
            }

            for (int index = 0; index < length; ++index)
            {
                SerializableDictionary.Cache<TValueCache> box = _boxedValues[index];
                if (box == null)
                {
                    box = new SerializableDictionary.Cache<TValueCache>();
                    _boxedValues[index] = box;
                }

                box.Data = _values[index];
            }
        }

        private void OnBeforeSerializeCore()
        {
            bool arraysIntact = _keys != null && _values != null && _keys.Length == _values.Length;

            if (_preserveSerializedEntries && arraysIntact)
            {
                // Keep duplicate and null entries visible so the Inspector can report them.
                if (!_hasDuplicatesOrNulls)
                {
                    SyncSerializedArraysPreservingOrder();
                }

                return;
            }

            if (arraysIntact)
            {
                SyncSerializedArraysPreservingOrder();
                _preserveSerializedEntries = true;
                return;
            }

            int count = _dictionary.Count;
            _keys = new TKey[count];
            _values = new TValueCache[count];
            ++_finishedSaves;

            int index = 0;
            foreach (KeyValuePair<TKey, TValue> pair in _dictionary)
            {
                _keys[index] = pair.Key;
                SetValue(_values, index, pair.Value);
                ++index;
            }

            _preserveSerializedEntries = true;
            ClearAdditions();
        }

        /// <summary>
        /// Saves only the values when the saved keys are the live keys in the same order.
        /// </summary>
        private bool TryRefreshSerializedValues()
        {
            TKey[] savedKeys = _keys;
            TValueCache[] savedValues = _values;
            int count = _dictionary.Count;
            if (count == 0 || savedKeys.Length != count)
            {
                return count == savedKeys.Length;
            }

            if (!SavedEntryOrder.HasIdentity<TKey>(_dictionary.Comparer))
            {
                return false;
            }

            using PooledArray<TValue> liveValuesLease = SystemArrayPool<TValue>.Get(
                count,
                out TValue[] liveValues
            );
            int live = 0;
            foreach (KeyValuePair<TKey, TValue> pair in _dictionary)
            {
                if (!SavedEntryOrder.IsIdentical(savedKeys[live], pair.Key))
                {
                    return false;
                }

                // Equal numbers can differ, as 0 and -0 do.
                savedKeys[live] = pair.Key;
                liveValues[live] = pair.Value;
                ++live;
            }

            for (int index = 0; index < count; ++index)
            {
                SetValue(savedValues, index, liveValues[index]);
            }

            return true;
        }

        /// <summary>
        /// Saves every live entry, keeping the existing order and appending new entries.
        /// </summary>
        private void SyncSerializedArraysPreservingOrder()
        {
            if (TryRefreshSerializedValues())
            {
                ++_finishedSaves;
                ClearAdditions();
                return;
            }

            int finishedSaves = _finishedSaves;
            TKey[] savedKeys = _keys;
            TValueCache[] savedValues = _values;
            int count = _dictionary.Count;
            using PooledArray<TKey> liveKeysLease = SystemArrayPool<TKey>.Get(
                count,
                out TKey[] liveKeys
            );
            using PooledArray<TValue> liveValuesLease = SystemArrayPool<TValue>.Get(
                count,
                out TValue[] liveValues
            );
            using PooledArray<int> orderLease = SystemArrayPool<int>.Get(count, out int[] order);
            int live = 0;
            foreach (KeyValuePair<TKey, TValue> pair in _dictionary)
            {
                liveKeys[live] = pair.Key;
                liveValues[live] = pair.Value;
                ++live;
            }

            ListAdditions();
            bool sameKeys = SavedEntryOrder.Resolve(
                liveKeys,
                count,
                _dictionary.Comparer,
                ordering: null,
                savedKeys,
                _newKeysOrder,
                order
            );

            if (finishedSaves != _finishedSaves)
            {
                // A comparer saved this dictionary, and that save has the newer entries.
                return;
            }

            ++_finishedSaves;
            TKey[] keys = sameKeys ? savedKeys : new TKey[count];
            TValueCache[] values = sameKeys ? savedValues : new TValueCache[count];
            // SetValue can read the key at the same position.
            _keys = keys;
            _values = values;
            for (int index = 0; index < count; ++index)
            {
                int position = order[index];
                keys[index] = liveKeys[position];
                SetValue(values, index, liveValues[position]);
            }

            ClearAdditions();
        }

        /// <summary>
        /// Tracks a newly added key for order preservation during serialization.
        /// </summary>
        private void TrackNewKey(TKey key)
        {
            // The first save uses the order of the dictionary itself.
            if (_keys == null)
            {
                return;
            }

            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.Add(key);
                return;
            }

            _newKeysOrder ??= new List<TKey>();
            _newKeysOrder.Add(key);
        }

        private void ForgetRemovedKey(TKey key)
        {
            if (_dictionary.Count == 0)
            {
                ClearAdditions();
                return;
            }

            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.Remove(key);
                return;
            }

            if (_newKeysOrder == null)
            {
                return;
            }

            IEqualityComparer<TKey> equality = _dictionary.Comparer;
            if (AdditionIndex<TKey>.TryRemoveRecent(_newKeysOrder, key, equality, ordering: null))
            {
                return;
            }

            _additionIndex ??= new AdditionIndex<TKey>();
            _additionIndex.MoveFrom(_newKeysOrder, equality, ordering: null);
            _additionIndex.Remove(key);
        }

        private void ListAdditions()
        {
            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.MoveTo(_newKeysOrder);
            }
        }

        private void ClearAdditions()
        {
            _newKeysOrder?.Clear();
            _additionIndex?.Clear();
        }

        private void MarkSerializationCacheDirty()
        {
            _preserveSerializedEntries = false;
            _hasDuplicatesOrNulls = false;
            // Retain serialized keys and values as the ordering source for the next sync.
        }

        /// <inheritdoc />
        IEnumerator<KeyValuePair<TKey, TValue>> IEnumerable<
            KeyValuePair<TKey, TValue>
        >.GetEnumerator()
        {
            return _dictionary.GetEnumerator();
        }

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator()
        {
            return _dictionary.GetEnumerator();
        }

        /// <inheritdoc />
        IDictionaryEnumerator IDictionary.GetEnumerator()
        {
            return _dictionary.GetEnumerator();
        }

        /// <summary>
        /// Allocation-free enumerator used by <see cref="SerializableDictionaryBase{TKey, TValue, TValueCache}"/>.
        /// </summary>
        /// <example>
        /// <code><![CDATA[
        /// AbilityDictionary abilities = new AbilityDictionary();
        /// SerializableDictionary<string, AbilityDefinition>.Enumerator enumerator = abilities.GetEnumerator();
        /// while (enumerator.MoveNext())
        /// {
        ///     KeyValuePair<string, AbilityDefinition> entry = enumerator.Current;
        /// }
        /// ]]></code>
        /// </example>
        public struct Enumerator
            : IEnumerator<KeyValuePair<TKey, TValue>>,
                global::System.IEquatable<Enumerator>
        {
            public KeyValuePair<TKey, TValue> Current => _enumerator.Current;

            object IEnumerator.Current => _enumerator.Current;

            private Dictionary<TKey, TValue>.Enumerator _enumerator;

            internal Enumerator(Dictionary<TKey, TValue>.Enumerator enumerator)
            {
                _enumerator = enumerator;
            }

            /// <summary>
            /// Advances the enumerator to the next entry.
            /// </summary>
            /// <returns><c>true</c> when another item is available.</returns>
            public bool MoveNext()
            {
                return _enumerator.MoveNext();
            }

            /// <summary>
            /// Disposes of the underlying dictionary enumerator.
            /// </summary>
            public void Dispose()
            {
                _enumerator.Dispose();
            }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(Enumerator other)
            {
                return EqualityComparer<Dictionary<TKey, TValue>.Enumerator>.Default.Equals(
                    _enumerator,
                    other._enumerator
                );
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is Enumerator other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    _enumerator
                );
            }

            /// <summary>
            /// Reset is not supported because Unity serializable dictionaries mirror <see cref="System.Collections.Generic.Dictionary{TKey, TValue}"/> semantics.
            /// </summary>
            void IEnumerator.Reset()
            {
                throw new NotSupportedException("Reset is not supported.");
            }
        }

        internal static class SerializedPropertyNames
        {
            internal const string KeysNameInternal = NameHolder.KeysName;
            internal const string ValuesNameInternal = NameHolder.ValuesName;
            internal const string BoxedValuesNameInternal = NameHolder.BoxedValuesName;

            private sealed class NameHolder : SerializableDictionary<TKey, TValue>
            {
                public const string KeysName = nameof(_keys);
                public const string ValuesName = nameof(_values);
                public const string BoxedValuesName = nameof(_boxedValues);
            }
        }
    }

    /// <summary>
    /// Factory and cache helpers for serializable dictionaries.
    /// </summary>
    public static partial class SerializableDictionary
    {
        [Serializable]
#if !WALLSTOP_PROTO_ONLY
        [ProtoContract]
#endif
        [WProtoContract]
        public partial class Cache<T> : SerializableDictionaryBase.Cache
        {
#if !WALLSTOP_PROTO_ONLY
            [ProtoMember(1)]
#endif
            [WProtoMember(1)]
            public T Data;
        }
    }

    /// <summary>
    /// Unity-friendly dictionary that keeps keys and values serialized for editor, ProtoBuf, and JSON pipelines.
    /// Use this when you need deterministic order, inspector editing, and runtime dictionary semantics without custom wrappers.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// public sealed class LootTable : MonoBehaviour
    /// {
    ///     [SerializeField]
    ///     private SerializableDictionary<string, int> weights = new SerializableDictionary<string, int>();
    ///
    ///     private void Awake()
    ///     {
    ///         weights["Common"] = 80;
    ///         weights["Rare"] = 15;
    ///         weights["Legendary"] = 5;
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    /// <typeparam name="TKey">Dictionary key type.</typeparam>
    /// <typeparam name="TValue">Dictionary value type.</typeparam>
    /// <remarks>Legacy protobuf comparison retains the dictionary map encoding.</remarks>
    [Serializable]
#if !WALLSTOP_PROTO_ONLY
    [ProtoBuf.ProtoContract]
    [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
    public class SerializableDictionary<TKey, TValue>
        : SerializableDictionaryBase<TKey, TValue, TValue>
#if !WALLSTOP_PROTO_ONLY
            ,
            ILegacyProtobufMap
#endif
    {
#if !WALLSTOP_PROTO_ONLY
        static SerializableDictionary()
        {
            ProtoBuf.Meta.RuntimeTypeModel.RegisterCollectionWrapperSerializer(
                new SerializableDictionaryCollectionWrapper<TKey, TValue>()
            );
            ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer<
                SerializableDictionary<TKey, TValue>,
                TKey,
                TValue
            >(() => new SerializableDictionary<TKey, TValue>());
        }
#endif

        /// <summary>
        /// Initializes an empty serializable dictionary whose values can be written directly to Unity serialization.
        /// </summary>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, int> weights = new SerializableDictionary<string, int>();
        /// weights["Common"] = 42;
        /// ]]></code>
        /// </example>
        public SerializableDictionary() { }

        /// <summary>
        /// Initializes the serializable dictionary with items copied from an existing dictionary.
        /// </summary>
        /// <param name="dictionary">The source entries to clone.</param>
        /// <example>
        /// <code><![CDATA[
        /// Dictionary<string, int> seed = new Dictionary<string, int>();
        /// seed["Common"] = 42;
        /// SerializableDictionary<string, int> weights = new SerializableDictionary<string, int>(seed);
        /// ]]></code>
        /// </example>
        public SerializableDictionary(IDictionary<TKey, TValue> dictionary)
            : base(dictionary) { }

        /// <summary>
        /// Deserialization constructor used by <see cref="ISerializable"/> pipelines.
        /// </summary>
        /// <param name="serializationInfo">Serialized key/value data.</param>
        /// <param name="streamingContext">Information about the serialization source.</param>
        protected SerializableDictionary(
            SerializationInfo serializationInfo,
            StreamingContext streamingContext
        )
            : base(serializationInfo, streamingContext) { }

        protected override TValue GetValue(TValue[] cache, int index)
        {
            return cache[index];
        }

        protected override void SetValue(TValue[] cache, int index, TValue value)
        {
            cache[index] = value;
        }

#if !WALLSTOP_PROTO_ONLY
        bool ILegacyProtobufMap.TrySerialize(Stream destination)
        {
            if (GetType() != typeof(SerializableDictionary<TKey, TValue>))
            {
                return false;
            }

            LegacyProtoComparerSerializer.SerializeMap<Dictionary<TKey, TValue>, TKey, TValue>(
                destination,
                _dictionary
            );
            return true;
        }
#endif
    }

    internal static class SerializableDictionarySerializedPropertyNames
    {
        internal const string Keys = SerializableDictionary<int, int>
            .SerializedPropertyNames
            .KeysNameInternal;

        internal const string Values = SerializableDictionary<int, int>
            .SerializedPropertyNames
            .ValuesNameInternal;

        internal const string BoxedValues = SerializableDictionary<int, int>
            .SerializedPropertyNames
            .BoxedValuesNameInternal;

        internal const string BoxedValueData = nameof(SerializableDictionary.Cache<int>.Data);
    }

    /// <summary>
    /// Serializable dictionary that stores value data inside cache objects so complex or non-serializable runtime types can participate in Unity serialization.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// [Serializable]
    /// public sealed class ComplexValue
    /// {
    ///     public int Score;
    /// }
    ///
    /// [Serializable]
    /// public sealed class ComplexValueCache : SerializableDictionary.Cache<ComplexValue>
    /// {
    /// }
    ///
    /// [Serializable]
    /// public sealed class ComplexValueDictionary
    ///     : SerializableDictionary<string, ComplexValue, ComplexValueCache>
    /// {
    /// }
    /// ]]></code>
    /// </example>
    /// <typeparam name="TKey">Dictionary key type.</typeparam>
    /// <typeparam name="TValue">Dictionary value type.</typeparam>
    /// <typeparam name="TValueCache">Serialized value cache type.</typeparam>
    /// <remarks>Legacy protobuf comparison retains the dictionary map encoding.</remarks>
    [Serializable]
#if !WALLSTOP_PROTO_ONLY
    [ProtoBuf.ProtoContract]
    [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
    public class SerializableDictionary<TKey, TValue, TValueCache>
        : SerializableDictionaryBase<TKey, TValue, TValueCache>
#if !WALLSTOP_PROTO_ONLY
            ,
            ILegacyProtobufMap
#endif
        where TValueCache : SerializableDictionary.Cache<TValue>, new()
    {
#if !WALLSTOP_PROTO_ONLY
        static SerializableDictionary()
        {
            ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer<
                SerializableDictionary<TKey, TValue, TValueCache>,
                TKey,
                TValue
            >(() => new SerializableDictionary<TKey, TValue, TValueCache>());
        }
#endif

        /// <summary>
        /// Initializes an empty serializable dictionary whose values are stored in cache objects.
        /// </summary>
        /// <example>
        /// <code><![CDATA[
        /// SerializableDictionary<string, ComplexValue, ComplexValueCache> cache =
        ///     new SerializableDictionary<string, ComplexValue, ComplexValueCache>();
        /// ]]></code>
        /// </example>
        public SerializableDictionary() { }

        /// <summary>
        /// Initializes the dictionary with entries copied from an existing runtime dictionary.
        /// </summary>
        /// <param name="dictionary">Entries to seed the serializable dictionary with.</param>
        /// <example>
        /// <code><![CDATA[
        /// Dictionary<string, ComplexValue> seed = new Dictionary<string, ComplexValue>();
        /// SerializableDictionary<string, ComplexValue, ComplexValueCache> cache =
        ///     new SerializableDictionary<string, ComplexValue, ComplexValueCache>(seed);
        /// ]]></code>
        /// </example>
        public SerializableDictionary(IDictionary<TKey, TValue> dictionary)
            : base(dictionary) { }

        /// <summary>
        /// Deserialization constructor required by the <see cref="ISerializable"/> contract.
        /// </summary>
        /// <param name="serializationInfo">Serialized representation of the dictionary.</param>
        /// <param name="streamingContext">Context describing the serialization environment.</param>
        protected SerializableDictionary(
            SerializationInfo serializationInfo,
            StreamingContext streamingContext
        )
            : base(serializationInfo, streamingContext) { }

        protected override TValue GetValue(TValueCache[] cache, int index)
        {
            return cache[index].Data;
        }

        protected override void SetValue(TValueCache[] cache, int index, TValue value)
        {
            cache[index] = new TValueCache { Data = value };
        }

#if !WALLSTOP_PROTO_ONLY
        bool ILegacyProtobufMap.TrySerialize(Stream destination)
        {
            if (GetType() != typeof(SerializableDictionary<TKey, TValue, TValueCache>))
            {
                return false;
            }

            LegacyProtoComparerSerializer.SerializeMap<Dictionary<TKey, TValue>, TKey, TValue>(
                destination,
                _dictionary
            );
            return true;
        }
#endif
    }
}
