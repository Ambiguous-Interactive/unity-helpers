// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Extension;

    /// <summary>Enumerates declared non-zero flag values contained in a flag mask without boxing.</summary>
    /// <typeparam name="T">The unmanaged enum type.</typeparam>
    public struct UniqueFlagsEnumerator<T> : IEquatable<UniqueFlagsEnumerator<T>>
        where T : unmanaged, Enum
    {
        /// <summary>Gets the current declared flag value.</summary>
        public T Current { get; private set; }

        private readonly ulong _flagsBits;
        private int _index;

        internal UniqueFlagsEnumerator(T flags)
        {
            _flagsBits = EnumNumericHelper<T>.TryConvertToUInt64(flags, out ulong bits)
                ? bits
                : 0UL;
            _index = 0;
            Current = default;
        }

        /// <summary>Returns an independent copy of this traversal.</summary>
        public UniqueFlagsEnumerator<T> GetEnumerator()
        {
            return this;
        }

        /// <summary>Advances to the next declared flag value contained in the mask.</summary>
        public bool MoveNext()
        {
            ReadOnlySpan<T> values = EnumValues<T>.Values;
            while (_index < values.Length)
            {
                T candidate = values[_index];
                ++_index;
                if (
                    !EnumNumericHelper<T>.TryConvertToUInt64(candidate, out ulong candidateBits)
                    || candidateBits == 0
                )
                {
                    continue;
                }

                if ((_flagsBits & candidateBits) == candidateBits)
                {
                    Current = candidate;
                    return true;
                }
            }

            Current = default;
            return false;
        }

        /// <summary>Compares traversal states.</summary>
        public bool Equals(UniqueFlagsEnumerator<T> other)
        {
            return _flagsBits == other._flagsBits
                && _index == other._index
                && EqualityComparer<T>.Default.Equals(Current, other.Current);
        }

        /// <summary>Compares traversal states.</summary>
        public override bool Equals(object obj)
        {
            return obj is UniqueFlagsEnumerator<T> other && Equals(other);
        }

        /// <summary>Hashes the traversal state.</summary>
        public override int GetHashCode()
        {
            unchecked
            {
                int hash = _flagsBits.GetHashCode();
                hash = (hash * 397) ^ _index;
                hash = (hash * 397) ^ EqualityComparer<T>.Default.GetHashCode(Current);
                return hash;
            }
        }
    }
}
