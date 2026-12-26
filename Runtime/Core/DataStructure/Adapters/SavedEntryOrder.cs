// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Decides the order in which a serializable set or dictionary saves the entries it holds.
    /// </summary>
    /// <remarks>
    /// Every live entry is saved exactly once, as the live instance: entries of the previous save
    /// first, in their saved order, then entries nobody tracked, then tracked additions, oldest first.
    /// </remarks>
    internal static class SavedEntryOrder
    {
        /// <summary>
        /// Writes each position in <paramref name="live"/> once to <paramref name="order"/>, in save order.
        /// </summary>
        /// <param name="live">The live entries, sorted by <paramref name="ordering"/> when that is given.</param>
        /// <param name="liveCount">The number of live entries; the arrays can be longer.</param>
        /// <param name="equality">The equality of the collection, for a hashed collection.</param>
        /// <param name="ordering">The ordering of the collection, or null for a hashed collection.</param>
        /// <param name="saved">The entries of the previous save.</param>
        /// <param name="added">The tracked additions, oldest first, which may be null.</param>
        /// <param name="order">Receives one position for each live entry.</param>
        /// <returns><c>true</c> when the previous save already holds exactly the live entries.</returns>
        internal static bool Resolve<T>(
            T[] live,
            int liveCount,
            IEqualityComparer<T> equality,
            IComparer<T> ordering,
            T[] saved,
            List<T> added,
            int[] order
        )
        {
            int savedCount = saved.Length;
            int next = 0;
            // Most saved entries are in live order, and then they need no lookup.
            for (int position = 0; position < liveCount && next < savedCount; ++position)
            {
                if (IsSame(saved[next], live[position], equality, ordering))
                {
                    order[next] = position;
                    ++next;
                }
            }

            if (next == liveCount)
            {
                return savedCount == liveCount;
            }

            Dictionary<T, int> hashed = null;
            using PooledResource<Dictionary<T, int>> hashedLease =
                ordering == null ? GetPositionsPool(equality).Get(out hashed) : default;
            using PooledArray<bool> placedLease = SystemArrayPool<bool>.Get(
                liveCount,
                clearArray: true,
                out bool[] placed
            );
            for (int index = 0; index < next; ++index)
            {
                placed[order[index]] = true;
            }

            int nullPosition = IndexUnplaced(live, liveCount, placed, hashed);
            for (int index = next; index < savedCount; ++index)
            {
                int position = Find(saved[index], live, liveCount, ordering, hashed, nullPosition);
                if (0 <= position && !placed[position])
                {
                    placed[position] = true;
                    order[next] = position;
                    ++next;
                }
            }

            if (next == savedCount && savedCount == liveCount)
            {
                return true;
            }

            int end = liveCount;
            for (int index = (added?.Count ?? 0) - 1; 0 <= index; --index)
            {
                // A comparer that saves the collection clears the list.
                if (added.Count <= index)
                {
                    continue;
                }

                int position = Find(added[index], live, liveCount, ordering, hashed, nullPosition);
                if (0 <= position && !placed[position])
                {
                    placed[position] = true;
                    --end;
                    order[end] = position;
                }
            }

            for (int position = 0; next < end; ++position)
            {
                if (!placed[position])
                {
                    order[next] = position;
                    ++next;
                }
            }

            return false;
        }

        /// <summary>
        /// Tests for null without boxing a value type, which Mono does in debug builds.
        /// </summary>
        internal static bool IsNull<T>(T item)
        {
            return default(T) is null && item is null;
        }

        /// <summary>
        /// Tests whether <see cref="IsIdentical{T}"/> can decide without user code, which may change the
        /// collection: for instances, and for numbers with the default comparer.
        /// </summary>
        internal static bool HasIdentity<T>(object comparer)
        {
            return !ObjectsTypeTraits<T>.IsValueType
                || (
                    PrimitiveTraits<T>.IsPrimitive
                    && (
                        ReferenceEquals(comparer, EqualityComparer<T>.Default)
                        || ReferenceEquals(comparer, Comparer<T>.Default)
                    )
                );
        }

        /// <summary>
        /// Tests for the same instance or the same number.
        /// </summary>
        internal static bool IsIdentical<T>(T saved, T live)
        {
            return ObjectsTypeTraits<T>.IsValueType
                ? EqualityComparer<T>.Default.Equals(saved, live)
                : ReferenceEquals(saved, live);
        }

        /// <summary>
        /// Tests a saved entry against a live one, asking a comparer only about value types.
        /// </summary>
        /// <remarks>Another instance has to be looked up, because it can have been renamed.</remarks>
        private static bool IsSame<T>(
            T saved,
            T live,
            IEqualityComparer<T> equality,
            IComparer<T> ordering
        )
        {
            if (!ObjectsTypeTraits<T>.IsValueType)
            {
                return ReferenceEquals(saved, live);
            }

            // A comparer may refuse null.
            if (IsNull(saved) || IsNull(live))
            {
                return false;
            }

            return ordering != null
                ? ordering.Compare(saved, live) == 0
                : equality.Equals(saved, live);
        }

        private static WallstopGenericPool<Dictionary<T, int>> GetPositionsPool<T>(
            IEqualityComparer<T> equality
        )
        {
            return ReferenceEquals(equality, EqualityComparer<T>.Default)
                ? DictionaryBuffer<T, int>.Dictionary
                : DictionaryBuffer<T, int>.GetDictionaryPool(equality);
        }

        private static int IndexUnplaced<T>(
            T[] live,
            int liveCount,
            bool[] placed,
            Dictionary<T, int> hashed
        )
        {
            int nullPosition = -1;
            for (int position = 0; position < liveCount; ++position)
            {
                if (placed[position])
                {
                    continue;
                }

                T item = live[position];
                if (IsNull(item))
                {
                    nullPosition = position;
                }
                else
                {
                    hashed?.TryAdd(item, position);
                }
            }

            return nullPosition;
        }

        private static int Find<T>(
            T item,
            T[] live,
            int liveCount,
            IComparer<T> ordering,
            Dictionary<T, int> hashed,
            int nullPosition
        )
        {
            if (IsNull(item))
            {
                return nullPosition;
            }

            if (ordering != null)
            {
                return Array.BinarySearch(live, 0, liveCount, item, ordering);
            }

            return hashed.TryGetValue(item, out int position) ? position : -1;
        }

        private static class PrimitiveTraits<T>
        {
            internal static readonly bool IsPrimitive = typeof(T).IsPrimitive || typeof(T).IsEnum;
        }
    }
}
