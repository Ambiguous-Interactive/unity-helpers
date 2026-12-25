// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    /// <summary>Replaces the system stopwatch for code in this namespace, so a test sets the time.</summary>
    internal static class Stopwatch
    {
        internal const long Frequency = 10000000;

        internal static long Now { get; set; }

        internal static long GetTimestamp()
        {
            return Now;
        }
    }
}
