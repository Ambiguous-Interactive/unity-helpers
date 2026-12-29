// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Utils
{
    using System;
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Extension;
#if UNITY_EDITOR
    using UnityEditor;
#endif

    /// <summary>
    /// Orders Unity objects by case-insensitive name prefix and trailing ASCII number.
    /// </summary>
    /// <typeparam name="T">The object type being ordered.</typeparam>
    /// <remarks>
    /// A prefix sorts before its numbered variants, so Item, Item2, Item10 and Item1Z appear
    /// in that order. Suffixes of any length are compared without integer conversion.
    /// Null and destroyed objects compare equal and precede live objects.
    /// </remarks>
    public sealed class UnityObjectNameComparer<T> : IComparer<T>
        where T : UnityEngine.Object
    {
        /// <summary>The shared, stateless comparer instance.</summary>
        public static readonly UnityObjectNameComparer<T> Instance = new();

        private UnityObjectNameComparer() { }

        private static int CompareNatural(string nameA, string nameB)
        {
            int digitsA = TrailingDigitRunStart(nameA);
            int digitsB = TrailingDigitRunStart(nameB);

            // Whole-name comparisons for mixed pairs would make Entry2, Entry10 and Entry1Z cycle.
            int prefixComparison = nameA
                .AsSpan(0, digitsA)
                .CompareTo(nameB.AsSpan(0, digitsB), StringComparison.OrdinalIgnoreCase);
            if (prefixComparison != 0)
            {
                return prefixComparison;
            }

            return CompareDigitRuns(nameA, digitsA, nameB, digitsB);
        }

        // Only ASCII digits participate in numeric ordering; other Unicode digits remain text.
        private static int TrailingDigitRunStart(string name)
        {
            int index = name.Length;
            while (0 < index && IsAsciiDigit(name[index - 1]))
            {
                --index;
            }

            return index;
        }

        private static int CompareDigitRuns(string nameA, int startA, string nameB, int startB)
        {
            int significantA = SkipLeadingZeros(nameA, startA);
            int significantB = SkipLeadingZeros(nameB, startB);

            int lengthA = nameA.Length - significantA;
            int lengthB = nameB.Length - significantB;
            if (lengthA != lengthB)
            {
                return lengthA < lengthB ? -1 : 1;
            }

            return string.CompareOrdinal(nameA, significantA, nameB, significantB, lengthA);
        }

        private static int SkipLeadingZeros(string name, int start)
        {
            int index = start;
            int lastIndex = name.Length - 1;
            while (index < lastIndex && name[index] == '0')
            {
                ++index;
            }

            return index;
        }

        private static bool IsAsciiDigit(char character)
        {
            return character is >= '0' and <= '9';
        }

        /// <summary>
        /// Compares two Objects by name, then by asset path, then by instance id.
        /// </summary>
        /// <param name="x">The left Object.</param>
        /// <param name="y">The right Object.</param>
        /// <returns>A negative value when <paramref name="x"/> orders first, positive when it orders last, zero when neither does.</returns>
        public int Compare(T x, T y)
        {
            // Unity can reuse an unloaded asset's ID for a new live wrapper.
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (y == null)
            {
                return x == null ? 0 : 1;
            }

            if (x == null)
            {
                return -1;
            }

            int comparison = CompareNatural(x.name, y.name);
            if (comparison != 0)
            {
                return comparison;
            }

#if UNITY_EDITOR
            comparison = string.Compare(
                AssetDatabase.GetAssetOrScenePath(x),
                AssetDatabase.GetAssetOrScenePath(y),
                StringComparison.OrdinalIgnoreCase
            );
#endif
            if (comparison == 0)
            {
                return x.GetUnityObjectId().CompareTo(y.GetUnityObjectId());
            }

            return comparison;
        }
    }
}
