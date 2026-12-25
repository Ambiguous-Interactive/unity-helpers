// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    // Generated wrapper formatters keep collection and wrapper wire formats identical without reflection.

    // Stage hooks in Measure so length prefixes remain correct and pooled state is acquired once.

    /// <summary>
    /// Serializes a <see cref="SerializableHashSet{T}"/> root as its protobuf wrapper.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    public sealed class SerializableHashSetMarshalFormatter<T>
        : IWProtoFormatter<SerializableHashSet<T>>,
            IWProtoConditionalFormatter
    {
        private static SerializableHashSetProtoWrapper<T> Wrap(SerializableHashSet<T> value)
        {
            return new SerializableHashSetProtoWrapper<T> { Items = value.SerializedItems };
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<T>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in SerializableHashSet<T> value)
        {
            value.OnBeforeSerialize();
            return SerializableHashSetProtoWrapper<T>.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in SerializableHashSet<T> value)
        {
            return SerializableHashSetProtoWrapper<T>.WProtoFormatter.Instance.Write(
                ref writer,
                Wrap(value)
            );
        }

        /// <inheritdoc />
        public bool TryRead(ref WProtoReader reader, out SerializableHashSet<T> value)
        {
            if (
                !SerializableHashSetProtoWrapper<T>.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out SerializableHashSetProtoWrapper<T> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            SerializableHashSet<T> restored = new SerializableHashSet<T>();
            restored._items = wrapper.Items;
            restored._preserveSerializedEntries = true;
            restored.OnAfterDeserialize();

            value = restored;
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="SerializableSortedSet{T}"/> root as its protobuf wrapper.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    public sealed class SerializableSortedSetMarshalFormatter<T>
        : IWProtoFormatter<SerializableSortedSet<T>>,
            IWProtoConditionalFormatter
        where T : IComparable<T>
    {
        private static SerializableSortedSetProtoWrapper<T> Wrap(SerializableSortedSet<T> value)
        {
            return new SerializableSortedSetProtoWrapper<T> { Items = value.SerializedItems };
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<T>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in SerializableSortedSet<T> value)
        {
            value.OnBeforeSerialize();
            return SerializableSortedSetProtoWrapper<T>.WProtoFormatter.Instance.Measure(
                Wrap(value)
            );
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in SerializableSortedSet<T> value)
        {
            return SerializableSortedSetProtoWrapper<T>.WProtoFormatter.Instance.Write(
                ref writer,
                Wrap(value)
            );
        }

        /// <inheritdoc />
        public bool TryRead(ref WProtoReader reader, out SerializableSortedSet<T> value)
        {
            if (
                !SerializableSortedSetProtoWrapper<T>.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out SerializableSortedSetProtoWrapper<T> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            SerializableSortedSet<T> restored = new SerializableSortedSet<T>();
            restored._items = wrapper.Items;
            restored._preserveSerializedEntries = true;
            restored.OnAfterDeserialize();

            value = restored;
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="SerializableDictionary{TKey, TValue}"/> root as its protobuf wrapper.
    /// </summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    public sealed class SerializableDictionaryMarshalFormatter<TKey, TValue>
        : IWProtoFormatter<SerializableDictionary<TKey, TValue>>,
            IWProtoConditionalFormatter
    {
        private static SerializableDictionaryProtoWrapper<TKey, TValue> Wrap(
            SerializableDictionary<TKey, TValue> value
        )
        {
            SerializableDictionaryProtoWrapper<TKey, TValue> wrapper = new()
            {
                Keys = value.SerializedKeys,
                Values = value.SerializedValues,
            };
            ((INullableCollectionWrapper)wrapper).PrepareNullableItems();
            return wrapper;
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<TKey>.CanEncode && WProtoGeneric<TValue>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in SerializableDictionary<TKey, TValue> value)
        {
            value.OnBeforeSerialize();
            return SerializableDictionaryProtoWrapper<
                TKey,
                TValue
            >.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in SerializableDictionary<TKey, TValue> value)
        {
            return SerializableDictionaryProtoWrapper<TKey, TValue>.WProtoFormatter.Instance.Write(
                ref writer,
                Wrap(value)
            );
        }

        /// <inheritdoc />
        public bool TryRead(ref WProtoReader reader, out SerializableDictionary<TKey, TValue> value)
        {
            if (
                !SerializableDictionaryProtoWrapper<TKey, TValue>.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out SerializableDictionaryProtoWrapper<TKey, TValue> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            if (!((INullableCollectionWrapper)wrapper).TryRestoreNullableItems())
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            SerializableDictionary<TKey, TValue> restored =
                new SerializableDictionary<TKey, TValue>();
            restored._keys = wrapper.Keys;
            restored._values = wrapper.Values;
            restored._preserveSerializedEntries = true;
            restored.OnAfterDeserialize();

            value = restored;
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="SerializableSortedDictionary{TKey, TValue}"/> root as its protobuf
    /// wrapper.
    /// </summary>
    /// <typeparam name="TKey">The key type.</typeparam>
    /// <typeparam name="TValue">The value type.</typeparam>
    public sealed class SerializableSortedDictionaryMarshalFormatter<TKey, TValue>
        : IWProtoFormatter<SerializableSortedDictionary<TKey, TValue>>,
            IWProtoConditionalFormatter
        where TKey : IComparable<TKey>
    {
        private static SerializableSortedDictionaryProtoWrapper<TKey, TValue> Wrap(
            SerializableSortedDictionary<TKey, TValue> value
        )
        {
            SerializableSortedDictionaryProtoWrapper<TKey, TValue> wrapper = new()
            {
                Keys = value.SerializedKeys,
                Values = value.SerializedValues,
            };
            ((INullableCollectionWrapper)wrapper).PrepareNullableItems();
            return wrapper;
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<TKey>.CanEncode && WProtoGeneric<TValue>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in SerializableSortedDictionary<TKey, TValue> value)
        {
            value.OnBeforeSerialize();
            return SerializableSortedDictionaryProtoWrapper<
                TKey,
                TValue
            >.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(
            ref WProtoWriter writer,
            in SerializableSortedDictionary<TKey, TValue> value
        )
        {
            return SerializableSortedDictionaryProtoWrapper<
                TKey,
                TValue
            >.WProtoFormatter.Instance.Write(ref writer, Wrap(value));
        }

        /// <inheritdoc />
        public bool TryRead(
            ref WProtoReader reader,
            out SerializableSortedDictionary<TKey, TValue> value
        )
        {
            if (
                !SerializableSortedDictionaryProtoWrapper<
                    TKey,
                    TValue
                >.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out SerializableSortedDictionaryProtoWrapper<TKey, TValue> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            if (!((INullableCollectionWrapper)wrapper).TryRestoreNullableItems())
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            SerializableSortedDictionary<TKey, TValue> restored =
                new SerializableSortedDictionary<TKey, TValue>();
            restored._keys = wrapper.Keys;
            restored._values = wrapper.Values;
            restored._preserveSerializedEntries = true;
            restored.OnAfterDeserialize();

            value = restored;
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="Deque{T}"/> root as its protobuf wrapper.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    public sealed class DequeMarshalFormatter<T>
        : IWProtoFormatter<Deque<T>>,
            IWProtoConditionalFormatter
    {
        private static DequeProtoWrapper<T> Wrap(Deque<T> value)
        {
            return new DequeProtoWrapper<T> { Items = value.ToArray(), Capacity = value.Capacity };
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<T>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in Deque<T> value)
        {
            return DequeProtoWrapper<T>.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in Deque<T> value)
        {
            return DequeProtoWrapper<T>.WProtoFormatter.Instance.Write(ref writer, Wrap(value));
        }

        /// <inheritdoc />
        /// <remarks>
        /// The capacity reconciliation mirrors <see cref="Deque{T}"/>'s own
        /// <c>[ProtoAfterDeserialization]</c> hook, so an empty deque keeps the capacity it was
        /// saved with and a non-empty one never under-allocates.
        /// </remarks>
        public bool TryRead(ref WProtoReader reader, out Deque<T> value)
        {
            if (
                !DequeProtoWrapper<T>.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out DequeProtoWrapper<T> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            int itemCount = wrapper.Items?.Length ?? 0;
            int capacity = wrapper.Capacity;
            if (capacity <= 0)
            {
                capacity = 0 < itemCount ? itemCount : Deque<T>.DefaultCapacity;
            }

            // Clamp the untrusted growth hint; the deque can grow when more elements arrive.
            capacity = SerializationCapacityLimits.Clamp(capacity, itemCount);

            Deque<T> restored = new Deque<T>(capacity);
            for (int index = 0; index < itemCount; ++index)
            {
                restored.PushBack(wrapper.Items[index]);
            }

            value = restored;
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="CyclicBuffer{T}"/> root as its protobuf wrapper.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    public sealed class CyclicBufferMarshalFormatter<T>
        : IWProtoFormatter<CyclicBuffer<T>>,
            IWProtoConditionalFormatter
    {
        private static CyclicBufferProtoWrapper<T> Wrap(CyclicBuffer<T> value)
        {
            int count = value.Count;
            T[] items = null;
            if (0 < count)
            {
                items = new T[count];
                for (int index = 0; index < count; ++index)
                {
                    items[index] = value[index];
                }
            }

            return new CyclicBufferProtoWrapper<T> { Items = items, Capacity = value.Capacity };
        }

        /// <inheritdoc />
        public bool CanServe()
        {
            return WProtoGeneric<T>.CanEncode;
        }

        /// <inheritdoc />
        public int Measure(in CyclicBuffer<T> value)
        {
            return CyclicBufferProtoWrapper<T>.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in CyclicBuffer<T> value)
        {
            return CyclicBufferProtoWrapper<T>.WProtoFormatter.Instance.Write(
                ref writer,
                Wrap(value)
            );
        }

        /// <inheritdoc />
        public bool TryRead(ref WProtoReader reader, out CyclicBuffer<T> value)
        {
            WProtoReader peek = reader;
            if (
                peek.TryReadRemaining(out ReadOnlySpan<byte> payload)
                && ReleasedCollectionLayout.IsCyclicBuffer(payload)
            )
            {
                if (
                    ReleasedCyclicBufferProtoWrapper<T>.WProtoFormatter.Instance.TryRead(
                        ref reader,
                        out ReleasedCyclicBufferProtoWrapper<T> released
                    ) && released.TryRestore(out value)
                )
                {
                    return true;
                }

                reader.MarkMalformed();
                value = default;
                return false;
            }

            if (
                !CyclicBufferProtoWrapper<T>.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out CyclicBufferProtoWrapper<T> wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            int itemCount = wrapper.Items?.Length ?? 0;

            // CyclicBuffer grows per element, so its stated capacity causes no allocation amplification.
            int capacity = wrapper.Capacity < itemCount ? itemCount : wrapper.Capacity;

            // Wrap emits oldest-to-newest, matching the constructor.
            value = new CyclicBuffer<T>(capacity, wrapper.Items);
            return true;
        }
    }

    /// <summary>
    /// Serializes a <see cref="SparseSet"/> root as its protobuf wrapper.
    /// </summary>
    public sealed class SparseSetMarshalFormatter : IWProtoFormatter<SparseSet>
    {
        private static SparseSetProtoWrapper Wrap(SparseSet value)
        {
            return new SparseSetProtoWrapper
            {
                Elements = value.ToArray(),
                Capacity = value.Capacity,
            };
        }

        /// <inheritdoc />
        public int Measure(in SparseSet value)
        {
            return SparseSetProtoWrapper.WProtoFormatter.Instance.Measure(Wrap(value));
        }

        /// <inheritdoc />
        public bool Write(ref WProtoWriter writer, in SparseSet value)
        {
            return SparseSetProtoWrapper.WProtoFormatter.Instance.Write(ref writer, Wrap(value));
        }

        /// <inheritdoc />
        /// <remarks>
        /// A <see cref="SparseSet"/> needs a positive universe size, so a payload carrying none
        /// falls back to the smallest one that can hold the largest stored element. Negative or
        /// unrepresentable elements, elements outside a stated positive universe, and capacities
        /// beyond the restoration limit are refused. Duplicates retain their first occurrence.
        /// </remarks>
        public bool TryRead(ref WProtoReader reader, out SparseSet value)
        {
            WProtoReader peek = reader;
            if (
                peek.TryReadRemaining(out ReadOnlySpan<byte> payload)
                && ReleasedCollectionLayout.IsSparseSet(payload)
            )
            {
                if (
                    ReleasedSparseSetProtoWrapper.WProtoFormatter.Instance.TryRead(
                        ref reader,
                        out ReleasedSparseSetProtoWrapper released
                    ) && released.TryRestore(out value)
                )
                {
                    return true;
                }

                reader.MarkMalformed();
                value = default;
                return false;
            }

            if (
                !SparseSetProtoWrapper.WProtoFormatter.Instance.TryRead(
                    ref reader,
                    out SparseSetProtoWrapper wrapper
                )
            )
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }

            if (!wrapper.TryRestore(out value))
            {
                reader.MarkMalformed();
                value = default;
                return false;
            }
            return true;
        }
    }
}
