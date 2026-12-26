// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    internal static class PortableFileName
    {
        /* Both callers already restrict the alphabet. Check the component before
           the first period, even when an extension follows the device name. */
        internal static bool HasReservedDeviceStem(ReadOnlySpan<char> stem)
        {
            if (stem.Length < 3)
            {
                return false;
            }

            // A longer name only matches when the first component ends at a device boundary.
            if (stem.Length == 3 || stem[3] == '.')
            {
                ReadOnlySpan<char> prefix = stem.Slice(0, 3);
                return prefix.Equals("CON".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    || prefix.Equals("PRN".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    || prefix.Equals("AUX".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    || prefix.Equals("NUL".AsSpan(), StringComparison.OrdinalIgnoreCase);
            }

            return stem[3] is >= '0' and <= '9'
                && (stem.Length == 4 || stem[4] == '.')
                && (
                    stem.StartsWith("COM".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    || stem.StartsWith("LPT".AsSpan(), StringComparison.OrdinalIgnoreCase)
                );
        }
    }
}
