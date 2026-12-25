// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
{
    using System.Collections.Generic;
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
        private const int AdditionHistorySlack = 32;

        /// <summary>
        /// Writes positions in <paramref name="live"/> to <paramref name="order"/>, in save order.
        /// </summary>
        /// <param name="live">The live entries, sorted by <paramref name="ordering"/> when that is given.</param>
        /// <param name="equality">The equality of the collection, for a hashed collection.</param>
        /// <param name="ordering">The ordering of the collection, or null for a hashed collection.</param>
        /// <param name="saved">The entries of the previous save.</param>
        /// <param name="added">The tracked additions, which may be null or hold removed entries.</param>
        /// <param name="order">Receives one position for each live entry.</param>
        /// <returns><c>true</c> when the previous save already holds exactly the live entries.</returns>
        internal static bool Resolve<T>(
            List<T> live,
            IEqualityComparer<T> equality,
            IComparer<T> ordering,
            T[] saved,
            List<T> added,
            List<int> order
        )
        {
            int liveCount = live.Count;
            int savedCount = saved.Length;
            using PooledResource<Dictionary<T, int>> positionsLease = DictionaryBuffer<T, int>
                .GetDictionaryPool(equality)
                .Get(out Dictionary<T, int> hashed);
            using PooledArray<bool> placedLease = SystemArrayPool<bool>.Get(
                liveCount,
                clearArray: true,
                out bool[] placed
            );
            using PooledResource<List<int>> additionsLease = Buffers<int>.List.Get(
                out List<int> additions
            );
            int nullPosition = IndexLive(live, ordering, hashed);

            foreach (T item in saved)
            {
                int position = Find(item, live, ordering, hashed, nullPosition);
                if (0 <= position && !placed[position])
                {
                    placed[position] = true;
                    order.Add(position);
                }
            }

            if (order.Count == savedCount && savedCount == liveCount)
            {
                return true;
            }

            CollectAdditions(live, ordering, hashed, nullPosition, added, placed, additions);
            if (order.Count + additions.Count < liveCount)
            {
                for (int position = 0; position < liveCount; ++position)
                {
                    if (!placed[position])
                    {
                        order.Add(position);
                    }
                }
            }

            for (int index = additions.Count - 1; 0 <= index; --index)
            {
                order.Add(additions[index]);
            }

            return false;
        }

        /// <summary>
        /// Reports whether removed entries make up enough of the history to pay for a cleanup.
        /// </summary>
        internal static bool HasStaleAdditions<T>(List<T> added, int liveCount)
        {
            return added != null && liveCount + AdditionHistorySlack < added.Count / 2;
        }

        /// <summary>
        /// Reduces the history to the newest addition of each live entry.
        /// </summary>
        internal static void DropStaleAdditions<T>(
            List<T> live,
            IEqualityComparer<T> equality,
            IComparer<T> ordering,
            List<T> added
        )
        {
            using PooledResource<Dictionary<T, int>> positionsLease = DictionaryBuffer<T, int>
                .GetDictionaryPool(equality)
                .Get(out Dictionary<T, int> hashed);
            using PooledArray<bool> placedLease = SystemArrayPool<bool>.Get(
                live.Count,
                clearArray: true,
                out bool[] placed
            );
            using PooledResource<List<int>> additionsLease = Buffers<int>.List.Get(
                out List<int> additions
            );
            int nullPosition = IndexLive(live, ordering, hashed);

            CollectAdditions(live, ordering, hashed, nullPosition, added, placed, additions);
            added.Clear();
            for (int index = additions.Count - 1; 0 <= index; --index)
            {
                added.Add(live[additions[index]]);
            }
        }

        private static void CollectAdditions<T>(
            List<T> live,
            IComparer<T> ordering,
            Dictionary<T, int> hashed,
            int nullPosition,
            List<T> added,
            bool[] placed,
            List<int> additions
        )
        {
            if (added == null)
            {
                return;
            }

            for (int index = added.Count - 1; 0 <= index; --index)
            {
                int position = Find(added[index], live, ordering, hashed, nullPosition);
                if (0 <= position && !placed[position])
                {
                    placed[position] = true;
                    additions.Add(position);
                }
            }
        }

        private static int IndexLive<T>(
            List<T> live,
            IComparer<T> ordering,
            Dictionary<T, int> hashed
        )
        {
            int nullPosition = -1;
            int liveCount = live.Count;
            for (int position = 0; position < liveCount; ++position)
            {
                T item = live[position];
                if (item is null)
                {
                    nullPosition = position;
                }
                else if (ordering == null)
                {
                    hashed.TryAdd(item, position);
                }
            }

            return nullPosition;
        }

        private static int Find<T>(
            T item,
            List<T> live,
            IComparer<T> ordering,
            Dictionary<T, int> hashed,
            int nullPosition
        )
        {
            if (item is null)
            {
                return nullPosition;
            }

            if (ordering != null)
            {
                return live.BinarySearch(item, ordering);
            }

            return hashed.TryGetValue(item, out int position) ? position : -1;
        }
    }
}
