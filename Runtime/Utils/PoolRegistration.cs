// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;

    /// <summary>Pairs a weakly held pool with the order it was registered in.</summary>
    internal readonly struct PoolRegistration
    {
        internal WeakReference<GlobalPoolRegistry.IPurgeable> Pool { get; }

        internal long Id { get; }

        internal PoolRegistration(WeakReference<GlobalPoolRegistry.IPurgeable> pool, long id)
        {
            Pool = pool;
            Id = id;
        }
    }
}
