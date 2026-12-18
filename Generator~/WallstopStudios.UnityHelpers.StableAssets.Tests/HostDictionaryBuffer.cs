// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections.Generic;

    /// <summary>Host-test pools for dictionary instances.</summary>
    public static class DictionaryBuffer<TKey, TValue>
    {
        /// <summary>Pool for reusable dictionaries.</summary>
        public static readonly HostPool<Dictionary<TKey, TValue>> Dictionary = new(
            static () => new Dictionary<TKey, TValue>(),
            static dictionary => dictionary.Clear()
        );
    }
}
