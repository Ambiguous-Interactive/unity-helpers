// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections;
    using System.Collections.Generic;

    /// <summary>A set storage of another kind, which can only be enumerated and not copied.</summary>
    internal sealed class ListedSet : ISet<int>
    {
        public int Count => _items.Count;

        public bool IsReadOnly => false;

        private readonly List<int> _items = new();

        public bool Add(int item)
        {
            if (_items.Contains(item))
            {
                return false;
            }

            _items.Add(item);
            return true;
        }

        void ICollection<int>.Add(int item)
        {
            Add(item);
        }

        public bool Remove(int item)
        {
            return _items.Remove(item);
        }

        public bool Contains(int item)
        {
            return _items.Contains(item);
        }

        public void Clear()
        {
            _items.Clear();
        }

        public void CopyTo(int[] array, int arrayIndex)
        {
            throw new NotSupportedException();
        }

        public void UnionWith(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public void IntersectWith(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public void ExceptWith(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public void SymmetricExceptWith(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool IsSubsetOf(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool IsSupersetOf(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool IsProperSubsetOf(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool IsProperSupersetOf(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool Overlaps(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public bool SetEquals(IEnumerable<int> other)
        {
            throw new NotSupportedException();
        }

        public IEnumerator<int> GetEnumerator()
        {
            return ((IEnumerable<int>)_items).GetEnumerator();
        }

        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}
