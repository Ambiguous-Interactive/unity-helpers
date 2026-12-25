// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.DataStructure.Adapters
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Holds the unsaved additions of a collection by entry, so that a removal finds its entry at once.
    /// </summary>
    /// <remarks>
    /// A collection lists its additions. It moves them here only when it removes an entry that is not
    /// among the newest ones of a long list, and it moves them back when it saves.
    /// </remarks>
    internal sealed class AdditionIndex<T>
    {
        private const int SearchLimit = 32;
        private const long NotAdded = -1;

        private static readonly Comparison<KeyValuePair<T, long>> OldestFirst = (left, right) =>
            left.Value.CompareTo(right.Value);

        internal bool IsActive => _hashed != null || _sorted != null;

        private PooledResource<Dictionary<T, long>> _hashedLease;
        private PooledResource<SortedDictionary<T, long>> _sortedLease;
        private Dictionary<T, long> _hashed;
        private SortedDictionary<T, long> _sorted;
        private long _nullPosition = NotAdded;
        private long _nextPosition;

        /// <summary>
        /// Removes an entry from the list when it is among the newest additions.
        /// </summary>
        /// <returns><c>false</c> when the list is too long to search and may still hold the entry.</returns>
        internal static bool TryRemoveRecent(
            List<T> added,
            T item,
            IEqualityComparer<T> equality,
            IComparer<T> ordering
        )
        {
            bool removesNull = SavedEntryOrder.IsNull(item);
            int count = added.Count;
            int oldest = Math.Max(0, count - SearchLimit);
            for (int index = count - 1; oldest <= index; --index)
            {
                T candidate = added[index];
                bool found;
                // A hash set never compares null with another entry, so a comparer may refuse null.
                if (removesNull || SavedEntryOrder.IsNull(candidate))
                {
                    found = removesNull && SavedEntryOrder.IsNull(candidate);
                }
                else
                {
                    found =
                        ordering == null
                            ? equality.Equals(candidate, item)
                            : ordering.Compare(candidate, item) == 0;
                }

                if (found)
                {
                    added.RemoveAt(index);
                    return true;
                }
            }

            return oldest == 0;
        }

        /// <summary>
        /// Takes over every addition of the list, oldest first.
        /// </summary>
        internal void MoveFrom(List<T> added, IEqualityComparer<T> equality, IComparer<T> ordering)
        {
            if (ordering == null)
            {
                _hashedLease = DictionaryBuffer<T, long>
                    .GetDictionaryPool(equality)
                    .Get(out _hashed);
            }
            else
            {
                _sortedLease = DictionaryBuffer<T, long>
                    .GetSortedDictionaryPool(ordering)
                    .Get(out _sorted);
            }

            foreach (T item in added)
            {
                Add(item);
            }

            added.Clear();
        }

        /// <summary>
        /// Gives every addition back to the list, oldest first.
        /// </summary>
        internal void MoveTo(List<T> added)
        {
            using PooledResource<List<KeyValuePair<T, long>>> entriesLease = Buffers<
                KeyValuePair<T, long>
            >.List.Get(out List<KeyValuePair<T, long>> entries);
            if (_hashed != null)
            {
                foreach (KeyValuePair<T, long> entry in _hashed)
                {
                    entries.Add(entry);
                }
            }
            else if (_sorted != null)
            {
                foreach (KeyValuePair<T, long> entry in _sorted)
                {
                    entries.Add(entry);
                }
            }

            if (_nullPosition != NotAdded)
            {
                entries.Add(new KeyValuePair<T, long>(default, _nullPosition));
            }

            entries.Sort(OldestFirst);
            foreach (KeyValuePair<T, long> entry in entries)
            {
                added.Add(entry.Key);
            }

            Clear();
        }

        internal void Add(T item)
        {
            long position = _nextPosition;
            ++_nextPosition;
            // A dictionary refuses a null key, but a set can hold null.
            if (SavedEntryOrder.IsNull(item))
            {
                _nullPosition = position;
            }
            else if (_hashed != null)
            {
                _hashed[item] = position;
            }
            else
            {
                _sorted[item] = position;
            }
        }

        internal void Remove(T item)
        {
            if (SavedEntryOrder.IsNull(item))
            {
                _nullPosition = NotAdded;
            }
            else if (_hashed != null)
            {
                _hashed.Remove(item);
            }
            else
            {
                _sorted.Remove(item);
            }

            int count = _hashed != null ? _hashed.Count : _sorted.Count;
            if (count == 0 && _nullPosition == NotAdded)
            {
                Clear();
            }
        }

        /// <summary>
        /// Removes every addition that the collection no longer holds.
        /// </summary>
        /// <remarks>
        /// Null can stay: it keeps nothing alive, a save ignores it, and a comparer may refuse it.
        /// </remarks>
        internal void RemoveMissing(ISet<T> live)
        {
            using PooledResource<List<T>> missingLease = Buffers<T>.List.Get(out List<T> missing);
            if (_hashed != null)
            {
                foreach (KeyValuePair<T, long> entry in _hashed)
                {
                    if (!live.Contains(entry.Key))
                    {
                        missing.Add(entry.Key);
                    }
                }
            }
            else
            {
                foreach (KeyValuePair<T, long> entry in _sorted)
                {
                    if (!live.Contains(entry.Key))
                    {
                        missing.Add(entry.Key);
                    }
                }
            }

            foreach (T item in missing)
            {
                Remove(item);
            }
        }

        internal void Clear()
        {
            _hashed = null;
            _sorted = null;
            _hashedLease.Dispose();
            _hashedLease = default;
            _sortedLease.Dispose();
            _sortedLease = default;
            _nullPosition = NotAdded;
            _nextPosition = 0;
        }
    }
}
