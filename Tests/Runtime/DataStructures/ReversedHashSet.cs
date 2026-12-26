// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System.Collections.Generic;

    /// <summary>A hash set that enumerates its newest item first when it is used as an interface.</summary>
    internal sealed class ReversedHashSet : HashSet<int>, IEnumerable<int>
    {
        IEnumerator<int> IEnumerable<int>.GetEnumerator()
        {
            List<int> items = new();
            foreach (int item in this)
            {
                items.Add(item);
            }

            items.Reverse();
            return ((IEnumerable<int>)items).GetEnumerator();
        }
    }
}
