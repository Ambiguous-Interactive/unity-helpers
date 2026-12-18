// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;

    public readonly struct PooledResource<T> : IDisposable, IEquatable<PooledResource<T>>
    {
        public readonly T resource;
        private readonly Action<T> _onDispose;
        private readonly DisposalLease _lease;

        public PooledResource(T resource, Action<T> onDispose)
        {
            this.resource = resource;
            _onDispose = onDispose;
            _lease = onDispose == null ? default : DisposalLeases.Acquire();
        }

        public void Dispose()
        {
            if (!_lease.TryClaim())
            {
                return;
            }

            _onDispose?.Invoke(resource);
        }

        public bool Equals(PooledResource<T> other)
        {
            return EqualityComparer<T>.Default.Equals(resource, other.resource)
                && Equals(_onDispose, other._onDispose)
                && _lease.Equals(other._lease);
        }

        public override bool Equals(object obj)
        {
            return obj is PooledResource<T> other && Equals(other);
        }

        public override int GetHashCode()
        {
            return WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                resource,
                _onDispose,
                _lease
            );
        }
    }
}
