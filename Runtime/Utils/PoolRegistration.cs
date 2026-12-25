// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Threading;

    /// <summary>Holds a registered pool weakly and links to the registration made before it.</summary>
    /// <remarks>Writes happen under the registry lock; reads need no lock.</remarks>
    internal sealed class PoolRegistration
    {
        internal WeakReference<GlobalPoolRegistry.IPurgeable> Pool { get; }

        internal PoolRegistration Older
        {
            get => Volatile.Read(ref _older);
            set => Volatile.Write(ref _older, value);
        }

        internal bool IsRemoved
        {
            get => Volatile.Read(ref _isRemoved);
            set => Volatile.Write(ref _isRemoved, value);
        }

        private PoolRegistration _older;
        private bool _isRemoved;

        internal PoolRegistration(GlobalPoolRegistry.IPurgeable pool, PoolRegistration older)
        {
            Pool = new WeakReference<GlobalPoolRegistry.IPurgeable>(pool);
            _older = older;
        }
    }
}
