// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;

    /// <summary>Reuses test objects without allocating storage on each rent or return.</summary>
    public sealed class HostPool<T>
        where T : class
    {
        private readonly Stack<T> _items;
        private readonly object _gate = new();
        private readonly Func<T> _producer;
        private readonly Action<T> _onRelease;

        /// <summary>Creates a pool with the supplied producer and release callback.</summary>
        public HostPool(Func<T> producer, Action<T> onRelease = null)
        {
            _producer = producer;
            _onRelease = onRelease;
            _items = new Stack<T>();
        }

        /// <summary>Rents a pooled item or creates one when the pool is empty.</summary>
        public PooledResource<T> Get(out T item)
        {
            lock (_gate)
            {
                if (!_items.TryPop(out item))
                {
                    item = null;
                }
            }

            if (item == null)
            {
                item = _producer();
            }

            return new PooledResource<T>(item, Return);
        }

        private void Return(T item)
        {
            _onRelease?.Invoke(item);
            lock (_gate)
            {
                _items.Push(item);
            }
        }
    }
}
