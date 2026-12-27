// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using Helper;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// Fixed-capacity ring buffer that overwrites old entries when full, ideal for rolling logs, recent inputs, or telemetry windows.
    /// Preserves allocation-free iteration while remaining serializable for debugging and tooling.
    /// </summary>
    /// <remarks>
    /// Protobuf writes release pooled scratch state on success or failure and preserve outer scratch state during nested writes.
    /// </remarks>
    /// <example>
    /// <code><![CDATA[
    /// CyclicBuffer<Vector3> trail = new CyclicBuffer<Vector3>(32);
    /// trail.Add(transform.position);
    /// foreach (Vector3 sample in trail)
    /// {
    ///     DrawDebugPoint(sample);
    /// }
    /// ]]></code>
    /// </example>
    [Serializable]
#pragma warning disable WPROTO030 // Served at the root through CyclicBufferProtoWrapper.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(IgnoreListHandling = true)]
#endif
#pragma warning restore WPROTO030
#if !WALLSTOP_PROTO_ONLY
    [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
    public sealed class CyclicBuffer<T> : IReadOnlyList<T>
#if !WALLSTOP_PROTO_ONLY
            , ISerializationWriteScope
#endif
    {
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [field: SerializeField]
        public int Capacity { get; private set; }

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [field: SerializeField]
        public int Count { get; private set; }

        public T this[int index]
        {
            get
            {
                BoundsCheck(index);
                return _buffer[AdjustedIndexFor(index)];
            }
            set
            {
                BoundsCheck(index);
                _buffer[AdjustedIndexFor(index)] = value;
            }
        }

        [NonSerialized]
#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        private PooledResource<List<T>> _serializedItemsLease;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3)]
#endif
        private List<T> _serializedItems;

#if !WALLSTOP_PROTO_ONLY
        [NonSerialized]
        [ProtoIgnore]
        private SerializationScratchScope<T> _serializationScratchScope;
#endif

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        private List<T> _buffer;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(4)]
#endif
        private int _position;

#if !WALLSTOP_PROTO_ONLY
        static CyclicBuffer()
        {
            ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer(
                ProtoBuf.Serializers.RepeatedSerializer.CreateList<T>()
            );
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            if (typeof(T).IsValueType)
            {
                ProtobufCollectionCodecs.RegisterCyclicBuffer<T>();
            }
#endif
        }
#endif

        public CyclicBuffer(int capacity, IEnumerable<T> initialContents = null)
        {
            if (capacity < 0)
            {
                throw new ArgumentException(nameof(capacity));
            }

            Capacity = capacity;
            _position = 0;
            Count = 0;
            _buffer = new List<T>();
            if (initialContents != null)
            {
                foreach (T item in initialContents.AsValueEnumerableRequired())
                {
                    Add(item);
                }
            }
        }

        private CyclicBuffer()
        {
            Capacity = 0;
            _position = 0;
            Count = 0;
            _buffer = new List<T>();
        }

        /// <summary>Maps a head and index in [0, capacity) to a slot with at most one wrap.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static int PhysicalIndexFor(int head, int index, int capacity)
        {
            long position = (long)head + index;
            return (int)(position < capacity ? position : position - capacity);
        }

        public CyclicBufferEnumerator GetEnumerator()
        {
            return new CyclicBufferEnumerator(this);
        }

        /// <summary>Reserves storage without adding entries or changing the ring capacity.</summary>
        /// <param name="capacity">The minimum number of physical slots to allocate.</param>
        /// <remarks>
        /// Pass <see cref="Capacity"/> before sampling to avoid backing list growth through
        /// the first window. Smaller reservations and <see cref="Clear"/> keep existing storage.
        /// Requests outside the range from zero to <see cref="Capacity"/> are ignored.
        /// Use <see cref="TryReserve"/> to check whether the request was accepted.
        /// </remarks>
        public void Reserve(int capacity)
        {
            TryReserve(capacity);
        }

        /// <summary>Tries to reserve storage without changing the ring's capacity or contents.</summary>
        /// <param name="capacity">The minimum number of physical slots to allocate.</param>
        /// <returns>
        /// True if the requested storage is available, including when it was already reserved.
        /// False for a negative request or one above <see cref="Capacity"/>, leaving storage unchanged.
        /// </returns>
        public bool TryReserve(int capacity)
        {
            if (capacity < 0 || Capacity < capacity)
            {
                return false;
            }

            if (_buffer.Capacity < capacity)
            {
                _buffer.Capacity = capacity;
            }

            return true;
        }

        public void Add(T item)
        {
            if (Capacity == 0)
            {
                return;
            }

            if (_position < _buffer.Count)
            {
                _buffer[_position] = item;
            }
            else
            {
                _buffer.Add(item);
            }

            _position = _position.WrappedIncrement(Capacity);
            if (Count < Capacity)
            {
                ++Count;
            }
        }

        /// <summary>Appends an array in order, keeping only the newest entries that fit.</summary>
        /// <remarks>A null or empty array leaves the buffer unchanged.</remarks>
        public void AddRange(T[] items)
        {
            if (items == null || items.Length == 0)
            {
                return;
            }

            if (_position == _buffer.Count && items.Length <= Capacity - _position)
            {
                _buffer.AddRange(items);
                Count += items.Length;
                _position = _buffer.Count == Capacity ? 0 : _buffer.Count;
                return;
            }

            AddRange(new ReadOnlySpan<T>(items));
        }

        /// <summary>Appends a span in order, keeping only the newest entries that fit.</summary>
        /// <remarks>
        /// Equivalent to calling <see cref="Add"/> for each entry, including the next write
        /// position. A batch larger than <see cref="Capacity"/> only copies its surviving tail.
        /// </remarks>
        public void AddRange(ReadOnlySpan<T> items)
        {
            int capacity = Capacity;
            int length = items.Length;
            if (capacity == 0 || length == 0)
            {
                return;
            }

            if (capacity <= length)
            {
                Reserve(capacity);
                int next = (int)(((long)_position + length) % capacity);
                // Write the lower slots first so even an empty list grows without gaps.
                WriteRun(0, items.Slice(length - next));
                WriteRun(next, items.Slice(length - capacity, capacity - next));
                _position = next;
                Count = capacity;
                return;
            }

            int remaining = capacity - _position;
            if (length < remaining)
            {
                WriteRun(_position, items);
                _position += length;
            }
            else
            {
                WriteRun(_position, items.Slice(0, remaining));
                WriteRun(0, items.Slice(remaining));
                _position = length - remaining;
            }
            Count += Math.Min(length, capacity - Count);
        }

        public bool Remove(T element, IEqualityComparer<T> comparer = null)
        {
            if (Count == 0)
            {
                return false;
            }

            comparer ??= EqualityComparer<T>.Default;

            for (int i = 0; i < Count; ++i)
            {
                if (comparer.Equals(_buffer[AdjustedIndexFor(i)], element))
                {
                    RemoveAt(i);
                    return true;
                }
            }

            return false;
        }

        public int RemoveAll(Predicate<T> predicate)
        {
            if (Count == 0)
            {
                return 0;
            }

            using PooledResource<List<T>> listResource = Buffers<T>.List.Get(out List<T> temp);
            for (int i = 0; i < Count; ++i)
            {
                temp.Add(_buffer[AdjustedIndexFor(i)]);
            }

            int removedCount = temp.RemoveAll(predicate);
            if (removedCount == 0)
            {
                return 0;
            }

            RebuildFromCache(temp);
            return removedCount;
        }

        public void RemoveAt(int index)
        {
            BoundsCheck(index);
            int capacity = Capacity;
            int physicalIndex = AdjustedIndexFor(index);
            int rightCount = Count - index - 1;
            if (index <= rightCount)
            {
                int headIndex = GetHeadIndex();
                int current = physicalIndex;
                for (int i = 0; i < index; ++i)
                {
                    int previous = current - 1;
                    if (previous < 0)
                    {
                        previous += capacity;
                    }
                    _buffer[current] = _buffer[previous];
                    current = previous;
                }
                _buffer[headIndex] = default;
            }
            else
            {
                int current = physicalIndex;
                for (int i = 0; i < rightCount; ++i)
                {
                    int next = current + 1;
                    if (capacity <= next)
                    {
                        next -= capacity;
                    }
                    _buffer[current] = _buffer[next];
                    current = next;
                }
                _buffer[current] = default;
                _position = current;
            }
            --Count;
            if (Count == 0)
            {
                _position = 0;
            }
        }

        public void Clear()
        {
            Count = 0;
            _position = 0;
            _buffer.Clear();
        }

        public void Resize(int newCapacity)
        {
            if (newCapacity == Capacity)
            {
                return;
            }

            if (newCapacity < 0)
            {
                throw new ArgumentException(nameof(newCapacity));
            }

            if (newCapacity == 0)
            {
                Capacity = 0;
                Clear();
                return;
            }

            int toKeep = Math.Min(Count, newCapacity);

            if (toKeep == 0)
            {
                Capacity = newCapacity;
                Clear();
                return;
            }

            // Shrinking discards the oldest entries.
            using (PooledResource<List<T>> lease = Buffers<T>.List.Get(out List<T> temp))
            {
                int start = Count - toKeep;
                for (int i = 0; i < toKeep; ++i)
                {
                    temp.Add(_buffer[AdjustedIndexFor(start + i)]);
                }

                _buffer.Clear();
                _buffer.AddRange(temp);
            }

            Capacity = newCapacity;
            Count = toKeep;
            _position = Count < Capacity ? Count : 0;
        }

        /// <summary>Determines whether a live entry equals the specified item.</summary>
        public bool Contains(T item)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int index = 0; index < Count; ++index)
            {
                if (comparer.Equals(_buffer[AdjustedIndexFor(index)], item))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Attempts to remove and return the element at the front of the buffer in O(1) time.
        /// </summary>
        /// <param name="result">The element at the front if the buffer is not empty.</param>
        /// <returns>True if an element was removed, false if the buffer is empty.</returns>
        public bool TryPopFront(out T result)
        {
            if (Count == 0)
            {
                result = default;
                return false;
            }

            int frontIndex = GetHeadIndex();
            T popped = _buffer[frontIndex];
            _buffer[frontIndex] = default;

            Count--;
            if (Count == 0)
            {
                _position = 0;
            }

            result = popped;
            return true;
        }

        /// <summary>
        /// Attempts to remove and return the element at the back of the buffer in O(1) time.
        /// </summary>
        /// <param name="result">The element at the back if the buffer is not empty.</param>
        /// <returns>True if an element was removed, false if the buffer is empty.</returns>
        public bool TryPopBack(out T result)
        {
            if (Count == 0)
            {
                result = default;
                return false;
            }

            int backIndex = AdjustedIndexFor(Count - 1);
            T popped = _buffer[backIndex];
            _buffer[backIndex] = default;

            Count--;
            _position = Count == 0 ? 0 : backIndex;

            result = popped;
            return true;
        }

        private void WriteRun(int start, ReadOnlySpan<T> items)
        {
            int replace = Math.Min(items.Length, _buffer.Count - start);
            for (int index = 0; index < replace; ++index)
            {
                _buffer[start + index] = items[index];
            }
            foreach (T item in items.Slice(replace))
            {
                _buffer.Add(item);
            }
        }

        private void RebuildFromCache(List<T> temp)
        {
            _buffer.Clear();
            _buffer.AddRange(temp);
            Count = temp.Count;
            _position = Count < Capacity ? Count : 0;
        }

#if !WALLSTOP_PROTO_ONLY
        void ISerializationWriteScope.BeginSerialization()
        {
            _serializationScratchScope.Begin(
                ref _serializedItems,
                ref _serializedItemsLease,
                Capacity
            );
        }

        void ISerializationWriteScope.EndSerialization()
        {
            int capacity = Capacity;
            _serializationScratchScope.End(
                ref _serializedItems,
                ref _serializedItemsLease,
                ref capacity
            );
        }
#endif

#if !WALLSTOP_PROTO_ONLY
        [ProtoBeforeSerialization]
#endif
        private void OnProtoSerialize()
        {
            if (Count == 0)
            {
                _serializedItems = null;
                return;
            }

            _serializedItemsLease = Buffers<T>.List.Get(out List<T> buffer);
            for (int i = 0; i < Count; ++i)
            {
                buffer.Add(_buffer[AdjustedIndexFor(i)]);
            }

            _serializedItems = buffer;
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterDeserialization]
#endif
        private void OnProtoDeserialized()
        {
            int itemCount = _serializedItems?.Count ?? 0;
            int capacity = Capacity;

            if (capacity < itemCount)
            {
                capacity = itemCount;
            }

            Capacity = capacity;
            if (_buffer == null)
            {
                _buffer = new List<T>();
            }
            else
            {
                _buffer.Clear();
            }

            if (0 < itemCount)
            {
                _buffer.AddRange(_serializedItems);
            }

            Count = itemCount;
            _position = Count < Capacity ? Count : 0;
            _serializedItems = null;

            _serializedItemsLease.Dispose();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int GetHeadIndex()
        {
            int capacity = Capacity;
            if (capacity == 0 || Count == 0)
            {
                return 0;
            }

            return (_position - Count).PositiveMod(capacity);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private int AdjustedIndexFor(int index)
        {
            int capacity = Capacity;
            if (capacity == 0 || Count == 0)
            {
                return 0;
            }

            return PhysicalIndexFor(GetHeadIndex(), index, capacity);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private void BoundsCheck(int index)
        {
            if (!InBounds(index))
            {
                throw new IndexOutOfRangeException($"{index} is outside of bounds [0, {Count})");
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool InBounds(int index)
        {
            return 0 <= index && index < Count;
        }

        IEnumerator<T> IEnumerable<T>.GetEnumerator()
        {
            return GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public struct CyclicBufferEnumerator
            : IEnumerator<T>,
                global::System.IEquatable<CyclicBufferEnumerator>
        {
            public T Current => _current;

            object IEnumerator.Current => Current;

            private readonly CyclicBuffer<T> _buffer;

            private int _index;
            private T _current;

            internal CyclicBufferEnumerator(CyclicBuffer<T> buffer)
            {
                _buffer = buffer;
                _index = -1;
                _current = default;
            }

            public bool MoveNext()
            {
                if (++_index < _buffer.Count)
                {
                    _current = _buffer._buffer[_buffer.AdjustedIndexFor(_index)];
                    return true;
                }

                _current = default;
                return false;
            }

            public void Reset()
            {
                _index = -1;
                _current = default;
            }

            public void Dispose() { }

            /// <summary>Compares the stored fields with another value.</summary>
            public bool Equals(CyclicBufferEnumerator other)
            {
                return EqualityComparer<CyclicBuffer<T>>.Default.Equals(_buffer, other._buffer)
                    && _index.Equals(other._index)
                    && EqualityComparer<T>.Default.Equals(_current, other._current);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is CyclicBufferEnumerator other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    _buffer,
                    _index,
                    _current
                );
            }
        }
    }
}
