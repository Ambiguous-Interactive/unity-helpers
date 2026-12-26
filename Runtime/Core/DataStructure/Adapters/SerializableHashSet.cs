// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

#if UNITY_EDITOR
    using UnityEditor;
#endif

    internal interface ISerializableSetInspector
    {
        Type ElementType { get; }

        int UniqueCount { get; }

        int SerializedCount { get; }

        bool SupportsSorting { get; }

        bool TryAddElement(object value, out object normalizedValue);

        bool ContainsElement(object value);

        bool RemoveElement(object value);

        void ClearElements();

        Array GetSerializedItemsSnapshot();

        void SetSerializedItemsSnapshot(Array values, bool preserveSerializedEntries);

        void SynchronizeSerializedState();
    }

    internal interface ISerializableSetEditorSync
    {
        void EditorAfterDeserialize();
    }

    /// <summary>
    /// Shared infrastructure for Unity-friendly serialized sets.
    /// Synchronizes the serialized element array with a backing <see cref="ISet{T}"/> so Unity, ProtoBuf, and JSON stay in step with runtime mutations.
    /// Extend this class to build custom set types with specialized equality logic or editor behavior.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// public sealed class CaseInsensitiveTagSet : SerializableSetBase<string, HashSet<string>>
    /// {
    ///     public CaseInsensitiveTagSet()
    ///         : base(new HashSet<string>(StringComparer.OrdinalIgnoreCase))
    ///     {
    ///     }
    ///
    ///     protected override bool TryGetValueCore(string equalValue, out string actualValue)
    ///     {
    ///         foreach (string value in Set)
    ///         {
    ///             if (string.Equals(value, equalValue, StringComparison.OrdinalIgnoreCase))
    ///             {
    ///                 actualValue = value;
    ///                 return true;
    ///             }
    ///         }
    ///
    ///         actualValue = equalValue;
    ///         return false;
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    [Serializable]
#pragma warning disable WPROTO030 // Served through the set root wrappers.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(IgnoreListHandling = true)]
#endif
#pragma warning restore WPROTO030
    public abstract class SerializableSetBase<T, TSet>
        : ISet<T>,
            IReadOnlyCollection<T>,
            ISerializationCallbackReceiver,
            IDeserializationCallback,
            ISerializable,
            ISerializableSetInspector,
            ISerializableSetEditorSync
        where TSet : ISet<T>, new()
    {
        public int Count => _set.Count;

        protected internal bool HasDuplicatesOrNulls => _hasDuplicatesOrNulls;

        /// <summary>
        /// The backing set, for read access from a derived type.
        /// </summary>
        /// <remarks>
        /// <c>TSet</c> is not constrained to a class, so a derived type is free to supply a struct
        /// set. This property returns that struct by value, which means mutating what it hands back
        /// mutates a copy; mutate <see cref="_set"/> directly instead.
        /// </remarks>
        protected TSet Set => _set;

        /// <summary>
        /// The comparer the backing set uses. The serialized-array rebuild dedupes with it, because a
        /// dedupe that disagrees with the set it is rebuilding writes back entries the set holds as one.
        /// </summary>
        protected virtual IEqualityComparer<T> SetComparer => EqualityComparer<T>.Default;

        protected internal T[] SerializedItems => _items;

        protected virtual bool SupportsSorting => false;

        /// <summary>
        /// Gets whether the live storage is the package's own set type.
        /// </summary>
        private protected virtual bool HasOwnStorage => false;

        internal bool PreserveSerializedEntries => _preserveSerializedEntries;

        bool ICollection<T>.IsReadOnly => _set.IsReadOnly;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1, OverwriteList = true)]
#endif
        [JsonInclude]
        protected internal T[] _items;

#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        protected internal TSet _set;

        [NonSerialized]
        protected internal bool _preserveSerializedEntries;

        [NonSerialized]
        protected internal bool _itemsDirty;

        /// <summary>
        /// Tracks items added since the last serialization cycle, in insertion order.
        /// This is used to preserve the order in which items were added during the next serialization.
        /// </summary>
        [NonSerialized]
        protected internal List<T> _newItemsOrder;

        [NonSerialized]
        protected internal bool _hasDuplicatesOrNulls;

        // Takes over from _newItemsOrder when a removal would have to search a long list.
        [NonSerialized]
        private AdditionIndex<T> _additionIndex;

        // Counts finished saves, so that a save notices one that a comparer made in the meantime.
        [NonSerialized]
        private int _finishedSaves;

        /// <summary>
        /// Initializes an empty set. Required for protobuf deserialization.
        /// </summary>
        protected SerializableSetBase()
        {
            _set = new TSet();
        }

        protected SerializableSetBase(TSet set)
        {
            // TSet can be a struct, for which null coalescing does not compile.
            if (set is null)
            {
                throw new ArgumentNullException(nameof(set));
            }

            _set = set;
        }

        protected SerializableSetBase(
            SerializationInfo serializationInfo,
            StreamingContext streamingContext,
            Func<SerializationInfo, StreamingContext, TSet> factory
        )
        {
            if (serializationInfo == null)
            {
                throw new ArgumentNullException(nameof(serializationInfo));
            }

            if (factory == null)
            {
                throw new ArgumentNullException(nameof(factory));
            }

            _set = factory(serializationInfo, streamingContext);
        }

        static SerializableSetBase()
        {
#if !WALLSTOP_PROTO_ONLY
            ProtobufUnityModel.EnsureInitialized();
#endif
        }

        private static bool TryRefreshInOrder<TItems>(T[] saved, TItems items)
            where TItems : struct, IEnumerator<T>
        {
            int index = 0;
            while (items.MoveNext())
            {
                T item = items.Current;
                if (!SavedEntryOrder.IsIdentical(saved[index], item))
                {
                    return false;
                }

                // Equal numbers can differ, as 0 and -0 do.
                saved[index] = item;
                ++index;
            }

            return true;
        }

        private static void LogNullEntrySkip(int index)
        {
#if UNITY_EDITOR
            if (!EditorShouldLog())
            {
                return;
            }
#endif
            Debug.LogWarning(
                $"SerializableSet<{typeof(T).FullName}> skipped serialized entry at index {index} because the value reference was null."
            );
        }

        /// <summary>
        /// Adds an element to the set and updates the serialized cache when the value was not already present.
        /// </summary>
        /// <param name="item">The element to insert.</param>
        /// <returns><c>true</c> when the value was added.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// bool added = abilities.Add("Dash");
        /// ]]></code>
        /// </example>
        public bool Add(T item)
        {
            bool added = _set.Add(item);
            if (added)
            {
                TrackNewItem(item);
                MarkSerializationCacheDirty();
            }

            return added;
        }

        /// <summary>
        /// Adds all values from the provided sequence to the set.
        /// </summary>
        /// <param name="other">Values to union into this set.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// string[] unlocks = new string[] { "Dash", "Grapple" };
        /// abilities.UnionWith(unlocks);
        /// ]]></code>
        /// </example>
        public void UnionWith(IEnumerable<T> other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            foreach (T item in other.AsValueEnumerableRequired())
            {
                if (_set.Add(item))
                {
                    TrackNewItem(item);
                }
            }
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Removes any element that is not contained in the provided sequence.
        /// </summary>
        /// <param name="other">Sequence that defines the intersection.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// string[] allowed = new string[] { "Dash" };
        /// abilities.IntersectWith(allowed);
        /// ]]></code>
        /// </example>
        public void IntersectWith(IEnumerable<T> other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            _set.IntersectWith(other);

            ClearAdditions();
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Removes all elements that appear in the provided sequence.
        /// </summary>
        /// <param name="other">Sequence whose members should be removed.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// string[] deprecated = new string[] { "Dash" };
        /// abilities.ExceptWith(deprecated);
        /// ]]></code>
        /// </example>
        public void ExceptWith(IEnumerable<T> other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            _set.ExceptWith(other);

            ClearAdditions();
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Modifies the set so it contains elements that appear in exactly one of the sequences.
        /// </summary>
        /// <param name="other">Sequence whose elements are compared against the current set.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> first = new SerializableHashSet<string>();
        /// first.Add("Dash");
        /// string[] second = new string[] { "Dash", "Grapple" };
        /// first.SymmetricExceptWith(second);
        /// ]]></code>
        /// </example>
        public void SymmetricExceptWith(IEnumerable<T> other)
        {
            if (other == null)
            {
                throw new ArgumentNullException(nameof(other));
            }

            _set.SymmetricExceptWith(other);

            ClearAdditions();
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Determines whether the set is a subset of the provided sequence.
        /// </summary>
        /// <param name="other">Sequence to compare against.</param>
        /// <returns><c>true</c> when every element exists in the other sequence.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool subset = storyUnlocks.IsSubsetOf(new string[] { "Dash", "DoubleJump" });
        /// ]]></code>
        /// </example>
        public bool IsSubsetOf(IEnumerable<T> other)
        {
            return _set.IsSubsetOf(other);
        }

        /// <summary>
        /// Determines whether the set contains all values found in the provided sequence.
        /// </summary>
        /// <param name="other">Sequence that must be contained in the set.</param>
        /// <returns><c>true</c> when the set is a superset.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool superset = storyUnlocks.IsSupersetOf(new string[] { "Dash" });
        /// ]]></code>
        /// </example>
        public bool IsSupersetOf(IEnumerable<T> other)
        {
            return _set.IsSupersetOf(other);
        }

        /// <summary>
        /// Determines whether the set strictly contains all values from the other sequence and has additional elements.
        /// </summary>
        /// <param name="other">Sequence that must be contained in the set.</param>
        /// <returns><c>true</c> when the set is a proper superset.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool properSuperset = storyUnlocks.IsProperSupersetOf(new string[] { "Dash" });
        /// ]]></code>
        /// </example>
        public bool IsProperSupersetOf(IEnumerable<T> other)
        {
            return _set.IsProperSupersetOf(other);
        }

        /// <summary>
        /// Determines whether the set is strictly contained inside the provided sequence.
        /// </summary>
        /// <param name="other">Sequence that must contain every element plus at least one additional element.</param>
        /// <returns><c>true</c> when the set is a proper subset.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool properSubset = storyUnlocks.IsProperSubsetOf(new string[] { "Dash", "Grapple" });
        /// ]]></code>
        /// </example>
        public bool IsProperSubsetOf(IEnumerable<T> other)
        {
            return _set.IsProperSubsetOf(other);
        }

        /// <summary>
        /// Determines whether the set shares any element with the provided sequence.
        /// </summary>
        /// <param name="other">Sequence to compare to.</param>
        /// <returns><c>true</c> when at least one value is shared.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool overlaps = storyUnlocks.Overlaps(new string[] { "Dash" });
        /// ]]></code>
        /// </example>
        public bool Overlaps(IEnumerable<T> other)
        {
            return _set.Overlaps(other);
        }

        /// <summary>
        /// Determines whether this set and the provided sequence contain the exact same elements.
        /// </summary>
        /// <param name="other">Sequence to compare against.</param>
        /// <returns><c>true</c> when both contain identical members.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool matches = storyUnlocks.SetEquals(new string[] { "Dash", "DoubleJump" });
        /// ]]></code>
        /// </example>
        public bool SetEquals(IEnumerable<T> other)
        {
            return _set.SetEquals(other);
        }

        /// <summary>
        /// Removes every element from the set and clears the serialized cache.
        /// </summary>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// storyUnlocks.Clear();
        /// ]]></code>
        /// </example>
        public void Clear()
        {
            ClearAdditions();
            if (_set.Count == 0)
            {
                return;
            }

            _set.Clear();
            MarkSerializationCacheDirty();
        }

        /// <summary>
        /// Determines whether the set contains the specified element.
        /// </summary>
        /// <param name="item">The element to look up.</param>
        /// <returns><c>true</c> when the element exists.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool hasDash = storyUnlocks.Contains("Dash");
        /// ]]></code>
        /// </example>
        public bool Contains(T item)
        {
            return _set.Contains(item);
        }

        /// <summary>
        /// Retrieves the stored value that compares equal to the supplied value.
        /// </summary>
        /// <param name="equalValue">The candidate value.</param>
        /// <param name="actualValue">Receives the canonical value from the set.</param>
        /// <returns><c>true</c> when a matching element is found.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// string normalized;
        /// bool found = storyUnlocks.TryGetValue("Dash", out normalized);
        /// ]]></code>
        /// </example>
        public bool TryGetValue(T equalValue, out T actualValue)
        {
            if (TryGetValueCore(equalValue, out T resolved))
            {
                actualValue = resolved;
                return true;
            }

            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            foreach (T value in _set)
            {
                if (comparer.Equals(value, equalValue))
                {
                    actualValue = value;
                    return true;
                }
            }

            actualValue = default;
            return false;
        }

        /// <summary>
        /// Creates a new array containing all elements in the set's natural iteration order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns elements in the order determined by the underlying <see cref="HashSet{T}"/>'s iteration order.
        /// This matches the behavior of enumerating a <see cref="HashSet{T}"/> and standard set semantics.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the set.
        /// For empty sets, <see cref="Array.Empty{T}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve elements in their user-defined serialization order (as shown in the Unity inspector),
        /// use <see cref="ToPersistedOrderArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all elements in set iteration order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// abilities.Add("Dash");
        /// abilities.Add("Jump");
        /// string[] abilityArray = abilities.ToArray();
        /// ]]></code>
        /// </example>
        public virtual T[] ToArray()
        {
            int count = _set.Count;
            if (count == 0)
            {
                return Array.Empty<T>();
            }

            T[] result = new T[count];
            _set.CopyTo(result, 0);
            return result;
        }

        /// <summary>
        /// Creates a new array containing all elements in their user-defined serialization order.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Returns elements in the order they appear in the serialized backing array, which reflects
        /// the user-defined order from the Unity inspector. This order is preserved across domain
        /// reloads and serialization cycles.
        /// </para>
        /// <para>
        /// The returned array is always a defensive copy - modifications to it do not affect the set.
        /// For empty sets, <see cref="Array.Empty{T}()"/> is returned.
        /// </para>
        /// <para>
        /// To retrieve elements in the set's natural iteration order, use <see cref="ToArray"/> instead.
        /// </para>
        /// </remarks>
        /// <returns>A new array containing all elements in serialization order.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> abilities = new SerializableHashSet<string>();
        /// // After inspector reordering, elements might be in a custom order
        /// string[] abilityArray = abilities.ToPersistedOrderArray(); // Returns elements in inspector order
        /// ]]></code>
        /// </example>
        public virtual T[] ToPersistedOrderArray()
        {
            int count = _set.Count;
            if (count == 0)
            {
                return Array.Empty<T>();
            }

            if (_items == null || _itemsDirty || _items.Length != count)
            {
                OnBeforeSerialize();
            }

            T[] result = new T[count];
            Array.Copy(_items, result, count);
            return result;
        }

        /// <summary>
        /// Copies the elements into the provided array starting at index zero.
        /// </summary>
        /// <param name="array">Destination array.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// string[] snapshot = new string[storyUnlocks.Count];
        /// storyUnlocks.CopyTo(snapshot);
        /// ]]></code>
        /// </example>
        public void CopyTo(T[] array)
        {
            CopyTo(array, 0);
        }

        /// <summary>
        /// Copies the elements into the provided array starting at the given index.
        /// </summary>
        /// <param name="array">Destination array.</param>
        /// <param name="arrayIndex">Index in <paramref name="array"/> where copying begins.</param>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// string[] snapshot = new string[storyUnlocks.Count + 2];
        /// storyUnlocks.CopyTo(snapshot, 1);
        /// ]]></code>
        /// </example>
        public void CopyTo(T[] array, int arrayIndex)
        {
            _set.CopyTo(array, arrayIndex);
        }

        /// <summary>
        /// Removes a single element from the set and updates the serialized cache.
        /// </summary>
        /// <param name="item">The element to remove.</param>
        /// <returns><c>true</c> when the value existed.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// bool removed = storyUnlocks.Remove("Dash");
        /// ]]></code>
        /// </example>
        public bool Remove(T item)
        {
            bool removed = _set.Remove(item);
            if (removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedItem(item);
            }

            return removed;
        }

        /// <summary>
        /// Removes every element that satisfies the provided predicate.
        /// </summary>
        /// <param name="match">Condition that determines which elements are removed.</param>
        /// <returns>The number of elements removed.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// int removed = storyUnlocks.RemoveWhere(id => id.Contains("Beta"));
        /// ]]></code>
        /// </example>
        public int RemoveWhere(Predicate<T> match)
        {
            if (match == null)
            {
                throw new ArgumentNullException(nameof(match));
            }

            int removed = RemoveWhereInternal(match);
            if (0 < removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedItems();
            }

            return removed;
        }

        /// <summary>
        /// Copies the live set contents into the serialized backing array before Unity or ProtoBuf serialization.
        /// </summary>
        /// <remarks>
        /// <para>
        /// When a serialized array already exists from a previous deserialization, this method preserves its
        /// order while synchronizing with the runtime set. This ensures that the user-defined order of elements
        /// as shown in the Unity inspector is maintained across domain reloads and serialization cycles.
        /// </para>
        /// <para>
        /// The synchronization process:
        /// <list type="bullet">
        /// <item><description>Existing elements: Kept in their original order if still in the set</description></item>
        /// <item><description>Removed elements: Filtered out from the array</description></item>
        /// <item><description>New elements: Appended to the end of the array</description></item>
        /// </list>
        /// </para>
        /// </remarks>
        /// <example>
        /// <code>
        /// hashSet.OnBeforeSerialize();
        /// var snapshot = hashSet.SerializedItems;
        /// </code>
        /// </example>
        public void OnBeforeSerialize()
        {
            if (_preserveSerializedEntries && _items != null && !_itemsDirty)
            {
                // Keep duplicate and null entries visible so the Inspector can report them.
                if (!_hasDuplicatesOrNulls)
                {
                    SyncSerializedItemsPreservingOrder();
                }

                return;
            }

            if (_items != null && _itemsDirty)
            {
                SyncSerializedItemsPreservingOrder();
                _itemsDirty = false;
                _preserveSerializedEntries = true;
                return;
            }

            int count = _set.Count;
            _items = new T[count];
            _set.CopyTo(_items, 0);
            ++_finishedSaves;
            ClearAdditions();
            _preserveSerializedEntries = true;
            _itemsDirty = false;
        }

        /// <summary>
        /// Reconstructs the live set from the serialized array after Unity or ProtoBuf deserialization.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The serialized array represents the user-defined order of elements as they appear in the Unity inspector.
        /// This order is preserved across domain reloads and serialization cycles. The internal set maintains its
        /// natural ordering for efficient operations, but the serialized array always reflects the user's intended order.
        /// </para>
        /// </remarks>
        /// <example>
        /// <code>
        /// hashSet.OnAfterDeserialize();
        /// bool contains = hashSet.Contains(item);
        /// </code>
        /// </example>
        public void OnAfterDeserialize()
        {
            OnAfterDeserializeInternal(suppressWarnings: false);
        }

        /// <summary>
        /// Allows derived types to substitute custom lookup behavior (for example, when values are wrapped).
        /// </summary>
        /// <param name="equalValue">The candidate value.</param>
        /// <param name="actualValue">Receives the resolved value.</param>
        /// <returns><c>true</c> when the derived type resolved a match.</returns>
        /// <example>
        /// <code><![CDATA[
        /// protected override bool TryGetValueCore(string equalValue, out string actualValue)
        /// {
        ///     foreach (string stored in SerializedItems)
        ///     {
        ///         if (string.Equals(stored, equalValue, StringComparison.OrdinalIgnoreCase))
        ///         {
        ///             actualValue = stored;
        ///             return true;
        ///         }
        ///     }
        ///     actualValue = null;
        ///     return false;
        /// }
        /// ]]></code>
        /// </example>
        protected virtual bool TryGetValueCore(T equalValue, out T actualValue)
        {
            actualValue = default;
            return false;
        }

        /// <summary>
        /// Allows derived types to customize how batch removals are handled.
        /// </summary>
        /// <param name="match">The predicate describing which elements to remove.</param>
        /// <returns>The number of removed elements.</returns>
        protected virtual int RemoveWhereInternal(Predicate<T> match)
        {
            using PooledResource<List<T>> bufferResource = Buffers<T>.List.Get(out List<T> buffer);
            foreach (T value in _set)
            {
                if (match(value))
                {
                    buffer.Add(value);
                }
            }

            foreach (T value in buffer)
            {
                _set.Remove(value);
            }

            return buffer.Count;
        }

        /// <summary>
        /// Tracks a newly added item for order preservation during serialization.
        /// </summary>
        private void TrackNewItem(T item)
        {
            // The first save uses the order of the set itself.
            if (_items == null)
            {
                return;
            }

            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.Add(item);
                return;
            }

            _newItemsOrder ??= new List<T>();
            _newItemsOrder.Add(item);
        }

        private void ForgetRemovedItem(T item)
        {
            if (_set.Count == 0)
            {
                ClearAdditions();
                return;
            }

            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.Remove(item);
                return;
            }

            if (_newItemsOrder == null)
            {
                return;
            }

            IEqualityComparer<T> equality = LiveEquality();
            IComparer<T> ordering = LiveOrdering();
            if (AdditionIndex<T>.TryRemoveRecent(_newItemsOrder, item, equality, ordering))
            {
                return;
            }

            _additionIndex ??= new AdditionIndex<T>();
            _additionIndex.MoveFrom(_newItemsOrder, equality, ordering);
            _additionIndex.Remove(item);
        }

        private void ForgetRemovedItems()
        {
            if (_set.Count == 0)
            {
                ClearAdditions();
                return;
            }

            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.RemoveMissing(_set);
                return;
            }

            if (_newItemsOrder == null)
            {
                return;
            }

            int count = _newItemsOrder.Count;
            int kept = 0;
            for (int index = 0; index < count; ++index)
            {
                T item = _newItemsOrder[index];
                // An old null does no harm here, and a comparer may refuse null.
                if (SavedEntryOrder.IsNull(item) || _set.Contains(item))
                {
                    _newItemsOrder[kept] = item;
                    ++kept;
                }
            }

            _newItemsOrder.RemoveRange(kept, count - kept);
        }

        private void ListAdditions()
        {
            if (_additionIndex is { IsActive: true })
            {
                _additionIndex.MoveTo(_newItemsOrder);
            }
        }

        private void ClearAdditions()
        {
            _newItemsOrder?.Clear();
            _additionIndex?.Clear();
        }

        private IEqualityComparer<T> LiveEquality()
        {
            return _set is HashSet<T> hashSet ? hashSet.Comparer : SetComparer;
        }

        private IComparer<T> LiveOrdering()
        {
            // Another storage may enumerate its items in an order of its own.
            return EnumeratesLikeCopyTo() && _set is SortedSet<T> sortedSet
                ? sortedSet.Comparer
                : null;
        }

        /// <summary>
        /// Tests for a storage that cannot have replaced the enumerator of its base type.
        /// </summary>
        private bool EnumeratesLikeCopyTo()
        {
            Type storage = _set.GetType();
            return storage == typeof(HashSet<T>)
                || storage == typeof(SortedSet<T>)
                || HasOwnStorage;
        }

        /// <summary>
        /// Copies at most <paramref name="capacity"/> live items.
        /// </summary>
        /// <returns>The number of copied items.</returns>
        private int CopyLiveItemsTo(T[] live, int capacity)
        {
            if (EnumeratesLikeCopyTo())
            {
                _set.CopyTo(live, 0);
                return capacity;
            }

            // A storage of another kind may not support CopyTo, or may count other items.
            int count = 0;
            foreach (T item in _set)
            {
                if (count == capacity)
                {
                    break;
                }

                live[count] = item;
                ++count;
            }

            return count;
        }

        /// <summary>
        /// Handles the usual save, in which the saved items are the live items in the same order.
        /// </summary>
        private bool TryRefreshSerializedItems()
        {
            T[] saved = _items;
            int count = _set.Count;
            if (count == 0 || saved.Length != count)
            {
                return count == saved.Length;
            }

            if (!EnumeratesLikeCopyTo())
            {
                return false;
            }

            // A sorted set allocates for each walk, so check first that the saved order can be the live order.
            return _set is HashSet<T> hashSet
                ? SavedEntryOrder.HasIdentity<T>(hashSet.Comparer)
                    && TryRefreshInOrder(saved, hashSet.GetEnumerator())
                : _set is SortedSet<T> sortedSet
                    && SavedEntryOrder.HasIdentity<T>(sortedSet.Comparer)
                    && SavedEntryOrder.IsIdentical(saved[0], sortedSet.Min)
                    && TryRefreshInOrder(saved, sortedSet.GetEnumerator());
        }

        /// <summary>
        /// Saves every live item, keeping the existing order and appending new items.
        /// </summary>
        private void SyncSerializedItemsPreservingOrder()
        {
            if (TryRefreshSerializedItems())
            {
                ++_finishedSaves;
                ClearAdditions();
                return;
            }

            int finishedSaves = _finishedSaves;
            T[] saved = _items;
            int capacity = _set.Count;
            using PooledArray<T> liveLease = SystemArrayPool<T>.Get(capacity, out T[] live);
            using PooledArray<int> orderLease = SystemArrayPool<int>.Get(capacity, out int[] order);
            int count = CopyLiveItemsTo(live, capacity);
            ListAdditions();
            bool sameMembers = SavedEntryOrder.Resolve(
                live,
                count,
                LiveEquality(),
                LiveOrdering(),
                saved,
                _newItemsOrder,
                order
            );

            if (finishedSaves != _finishedSaves)
            {
                // A comparer saved this set, and that save has the newer items.
                return;
            }

            T[] items = sameMembers ? saved : new T[count];
            for (int index = 0; index < count; ++index)
            {
                items[index] = live[order[index]];
            }

            _items = items;
            ++_finishedSaves;
            ClearAdditions();
        }

        private void OnAfterDeserializeInternal(bool suppressWarnings)
        {
            ClearAdditions();
            if (_items == null)
            {
                _preserveSerializedEntries = false;
                _itemsDirty = true;
                _set.Clear();
                return;
            }

            _set.Clear();
            bool hasDuplicates = false;
            bool encounteredNullReference = false;
            bool supportsNullCheck =
                !ObjectsTypeTraits<T>.IsValueType || ObjectsTypeTraits<T>.IsUnityObject;
            // Hashing and logging callbacks can rebuild the serialized items.
            for (int index = 0; index < _items.Length; ++index)
            {
                T value = _items[index];
                if (supportsNullCheck && ReferenceEquals(value, null))
                {
                    encounteredNullReference = true;
                    if (!suppressWarnings)
                    {
                        LogNullEntrySkip(index);
                    }
                    continue;
                }

                if (!_set.Add(value) && !hasDuplicates)
                {
                    hasDuplicates = true;
                }
            }

            // Preserve Inspector order across reloads; only runtime mutations invalidate it.
            _preserveSerializedEntries = true;
            _itemsDirty = false;

            _hasDuplicatesOrNulls = hasDuplicates || encounteredNullReference;
        }

        void ICollection<T>.Add(T item)
        {
            Add(item);
        }

        /// <inheritdoc />
        IEnumerator<T> IEnumerable<T>.GetEnumerator()
        {
            return _set.GetEnumerator();
        }

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator()
        {
            return ((IEnumerable)_set).GetEnumerator();
        }

        void ISerializableSetEditorSync.EditorAfterDeserialize()
        {
            OnAfterDeserializeInternal(suppressWarnings: true);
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

        Type ISerializableSetInspector.ElementType => typeof(T);

        int ISerializableSetInspector.UniqueCount => _set.Count;

        int ISerializableSetInspector.SerializedCount => _items?.Length ?? _set.Count;

        bool ISerializableSetInspector.SupportsSorting => SupportsSorting;

        /// <summary>
        /// Completes deserialization after <see cref="SerializationInfo"/> data has been applied.
        /// </summary>
        /// <param name="sender">Reserved for future use.</param>
        public void OnDeserialization(object sender)
        {
            if (_set is IDeserializationCallback callback)
            {
                callback.OnDeserialization(sender);
            }
        }

        /// <summary>
        /// Writes the serialized representation of the set into a <see cref="SerializationInfo"/> instance.
        /// </summary>
        /// <param name="info">The serialization store to populate.</param>
        /// <param name="context">Context for the serialization process.</param>
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            if (_set is ISerializable serializable)
            {
                serializable.GetObjectData(info, context);
            }
        }

        /// <summary>
        /// Returns a JSON string describing the serialized items for quick debugging.
        /// </summary>
        /// <returns>A JSON representation of the set.</returns>
        /// <example>
        /// <code><![CDATA[
        /// SerializableHashSet<string> storyUnlocks = new SerializableHashSet<string>();
        /// string snapshot = storyUnlocks.ToString();
        /// ]]></code>
        /// </example>
        public override string ToString()
        {
            return this.ToJson();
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

            _items = null;
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterDeserialization]
#endif
        protected internal void OnProtoAfterDeserialization()
        {
            // A deserializer can leave the ignored backing set null without running a constructor.
            if (_set is null)
            {
                _set = new TSet();
            }

            if (_items == null)
            {
                T[] rebuiltItems = new T[_set.Count];
                _set.CopyTo(rebuiltItems, 0);
                _items = rebuiltItems;
                _preserveSerializedEntries = true;
                _itemsDirty = false;
            }

            OnAfterDeserialize();
        }

        protected void MarkSerializationCacheDirty()
        {
            _preserveSerializedEntries = false;
            _itemsDirty = true;
            // After mutation the runtime set is authoritative; duplicate diagnostics are recomputed on deserialization.
            _hasDuplicatesOrNulls = false;
            // Retain serialized items as the ordering source for the next sync.
        }

        private bool TryConvertToElement(object value, out T result)
        {
            if (value is T typedValue)
            {
                result = typedValue;
                return true;
            }

            if (value == null)
            {
                if (default(T) == null)
                {
                    result = default;
                    return true;
                }

                result = default;
                return false;
            }

            Type elementType = typeof(T);

            if (elementType.IsInstanceOfType(value))
            {
                result = (T)value;
                return true;
            }

            try
            {
                if (elementType.IsEnum)
                {
                    if (value is string enumName)
                    {
                        result = (T)Enum.Parse(elementType, enumName);
                        return true;
                    }

                    object enumValue = Enum.ToObject(elementType, value);
                    result = (T)enumValue;
                    return true;
                }

                if (value is IConvertible)
                {
                    object converted = Convert.ChangeType(
                        value,
                        elementType,
                        CultureInfo.InvariantCulture
                    );
                    result = (T)converted;
                    return true;
                }
            }
            catch { }

            result = default;
            return false;
        }

        bool ISerializableSetInspector.TryAddElement(object value, out object normalizedValue)
        {
            if (!TryConvertToElement(value, out T converted))
            {
                normalizedValue = default(T);
                return false;
            }

            bool added = _set.Add(converted);
            if (added)
            {
                MarkSerializationCacheDirty();
            }

            normalizedValue = converted;
            return added;
        }

        bool ISerializableSetInspector.ContainsElement(object value)
        {
            if (!TryConvertToElement(value, out T converted))
            {
                return false;
            }

            return _set.Contains(converted);
        }

        bool ISerializableSetInspector.RemoveElement(object value)
        {
            if (!TryConvertToElement(value, out T converted))
            {
                return false;
            }

            bool removed = _set.Remove(converted);
            if (removed)
            {
                MarkSerializationCacheDirty();
                ForgetRemovedItem(converted);
            }

            return removed;
        }

        void ISerializableSetInspector.ClearElements()
        {
            if (_set.Count == 0 && (_items == null || _items.Length == 0))
            {
                return;
            }

            ClearAdditions();
            _set.Clear();
            _items = null;
            _preserveSerializedEntries = false;
        }

        Array ISerializableSetInspector.GetSerializedItemsSnapshot()
        {
            if (_items is { Length: > 0 })
            {
                return (T[])_items.Clone();
            }

            int itemCount = _set.Count;
            if (itemCount == 0)
            {
                return Array.Empty<T>();
            }

            T[] snapshot = new T[itemCount];
            _set.CopyTo(snapshot, 0);
            return snapshot;
        }

        void ISerializableSetInspector.SetSerializedItemsSnapshot(
            Array values,
            bool preserveSerializedEntries
        )
        {
            ClearAdditions();
            if (values == null || values.Length == 0)
            {
                _items = null;
                _preserveSerializedEntries = false;
                _hasDuplicatesOrNulls = false;
                _itemsDirty = false;
                _set.Clear();
                return;
            }

            int length = values.Length;
            T[] convertedItems = new T[length];
            for (int index = 0; index < length; ++index)
            {
                object raw = values.GetValue(index);
                if (!TryConvertToElement(raw, out T converted))
                {
                    converted = default;
                }

                convertedItems[index] = converted;
            }

            _items = convertedItems;
            _preserveSerializedEntries = preserveSerializedEntries;
            _itemsDirty = false;

            bool hasDuplicates = false;
            bool hasNulls = false;
            bool supportsNullCheck =
                !ObjectsTypeTraits<T>.IsValueType || ObjectsTypeTraits<T>.IsUnityObject;
            _set.Clear();
            foreach (T convertedItem in convertedItems)
            {
                if (supportsNullCheck && ReferenceEquals(convertedItem, null))
                {
                    hasNulls = true;
                }
                else if (!_set.Add(convertedItem))
                {
                    hasDuplicates = true;
                }
            }

            _hasDuplicatesOrNulls = hasDuplicates || hasNulls;
        }

        void ISerializableSetInspector.SynchronizeSerializedState()
        {
            OnBeforeSerialize();
        }

        /// <summary>
        /// Unity inspector helper for identifying serialized array property names.
        /// </summary>
        internal static class SerializedPropertyNames
        {
            internal const string ItemsNameInternal = NameHolder.ItemsName;

            private sealed class NameHolder : SerializableHashSet<T>
            {
                public const string ItemsName = nameof(_items);
            }
        }
    }

    /// <summary>
    /// Unity-serializable hash set that keeps elements deduplicated while remaining compatible with ProtoBuf and System.Text.Json.
    /// Perfect for authoring unlock lists, feature flags, and other boolean membership data in the inspector.
    /// </summary>
    /// <example>
    /// <code><![CDATA[
    /// [Serializable]
    /// public sealed class UnlockState : MonoBehaviour
    /// {
    ///     [SerializeField]
    ///     private SerializableHashSet<string> unlockedLevels = new SerializableHashSet<string>();
    ///
    ///     public bool HasUnlocked(string levelId)
    ///     {
    ///         return unlockedLevels.Contains(levelId);
    ///     }
    /// }
    /// ]]></code>
    /// </example>
    [Serializable]
#if !WALLSTOP_PROTO_ONLY
    [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
    public class SerializableHashSet<T> : SerializableSetBase<T, HashSet<T>>
    {
        /// <summary>
        /// Gets the equality comparer used by the underlying hash set.
        /// </summary>
        public IEqualityComparer<T> Comparer => Set.Comparer;

        /// <inheritdoc />
        protected override IEqualityComparer<T> SetComparer => Set.Comparer;

        private protected override bool HasOwnStorage => Set is StorageSet;

#if !WALLSTOP_PROTO_ONLY
        static SerializableHashSet()
        {
            ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer(
                ProtoBuf.Serializers.RepeatedSerializer.CreateEnumerable<
                    SerializableHashSet<T>,
                    T
                >()
            );
        }
#endif

        /// <summary>
        /// Initializes an empty hash set compatible with Unity and ProtoBuf serialization.
        /// </summary>
        public SerializableHashSet()
            : base(new StorageSet()) { }

        /// <summary>
        /// Initializes an empty hash set using the supplied equality comparer.
        /// </summary>
        /// <param name="comparer">Comparer used to evaluate set membership. Defaults to <see cref="EqualityComparer{T}.Default"/> when <c>null</c>.</param>
        public SerializableHashSet(IEqualityComparer<T> comparer)
            : base(new StorageSet(comparer ?? EqualityComparer<T>.Default)) { }

        /// <summary>
        /// Initializes the set with elements copied from the provided collection.
        /// </summary>
        /// <param name="collection">Sequence whose elements are added to the set. <see cref="Array.Empty{T}"/> is used when <c>null</c>.</param>
        public SerializableHashSet(IEnumerable<T> collection)
            : base(new StorageSet(collection ?? Array.Empty<T>(), EqualityComparer<T>.Default)) { }

        /// <summary>
        /// Initializes the set with elements copied from the provided collection and comparer.
        /// </summary>
        /// <param name="collection">Sequence whose elements are added to the set. <see cref="Array.Empty{T}"/> is used when <c>null</c>.</param>
        /// <param name="comparer">Comparer used to evaluate set membership. Defaults to <see cref="EqualityComparer{T}.Default"/> when <c>null</c>.</param>
        public SerializableHashSet(IEnumerable<T> collection, IEqualityComparer<T> comparer)
            : base(
                new StorageSet(
                    collection ?? Array.Empty<T>(),
                    comparer ?? EqualityComparer<T>.Default
                )
            ) { }

        protected SerializableHashSet(SerializationInfo info, StreamingContext context)
            : base(info, context, (serializationInfo, streamingContext) =>
                new StorageSet(serializationInfo, streamingContext)
            ) { }

        /// <summary>
        /// Creates a new <see cref="global::System.Collections.Generic.HashSet{T}"/> populated with this set's contents.
        /// </summary>
        /// <returns>A copy of the hash set's current state.</returns>
        public HashSet<T> ToHashSet()
        {
            HashSet<T> copy = new(Set, Set.Comparer);
            return copy;
        }

        /// <summary>
        /// Returns an enumerator that iterates through the set.
        /// </summary>
        public HashSet<T>.Enumerator GetEnumerator()
        {
            return Set.GetEnumerator();
        }

        /// <summary>
        /// Copies a subset of elements into the provided array starting at the specified index.
        /// </summary>
        /// <param name="array">Destination array that receives items.</param>
        /// <param name="arrayIndex">Zero-based index indicating where copying starts.</param>
        /// <param name="count">Number of elements to copy.</param>
        public void CopyTo(T[] array, int arrayIndex, int count)
        {
            Set.CopyTo(array, arrayIndex, count);
        }

        /// <summary>
        /// Resizes the underlying hash set to remove unused capacity.
        /// </summary>
        public void TrimExcess()
        {
            Set.TrimExcess();
        }

        protected override int RemoveWhereInternal(Predicate<T> match)
        {
            return Set.RemoveWhere(match);
        }

        protected override bool TryGetValueCore(T equalValue, out T actualValue)
        {
            return Set.TryGetValue(equalValue, out actualValue);
        }

        private sealed class StorageSet : HashSet<T>
        {
            /// <summary>
            /// Initializes an empty storage set using the default comparer.
            /// </summary>
            public StorageSet() { }

            /// <summary>
            /// Initializes an empty storage set that uses the provided comparer.
            /// </summary>
            /// <param name="comparer">Comparer passed to <see cref="HashSet{T}"/>.</param>
            public StorageSet(IEqualityComparer<T> comparer)
                : base(comparer) { }

            /// <summary>
            /// Initializes the storage set with the supplied elements and comparer.
            /// </summary>
            /// <param name="collection">Elements to copy into the backing set.</param>
            /// <param name="comparer">Comparer used to determine uniqueness.</param>
            public StorageSet(IEnumerable<T> collection, IEqualityComparer<T> comparer)
                : base(collection, comparer) { }

            /// <summary>
            /// Deserialization constructor used by <see cref="ISerializable"/>.
            /// </summary>
            /// <param name="info">Serialized data describing the set.</param>
            /// <param name="context">Context describing the serialization source.</param>
            public StorageSet(SerializationInfo info, StreamingContext context)
                : base(info, context) { }
        }
    }

    internal static class SerializableHashSetSerializedPropertyNames
    {
        internal const string Items = SerializableHashSet<int>
            .SerializedPropertyNames
            .ItemsNameInternal;
    }
}
