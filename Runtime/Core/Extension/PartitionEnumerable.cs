// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>A value-based sequence of fixed-size list partitions.</summary>
    /// <remarks>
    /// Enumerate directly to use the struct enumerator; each partition is a new list.
    /// Implements the previous generic enumerable return contract for source compatibility.
    /// </remarks>
    public readonly struct PartitionEnumerable<T>
        : IEnumerable<IEnumerable<T>>,
            IEquatable<PartitionEnumerable<T>>
    {
        private readonly IEnumerable<T> _items;
        private readonly int _size;

        internal PartitionEnumerable(IEnumerable<T> items, int size)
        {
            _items = items;
            _size = size;
        }

        /// <summary>Acquires a struct enumerator over the source partitions.</summary>
        public PartitionEnumerator<T> GetEnumerator()
        {
            return new PartitionEnumerator<T>(
                _items.AsValueEnumerableRequired().GetEnumerator(),
                _size
            );
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(PartitionEnumerable<T> other)
        {
            return EqualityComparer<IEnumerable<T>>.Default.Equals(_items, other._items)
                && _size.Equals(other._size);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PartitionEnumerable<T> other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(_items, _size);
        }

        /* Compatibility boundary: interface consumers require an enumerator object; direct foreach uses the struct pattern. */
#pragma warning disable WUH022
        IEnumerator<IEnumerable<T>> IEnumerable<IEnumerable<T>>.GetEnumerator()
        {
            IEnumerator<List<T>> enumerator = GetEnumerator();
            return enumerator;
        }
#pragma warning restore WUH022

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
