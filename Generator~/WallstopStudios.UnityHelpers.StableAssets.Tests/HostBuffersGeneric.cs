// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System.Collections.Generic;

    public static class Buffers<T>
    {
        public static readonly HostPool<List<T>> List = new(
            static () => new List<T>(),
            static list => list.Clear()
        );

        public static readonly HostPool<HashSet<T>> HashSet = new(
            static () => new HashSet<T>(),
            static set => set.Clear()
        );

        public static PooledResource<List<T>> GetList(int capacity, out List<T> list)
        {
            PooledResource<List<T>> pooled = List.Get(out list);
            if (list.Capacity < capacity)
            {
                list.Capacity = capacity;
            }
            return pooled;
        }
    }
}
