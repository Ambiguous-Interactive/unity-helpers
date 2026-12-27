// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Extension;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization;
    using WallstopStudios.UnityHelpers.Utils;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// A highly optimized double-ended queue (deque) implemented with a circular array.
    /// Supports efficient O(1) insertion and removal from both front and back.
    /// Ideal for BFS algorithms, undo/redo systems, and sliding window problems.
    /// </summary>
    /// <remarks>
    /// Protobuf writes release pooled scratch state on success or failure and preserve outer scratch state during nested writes.
    /// </remarks>
    /// <example>
    /// <code><![CDATA[
    /// Deque<Vector3> patrolPoints = new Deque<Vector3>();
    /// patrolPoints.PushBack(startPoint);
    /// patrolPoints.PushBack(nextPoint);
    /// Vector3 current = patrolPoints.PopFront();
    /// patrolPoints.PushBack(current); // cycle patrol
    /// ]]></code>
    /// </example>
    /// <typeparam name="T">The type of elements in the deque.</typeparam>
    [Serializable]
#pragma warning disable WPROTO030 // Served at the root through DequeProtoWrapper.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(IgnoreListHandling = true)]
#endif
#pragma warning restore WPROTO030
#if !WALLSTOP_PROTO_ONLY
    [ProtoBuf.Serializers.TypedRepeatedProvider]
#endif
    public sealed class Deque<T> : IReadOnlyList<T>
#if !WALLSTOP_PROTO_ONLY
            , ISerializationWriteScope
#endif
    {
        public const int DefaultCapacity = 16;

        private const int MinimumBulkCopyCount = 64;
        private const int MinimumGrowth = 4;

        /// <summary>
        /// Gets the number of elements in the deque.
        /// </summary>
        public int Count => _count;

        /// <summary>
        /// Gets whether the deque is empty.
        /// </summary>
        public bool IsEmpty => _count == 0;

        /// <summary>
        /// Gets the current capacity of the underlying array.
        /// </summary>
        public int Capacity => _items.Length;

        /// <summary>
        /// Gets the element at the specified index (0 is front, Count-1 is back).
        /// </summary>
        public T this[int index]
        {
            get
            {
                if (index < 0 || _count <= index)
                {
                    throw new IndexOutOfRangeException(
                        $"{index} is outside of bounds [0, {_count})"
                    );
                }
                int actualIndex = (_head + index) % _items.Length;
                return _items[actualIndex];
            }
            set
            {
                if (index < 0 || _count <= index)
                {
                    throw new IndexOutOfRangeException(
                        $"{index} is outside of bounds [0, {_count})"
                    );
                }
                int actualIndex = (_head + index) % _items.Length;
                _items[actualIndex] = value;
            }
        }

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        private T[] _items;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        private List<T> _serializedItems;

        [NonSerialized]
#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        private PooledResource<List<T>> _serializedItemsLease;

#if !WALLSTOP_PROTO_ONLY
        [NonSerialized]
        [ProtoIgnore]
        private SerializationScratchScope<T> _serializationScratchScope;
#endif

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        private int _head;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3)]
#endif
        private int _tail;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(4)]
#endif
        private int _count;

        [SerializeField]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(5)]
#endif
        private int _serializedCapacity;

#if !WALLSTOP_PROTO_ONLY
        static Deque()
        {
            ProtoBuf.Meta.RuntimeTypeModel.RegisterRepeatedSerializer(
                ProtoBuf.Serializers.RepeatedSerializer.CreateList<T>()
            );
#if ENABLE_IL2CPP && !UNITY_2022_3_OR_NEWER
            if (typeof(T).IsValueType)
            {
                ProtobufCollectionCodecs.RegisterDeque<T>();
            }
#endif
        }
#endif

        /// <summary>
        /// Constructs an empty deque with the specified capacity.
        /// </summary>
        public Deque(int capacity)
        {
            if (capacity <= 0)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(capacity),
                    "Capacity must be positive."
                );
            }

            _items = new T[capacity];
            _head = 0;
            _tail = 0;
            _count = 0;
        }

        /// <summary>
        /// Constructs a deque from an existing collection.
        /// </summary>
        public Deque(IEnumerable<T> collection)
        {
            if (collection == null)
            {
                throw new ArgumentNullException(nameof(collection));
            }

            _head = 0;
            _tail = 0;
            _count = 0;
            switch (collection)
            {
                case IReadOnlyList<T> list:
                {
                    int capacity = Math.Max(DefaultCapacity, list.Count);
                    _items = new T[capacity];
                    for (int i = 0; i < list.Count; ++i)
                    {
                        PushBack(list[i]);
                    }

                    break;
                }
                case IReadOnlyCollection<T> readOnlyCollection:
                {
                    int capacity = Math.Max(DefaultCapacity, readOnlyCollection.Count);
                    _items = new T[capacity];
                    foreach (T item in readOnlyCollection.AsValueEnumerableRequired())
                    {
                        PushBack(item);
                    }

                    break;
                }
                case ICollection<T> inputCollection:
                {
                    int capacity = Math.Max(DefaultCapacity, inputCollection.Count);
                    _items = new T[capacity];
                    foreach (T item in inputCollection)
                    {
                        PushBack(item);
                    }

                    break;
                }
                default:
                {
                    _items = new T[DefaultCapacity];
                    foreach (T item in collection.AsValueEnumerableRequired())
                    {
                        PushBack(item);
                    }
                    break;
                }
            }
        }

        private Deque()
        {
            _items = Array.Empty<T>();
            _head = 0;
            _tail = 0;
            _count = 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int ComputeGrowth(int currentCapacity)
        {
            int growth = currentCapacity + (currentCapacity >> 1);
            int newCapacity = currentCapacity + Math.Max(growth - currentCapacity, MinimumGrowth);

            if (0X7FFFFFC7 < (uint)newCapacity)
            {
                newCapacity = 0X7FFFFFC7;
            }

            return newCapacity;
        }

        /// <summary>
        /// Adds an element to the front of the deque in O(1) time.
        /// </summary>
        public void PushFront(T item)
        {
            int capacity = _items.Length;
            if (_count == capacity)
            {
                Resize(ComputeGrowth(capacity));
            }

            _head = _head.WrappedAdd(-1, _items.Length);
            _items[_head] = item;
            ++_count;
        }

        /// <summary>
        /// Adds an element to the back of the deque in O(1) time.
        /// </summary>
        public void PushBack(T item)
        {
            int capacity = _items.Length;
            if (_count == capacity)
            {
                Resize(ComputeGrowth(capacity));
            }

            _items[_tail] = item;
            _tail = _tail.WrappedIncrement(_items.Length);
            ++_count;
        }

        /// <summary>
        /// Attempts to remove and return the element at the front of the deque.
        /// </summary>
        /// <returns>True if an element was removed, false if empty.</returns>
        public bool TryPopFront(out T result)
        {
            if (_count == 0)
            {
                result = default;
                return false;
            }

            T popped = _items[_head];
            _items[_head] = default;
            _head = _head.WrappedIncrement(_items.Length);
            _count--;
            result = popped;
            return true;
        }

        /// <summary>
        /// Attempts to remove and return the element at the back of the deque.
        /// </summary>
        /// <returns>True if an element was removed, false if empty.</returns>
        public bool TryPopBack(out T result)
        {
            if (_count == 0)
            {
                result = default;
                return false;
            }

            _tail = _tail.WrappedAdd(-1, _items.Length);
            T popped = _items[_tail];
            _items[_tail] = default;
            _count--;
            result = popped;
            return true;
        }

        /// <summary>
        /// Attempts to peek at the front element without removing it.
        /// </summary>
        /// <returns>True if the deque is not empty, false otherwise.</returns>
        public bool TryPeekFront(out T result)
        {
            if (_count == 0)
            {
                result = default;
                return false;
            }
            result = _items[_head];
            return true;
        }

        /// <summary>
        /// Attempts to peek at the back element without removing it.
        /// </summary>
        /// <returns>True if the deque is not empty, false otherwise.</returns>
        public bool TryPeekBack(out T result)
        {
            if (_count == 0)
            {
                result = default;
                return false;
            }
            int capacity = _items.Length;
            int backIndex = (_tail - 1 + capacity) % capacity;
            result = _items[backIndex];
            return true;
        }

        /// <summary>
        /// Removes all elements from the deque.
        /// </summary>
        public void Clear()
        {
            if (0 < _count)
            {
                if (_head < _tail)
                {
                    Array.Clear(_items, _head, _count);
                }
                else
                {
                    Array.Clear(_items, _head, _items.Length - _head);
                    Array.Clear(_items, 0, _tail);
                }
            }
            _head = 0;
            _tail = 0;
            _count = 0;
        }

        /// <summary>
        /// Checks if the deque contains a specific element in O(n) time.
        /// </summary>
        public bool Contains(T item)
        {
            EqualityComparer<T> comparer = EqualityComparer<T>.Default;
            for (int i = 0; i < _count; ++i)
            {
                int actualIndex = (_head + i) % _items.Length;
                if (comparer.Equals(_items[actualIndex], item))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Copies the deque elements in logical order to an array without allocating.
        /// </summary>
        public void CopyTo(T[] array, int arrayIndex)
        {
            if (array == null)
            {
                throw new ArgumentNullException(nameof(array));
            }
            if (arrayIndex < 0 || array.Length < arrayIndex)
            {
                throw new ArgumentOutOfRangeException(nameof(arrayIndex));
            }
            if (array.Length - arrayIndex < _count)
            {
                throw new ArgumentException("Destination array is not large enough.");
            }

            if (MinimumBulkCopyCount <= _count && array.GetType() == typeof(T[]))
            {
                int firstCount = Math.Min(_count, _items.Length - _head);
                Array.Copy(_items, _head, array, arrayIndex, firstCount);
                int remainingCount = _count - firstCount;
                if (0 < remainingCount)
                {
                    Array.Copy(_items, 0, array, arrayIndex + firstCount, remainingCount);
                }
                return;
            }

            for (int i = 0; i < _count; ++i)
            {
                int actualIndex = (_head + i) % _items.Length;
                array[arrayIndex + i] = _items[actualIndex];
            }
        }

        /// <summary>
        /// Returns an array containing all elements in order.
        /// </summary>
        public T[] ToArray()
        {
            T[] result = null;
            _ = ToArray(ref result);
            return result;
        }

        public int ToArray(ref T[] result)
        {
            if (result == null || result.Length < _count)
            {
                result = new T[_count];
            }
            CopyTo(result, 0);
            return _count;
        }

        /// <summary>
        /// Trims excess capacity to match the current count.
        /// </summary>
        public void TrimExcess()
        {
            int threshold = (int)(_items.Length * 0.9);
            if (threshold <= _count)
            {
                return;
            }

            int newCapacity = Math.Max(DefaultCapacity, _count);
            if (newCapacity < _items.Length)
            {
                Resize(newCapacity);
            }
        }

        public DequeEnumerator GetEnumerator()
        {
            return new DequeEnumerator(_items, _head, _count, _items.Length);
        }

#if !WALLSTOP_PROTO_ONLY
        void ISerializationWriteScope.BeginSerialization()
        {
            _serializationScratchScope.Begin(
                ref _serializedItems,
                ref _serializedItemsLease,
                _serializedCapacity
            );
        }

        void ISerializationWriteScope.EndSerialization()
        {
            _serializationScratchScope.End(
                ref _serializedItems,
                ref _serializedItemsLease,
                ref _serializedCapacity
            );
        }
#endif

#if !WALLSTOP_PROTO_ONLY
        [ProtoBeforeSerialization]
#endif
        private void OnProtoSerialize()
        {
            _serializedCapacity = _items.Length;

            if (_count == 0)
            {
                _serializedItems = null;
                return;
            }

            _serializedItemsLease = Buffers<T>.List.Get(out List<T> buffer);
            for (int i = 0; i < _count; ++i)
            {
                int actualIndex = (_head + i) % _items.Length;
                buffer.Add(_items[actualIndex]);
            }

            _serializedItems = buffer;
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterDeserialization]
#endif
        private void OnProtoDeserialized()
        {
            int itemCount = _serializedItems?.Count ?? 0;
            int capacity = _serializedCapacity;

            if (capacity <= 0)
            {
                capacity = 0 < itemCount ? itemCount : DefaultCapacity;
            }

            // Serialized capacity is only a growth hint; allocate from delivered items.
            capacity = SerializationCapacityLimits.Clamp(capacity, itemCount);

            if (itemCount == 0)
            {
                _items = new T[capacity];
                _head = 0;
                _tail = 0;
                _count = 0;
                _serializedItems = null;
                _serializedCapacity = _items.Length;
                return;
            }

            _items = new T[capacity];
            for (int i = 0; i < itemCount; ++i)
            {
                _items[i] = _serializedItems[i];
            }

            _head = 0;
            _count = itemCount;
            _tail = itemCount < capacity ? itemCount : 0;

            _serializedItems = null;
            _serializedCapacity = _items.Length;

            _serializedItemsLease.Dispose();
        }

        private void Resize(int newCapacity)
        {
            if (newCapacity < _count)
            {
                return;
            }

            T[] newItems = new T[newCapacity];
            if (0 < _count)
            {
                if (_head < _tail)
                {
                    Array.Copy(_items, _head, newItems, 0, _count);
                }
                else
                {
                    int headToEnd = _items.Length - _head;
                    Array.Copy(_items, _head, newItems, 0, headToEnd);
                    Array.Copy(_items, 0, newItems, headToEnd, _tail);
                }
            }

            _items = newItems;
            _head = 0;
            _tail = _count < newCapacity ? _count : 0;
        }

        IEnumerator<T> IEnumerable<T>.GetEnumerator()
        {
            return GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }

        public struct DequeEnumerator : IEnumerator<T>, global::System.IEquatable<DequeEnumerator>
        {
            public T Current => _current;

            object IEnumerator.Current => Current;

            private readonly T[] _items;
            private readonly int _head;
            private readonly int _count;
            private readonly int _capacity;
            private int _index;
            private T _current;

            internal DequeEnumerator(T[] items, int head, int count, int capacity)
            {
                _items = items;
                _head = head;
                _count = count;
                _capacity = capacity;
                _index = -1;
                _current = default;
            }

            public bool MoveNext()
            {
                if (++_index < _count)
                {
                    int actualIndex = _head.WrappedAdd(_index, _capacity);
                    _current = _items[actualIndex];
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
            public bool Equals(DequeEnumerator other)
            {
                return EqualityComparer<T[]>.Default.Equals(_items, other._items)
                    && _head.Equals(other._head)
                    && _count.Equals(other._count)
                    && _capacity.Equals(other._capacity)
                    && _index.Equals(other._index)
                    && EqualityComparer<T>.Default.Equals(_current, other._current);
            }

            /// <inheritdoc />
            public override bool Equals(object obj)
            {
                return obj is DequeEnumerator other && Equals(other);
            }

            /// <inheritdoc />
            public override int GetHashCode()
            {
                return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                    _items,
                    _head,
                    _count,
                    _capacity,
                    _index,
                    _current
                );
            }
        }
    }
}
