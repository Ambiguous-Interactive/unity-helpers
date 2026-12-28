// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    /// <summary>Supplies collection counts for the standalone sampler tests.</summary>
    internal static class GC
    {
        internal static int Count { get; set; }

        internal static int Reads { get; private set; }

        internal static Exception Failure { get; set; }

        internal static int CollectionCount(int generation)
        {
            if (generation != 0)
            {
                throw new ArgumentOutOfRangeException(nameof(generation));
            }
            ++Reads;
            if (Failure != null)
            {
                throw Failure;
            }
            return Count;
        }

        internal static void Reset()
        {
            Count = 0;
            Reads = 0;
            Failure = null;
        }
    }
}
