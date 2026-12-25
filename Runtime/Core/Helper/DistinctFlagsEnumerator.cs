// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Extension;

    /// <summary>Enumerates each distinct declared non-zero flag value contained in a flag mask without boxing.</summary>
    /// <typeparam name="T">The unmanaged enum type.</typeparam>
    public struct DistinctFlagsEnumerator<T> : IEquatable<DistinctFlagsEnumerator<T>>
        where T : unmanaged, Enum
    {
        /// <summary>Gets the current declared flag value.</summary>
        public T Current => _flags.Current;

        private UniqueFlagsEnumerator<T> _flags;

        internal DistinctFlagsEnumerator(T flags)
        {
            _flags = new UniqueFlagsEnumerator<T>(flags);
        }

        private static bool HaveSameBits(T left, T right)
        {
            return EnumNumericHelper<T>.TryConvertToUInt64(left, out ulong leftBits)
                && EnumNumericHelper<T>.TryConvertToUInt64(right, out ulong rightBits)
                && leftBits == rightBits;
        }

        /// <summary>Returns an independent copy of this traversal.</summary>
        public DistinctFlagsEnumerator<T> GetEnumerator()
        {
            return this;
        }

        /// <summary>Advances to the next distinct flag value contained in the mask.</summary>
        public bool MoveNext()
        {
            // Aliases are adjacent in value order, and zero is never yielded, so it marks the start.
            T previous = _flags.Current;
            while (_flags.MoveNext())
            {
                if (!HaveSameBits(previous, _flags.Current))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Compares traversal states.</summary>
        public bool Equals(DistinctFlagsEnumerator<T> other)
        {
            return _flags.Equals(other._flags);
        }

        /// <summary>Compares traversal states.</summary>
        public override bool Equals(object obj)
        {
            return obj is DistinctFlagsEnumerator<T> other && Equals(other);
        }

        /// <summary>Hashes the traversal state.</summary>
        public override int GetHashCode()
        {
            return _flags.GetHashCode();
        }
    }
}
