// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.DataStructure;
    using WallstopStudios.UnityHelpers.Core.Helper;

    /// <summary>Enumerates fixed-size list partitions without boxing the source enumerator.</summary>
    public struct PartitionEnumerator<T> : IEnumerator<List<T>>, IEquatable<PartitionEnumerator<T>>
    {
        /// <summary>Gets the current partition list.</summary>
        public List<T> Current => _current;

        object IEnumerator.Current => Current;

        private ValueEnumerator<T> _source;
        private readonly int _size;
        private List<T> _current;

        internal PartitionEnumerator(ValueEnumerator<T> source, int size)
        {
            _source = source;
            _size = size;
            _current = null;
        }

        /// <summary>Builds the next partition list, or returns false when the source is exhausted.</summary>
        public bool MoveNext()
        {
            if (!_source.MoveNext())
            {
                _current = null;
                return false;
            }

            List<T> partition = new(_size);
            partition.Add(_source.Current);
            int count = 1;
            while (count < _size && _source.MoveNext())
            {
                partition.Add(_source.Current);
                ++count;
            }

            _current = partition;
            return true;
        }

        /// <summary>Not supported for forward-only partitions.</summary>
        public void Reset()
        {
            throw new NotSupportedException();
        }

        /// <summary>Releases the source enumerator.</summary>
        public void Dispose()
        {
            _source.Dispose();
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(PartitionEnumerator<T> other)
        {
            return _source.Equals(other._source)
                && _size.Equals(other._size)
                && EqualityComparer<List<T>>.Default.Equals(_current, other._current);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PartitionEnumerator<T> other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(_source, _size, _current);
        }
    }
}
