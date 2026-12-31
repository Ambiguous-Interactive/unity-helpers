// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections.Generic;

    internal static class SetBuffers<T>
    {
        internal static HostPool<HashSet<T>> GetHashSetPool(IEqualityComparer<T> comparer)
        {
            return new HostPool<HashSet<T>>(() => new HashSet<T>(comparer));
        }
    }
}
