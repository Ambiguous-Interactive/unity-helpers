// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;

    /// <summary>Holds a pooled test resource until its lease is disposed.</summary>
    public readonly struct PooledResource<T> : IDisposable, IEquatable<PooledResource<T>>
    {
        internal bool IsHeld => _lease.IsHeld;

        /// <summary>The pooled resource instance.</summary>
        public readonly T resource;
        private readonly Action<T> _onDispose;
        private readonly DisposalLease _lease;

        /// <summary>Wraps a resource with its return callback and a single-disposal lease.</summary>
        public PooledResource(T resource, Action<T> onDispose)
        {
            this.resource = resource;
            _onDispose = onDispose;
            _lease = onDispose == null ? default : DisposalLeases.Acquire();
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (!_lease.TryClaim())
            {
                return;
            }

            _onDispose?.Invoke(resource);
        }

        /// <inheritdoc />
        public bool Equals(PooledResource<T> other)
        {
            return EqualityComparer<T>.Default.Equals(resource, other.resource)
                && Equals(_onDispose, other._onDispose)
                && _lease.Equals(other._lease);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is PooledResource<T> other && Equals(other);
        }

        /// <inheritdoc />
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
