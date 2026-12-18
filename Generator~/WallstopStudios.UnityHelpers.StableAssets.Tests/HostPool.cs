// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Concurrent;

    public sealed class HostPool<T>
    {
        private readonly ConcurrentStack<T> _items = new();
        private readonly Func<T> _producer;
        private readonly Action<T> _onRelease;

        public HostPool(Func<T> producer, Action<T> onRelease = null)
        {
            _producer = producer;
            _onRelease = onRelease;
        }

        public PooledResource<T> Get(out T item)
        {
            if (!_items.TryPop(out item))
            {
                item = _producer();
            }

            return new PooledResource<T>(item, Return);
        }

        private void Return(T item)
        {
            _onRelease?.Invoke(item);
            _items.Push(item);
        }
    }
}
