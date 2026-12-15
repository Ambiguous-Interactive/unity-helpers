// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Extension;

    /// <summary>Provides a cached, read-only view of an enum's declared values.</summary>
    /// <typeparam name="T">The enum type.</typeparam>
    public static class EnumValues<T>
        where T : struct, Enum
    {
        /// <summary>Gets all declared values in unsigned numeric order, retaining aliases.</summary>
        public static ReadOnlySpan<T> Values => EnumValuesCache<T>.Values;

        /// <summary>Gets the bitwise OR of every declared value bit pattern.</summary>
        public static T AllFlags => CachedAllFlags;

        private static readonly T CachedAllFlags = ComputeAllFlags();

        /// <summary>Checks whether the value is declared, without boxing or accepting undeclared flags combinations.</summary>
        public static bool IsDefined(T value)
        {
            return EnumMembershipCache<T>.IsDefined(value);
        }

        private static T ComputeAllFlags()
        {
            ReadOnlySpan<T> values = EnumValues<T>.Values;
            ulong mask = 0UL;
            foreach (T value in values)
            {
                if (EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong bits))
                {
                    mask |= bits;
                }
            }

            if (EnumNumericHelper<T>.TryConvertFromUInt64(mask, out T result))
            {
                return result;
            }

            return default;
        }
    }
}
