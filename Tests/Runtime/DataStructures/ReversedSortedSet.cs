// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System.Collections.Generic;

    /// <summary>A sorted set that enumerates its largest item first when it is used as an interface.</summary>
    internal sealed class ReversedSortedSet : SortedSet<int>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator()
        {
            return Reverse().GetEnumerator();
        }
    }
}
