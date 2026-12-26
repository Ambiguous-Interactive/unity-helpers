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
            int dot = stem.IndexOf('.');
            if (0 <= dot)
            {
                stem = stem.Slice(0, dot);
            }

            return stem.Equals("CON".AsSpan(), StringComparison.OrdinalIgnoreCase)
                || stem.Equals("PRN".AsSpan(), StringComparison.OrdinalIgnoreCase)
                || stem.Equals("AUX".AsSpan(), StringComparison.OrdinalIgnoreCase)
                || stem.Equals("NUL".AsSpan(), StringComparison.OrdinalIgnoreCase)
                || (
                    stem.Length == 4
                    && (
                        stem.StartsWith("COM".AsSpan(), StringComparison.OrdinalIgnoreCase)
                        || stem.StartsWith("LPT".AsSpan(), StringComparison.OrdinalIgnoreCase)
                    )
                    && stem[3] is >= '0' and <= '9'
                );
        }
    }
}
