// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    /// <summary>A signed 64-bit enum that uses both ends of its range.</summary>
    public enum JsonRange : long
    {
        /// <summary>The default.</summary>
        Zero = 0,

        /// <summary>The lowest value.</summary>
        Lowest = long.MinValue,

        /// <summary>The highest value.</summary>
        Highest = long.MaxValue,
    }
}
