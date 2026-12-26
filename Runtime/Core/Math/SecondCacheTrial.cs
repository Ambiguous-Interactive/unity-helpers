// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Math
{
    /// <summary>Exists only to measure how CI handles a new runtime file.</summary>
    internal static class SecondCacheTrial
    {
        /// <summary>Doubles a value and adds one.</summary>
        /// <param name="value">The value to change.</param>
        /// <returns>Two times <paramref name="value"/> plus one.</returns>
        public static int DoubleAndAddOne(int value)
        {
            return value * 2 + 1;
        }
    }
}
