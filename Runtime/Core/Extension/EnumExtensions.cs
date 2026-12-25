// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

// ReSharper disable StaticMemberInGenericType
namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Buffers;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Reflection;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Threading;
    using Attributes;
    using Helper;

    /// <summary>
    /// Internal cache data structure for storing enum name mappings optimized for fast lookup.
    /// </summary>
    internal sealed class EnumNameCacheData
    {
        public readonly string[] namesArray;
        public readonly Dictionary<ulong, string> namesDict;
        public readonly bool useArray;
        public readonly ulong minValue;
        public readonly int arrayLength;
        public readonly int combinationCount;
        public readonly ulong combinationMask;
        public readonly ulong combinationBits;
        public string[] combinationNames;

        public EnumNameCacheData(
            string[] namesArray,
            Dictionary<ulong, string> namesDict,
            bool useArray,
            ulong minValue,
            int arrayLength,
            int combinationCount,
            ulong combinationMask,
            ulong combinationBits
        )
        {
            this.namesArray = namesArray;
            this.namesDict = namesDict;
            this.useArray = useArray;
            this.minValue = minValue;
            this.arrayLength = arrayLength;
            this.combinationCount = combinationCount;
            this.combinationMask = combinationMask;
            this.combinationBits = combinationBits;
        }
    }

    /// <summary>
    /// Provides high-performance cached enum name lookups with zero allocation for frequently accessed enum values.
    /// </summary>
    /// <typeparam name="T">The unmanaged enum type to cache names for.</typeparam>
    /// <remarks>
    /// Uses an array for small ranges and a dictionary, sized once for the declared values, for larger enums.
    /// Flag masks below 256 extend the name window from zero through the full mask.
    /// Other flags enums with at most eight distinct declared bits cache each combination of those bits on first use, so at most 256 names.
    /// Names are published atomically when first requested.
    /// Every name equals the running backend's <c>ToString("G")</c>, including its choice between members that share a value.
    /// </remarks>
    public static class EnumNameCache<T>
        where T : unmanaged, Enum
    {
        private const int MaximumCombinations = 256;

        private static readonly EnumNameCacheData Cache;
        private static readonly string[] DeclaredNames = Enum.GetNames(typeof(T));

        static EnumNameCache()
        {
            ReadOnlySpan<T> values = EnumValues<T>.Values;
            string[] names = DeclaredNames;
            int valueCount = values.Length;

            /*
                Reuse the declared name unless any member is an alias. The runtime then chooses the
                spelling, and two names for zero in a flags enum also change how it formats other
                members.
            */
            bool hasAliases = HasAliasedValues(values);
            bool isFlags = typeof(T).IsDefined(typeof(FlagsAttribute), inherit: false);
            int flagWindowLength = isFlags ? GetSmallFlagWindowLength(values) : 0;

            bool useArray = EnumLookupStrategy<T>.TryComputeArrayWindow(
                values,
                out ulong windowMinValue,
                out int windowLength
            );

            string[] namesArray;
            Dictionary<ulong, string> namesDict;
            ulong minValue;
            int arrayLength;

            if (useArray)
            {
                minValue = flagWindowLength == 0 ? windowMinValue : 0UL;
                arrayLength = flagWindowLength == 0 ? windowLength : flagWindowLength;
                namesArray = new string[arrayLength];

                // Aliased types leave every slot empty; the first read stores the runtime's choice.
                if (!hasAliases)
                {
                    for (int i = 0; i < valueCount; ++i)
                    {
                        if (EnumNumericHelper<T>.TryConvertToUInt64(values[i], out ulong key))
                        {
                            // Unsigned subtraction must match lookups for enum windows crossing zero.
                            ulong index = unchecked(key - minValue);
                            if (index < (ulong)arrayLength)
                            {
                                namesArray[index] = names[i];
                            }
                        }
                    }
                }
                namesDict = null;
            }
            else
            {
                /*
                    Nothing writes to this table after construction, so readers need no locks. In
                    an ordinary enum an alias changes only the names of its own value.
                */
                namesDict = new Dictionary<ulong, string>(valueCount);
                bool formatEveryValue = hasAliases && isFlags;

                for (int i = 0; i < valueCount; ++i)
                {
                    T value = values[i];
                    if (
                        !EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key)
                        || namesDict.ContainsKey(key)
                    )
                    {
                        continue;
                    }

                    // Values are sorted, so the next one shows whether this one has another name.
                    bool runtimeChooses =
                        formatEveryValue
                        || (
                            i + 1 < valueCount
                            && EnumNumericHelper<T>.TryConvertToUInt64(
                                values[i + 1],
                                out ulong next
                            )
                            && next == key
                        );
                    namesDict.Add(key, runtimeChooses ? value.ToString("G") : names[i]);
                }
                namesArray = null;
                minValue = 0;
                arrayLength = 0;
            }

            int combinationCount = 0;
            ulong combinationMask = 0;
            ulong combinationBits = 0;
            if (isFlags && flagWindowLength == 0)
            {
                combinationCount = CountCombinations(
                    values,
                    out combinationMask,
                    out combinationBits
                );
            }
            Cache = new EnumNameCacheData(
                namesArray,
                namesDict,
                useArray,
                minValue,
                arrayLength,
                combinationCount,
                combinationMask,
                combinationBits
            );
        }

        /// <summary>Parses a declared name using the requested string comparison.</summary>
        /// <remarks>Names matching distinct values under the selected comparison are ambiguous and fail. Undefined comparison values fail.</remarks>
        public static bool TryParse(
            ReadOnlySpan<char> name,
            out T value,
            StringComparison comparison = StringComparison.Ordinal
        )
        {
            if ((uint)StringComparison.OrdinalIgnoreCase < (uint)comparison)
            {
                value = default;
                return false;
            }
            return TryParseDeclaredName(name, comparison, out value, out _);
        }

        /// <summary>Parses a declared name using ordinal comparison and optional case folding.</summary>
        public static bool TryParse(ReadOnlySpan<char> name, out T value, bool ignoreCase)
        {
            return TryParse(
                name,
                out value,
                ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            );
        }

        /// <summary>Parses a declared name first, then falls back to the runtime's enum parsing rules.</summary>
        /// <remarks>The declared-name fast path allocates nothing. Fallback accepts numeric text, surrounding whitespace and comma-separated names, and may allocate a string. Undefined comparisons fail closed.</remarks>
        public static bool TryParseWithFallback(
            ReadOnlySpan<char> text,
            out T value,
            bool ignoreCase = false
        )
        {
            return TryParseWithFallback(
                text,
                out value,
                ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal
            );
        }

        /// <summary>Parses a declared name with the requested comparison, then falls back to runtime enum parsing for ordinal comparisons.</summary>
        /// <remarks>Fallback accepts numeric text, surrounding whitespace and comma-separated flag names; ambiguous case-insensitive tokens in padded or comma-separated input fail. Culture comparisons parse declared names only; undefined comparisons fail closed. Failure resets the output to default.</remarks>
        public static bool TryParseWithFallback(
            ReadOnlySpan<char> text,
            out T value,
            StringComparison comparison
        )
        {
            if ((uint)StringComparison.OrdinalIgnoreCase < (uint)comparison)
            {
                value = default;
                return false;
            }

            if (TryParseDeclaredName(text, comparison, out value, out bool ambiguous))
            {
                return true;
            }

            if (
                ambiguous
                || !EnumValues.CanUseFallback(text, comparison, DeclaredNames, EnumValues<T>.Values)
            )
            {
                value = default;
                return false;
            }

            return TryParseFallback(
                text,
                comparison == StringComparison.OrdinalIgnoreCase,
                out value
            );
        }

        /// <summary>Returns the cached general-format name when the value is in the cache window.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string ToCachedName(T value)
        {
            if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key))
            {
                return value.ToString("G");
            }

            EnumNameCacheData cache = Cache;
            if (cache.useArray && cache.namesArray != null)
            {
                ulong index = key - cache.minValue;
                if (index < (ulong)cache.arrayLength)
                {
                    string existing = cache.namesArray[index];
                    if (existing != null)
                    {
                        return existing;
                    }

                    string generated = value.ToString("G");
                    string prior = Interlocked.CompareExchange(
                        ref cache.namesArray[index],
                        generated,
                        null
                    );
                    return prior ?? generated;
                }
            }

            Dictionary<ulong, string> namesDict = cache.namesDict;
            if (namesDict != null)
            {
                if (namesDict.TryGetValue(key, out string name))
                {
                    return name;
                }
            }

            return FormatUndeclared(value, key, cache);
        }

        private static string FormatUndeclared(T value, ulong key, EnumNameCacheData cache)
        {
            if (cache.combinationCount == 0 || (key & ~cache.combinationMask) != 0)
            {
                return value.ToString("G");
            }

            // One index bit per declared bit bounds the table, however far apart the bits are.
            int index = 0;
            int indexBit = 1;
            for (ulong bits = cache.combinationBits; bits != 0; bits &= bits - 1)
            {
                if ((key & bits & (0UL - bits)) != 0)
                {
                    index |= indexBit;
                }
                indexBit <<= 1;
            }

            string[] names = Volatile.Read(ref cache.combinationNames);
            if (names == null)
            {
                string[] created = new string[cache.combinationCount];
                names = Interlocked.CompareExchange(ref cache.combinationNames, created, null)
                    ?? created;
            }

            string existing = Volatile.Read(ref names[index]);
            if (existing != null)
            {
                return existing;
            }

            string generated = value.ToString("G");
            return Interlocked.CompareExchange(ref names[index], generated, null) ?? generated;
        }

        private static int CountCombinations(
            ReadOnlySpan<T> values,
            out ulong mask,
            out ulong distinctBits
        )
        {
            ulong declared = 0;
            foreach (T value in values)
            {
                if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key))
                {
                    mask = 0;
                    distinctBits = 0;
                    return 0;
                }
                declared |= key;
            }

            // A negative member also sets every bit above its own width. Those copies are not flags.
            T sample = default;
            ReadOnlySpan<T> single = MemoryMarshal.CreateReadOnlySpan(ref sample, 1);
            int width = 8 * MemoryMarshal.AsBytes(single).Length;
            ulong distinct = declared & (ulong.MaxValue >> (64 - width));

            int count = 1;
            for (ulong bits = distinct; bits != 0; bits &= bits - 1)
            {
                count <<= 1;
                if (MaximumCombinations < count)
                {
                    mask = 0;
                    distinctBits = 0;
                    return 0;
                }
            }
            mask = declared;
            distinctBits = distinct;
            return count;
        }

        private static int GetSmallFlagWindowLength(ReadOnlySpan<T> values)
        {
            ulong mask = 0;
            foreach (T value in values)
            {
                if (
                    !EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key)
                    || EnumLookupStrategy<T>.MaximumArrayLength <= key
                )
                {
                    return 0;
                }
                mask |= key;
            }

            return (int)mask + 1;
        }

        private static bool HasAliasedValues(ReadOnlySpan<T> values)
        {
            int valueCount = values.Length;
            for (int i = 1; i < valueCount; ++i)
            {
                if (
                    !EnumNumericHelper<T>.TryConvertToUInt64(values[i - 1], out ulong previous)
                    || !EnumNumericHelper<T>.TryConvertToUInt64(values[i], out ulong current)
                    || previous == current
                )
                {
                    return true;
                }
            }
            return false;
        }

        private static bool TryParseDeclaredName(
            ReadOnlySpan<char> name,
            StringComparison comparison,
            out T value,
            out bool ambiguous
        )
        {
            return EnumValues.TryParseDeclaredName(
                name,
                comparison,
                DeclaredNames,
                EnumValues<T>.Values,
                out value,
                out ambiguous
            );
        }

        private static bool TryParseFallback(ReadOnlySpan<char> text, bool ignoreCase, out T value)
        {
            string textString = text.ToString();
            if (Enum.TryParse(textString, ignoreCase, out T parsed))
            {
                value = parsed;
                return true;
            }

            value = default;
            return false;
        }
    }

    /// <summary>
    /// Internal cache data structure for storing enum display name mappings from EnumDisplayNameAttribute.
    /// </summary>
    internal sealed class EnumDisplayNameCacheData
    {
        public readonly string[] namesArray;
        public readonly ConcurrentDictionary<ulong, string> namesDict;
        public readonly bool useArray;
        public readonly ulong minValue;
        public readonly int arrayLength;
        public readonly bool isFlags;
        public readonly ulong[] flagKeys;
        public readonly string[] flagNames;
        public readonly int flagCount;

        public EnumDisplayNameCacheData(
            string[] namesArray,
            ConcurrentDictionary<ulong, string> namesDict,
            bool useArray,
            ulong minValue,
            int arrayLength,
            bool isFlags,
            ulong[] flagKeys,
            string[] flagNames,
            int flagCount
        )
        {
            this.namesArray = namesArray;
            this.namesDict = namesDict;
            this.useArray = useArray;
            this.minValue = minValue;
            this.arrayLength = arrayLength;
            this.isFlags = isFlags;
            this.flagKeys = flagKeys;
            this.flagNames = flagNames;
            this.flagCount = flagCount;
        }
    }

    /// <summary>
    /// Provides high-performance cached enum display name lookups using EnumDisplayNameAttribute values.
    /// </summary>
    /// <typeparam name="T">The unmanaged enum type to cache display names for.</typeparam>
    /// <remarks>
    /// Uses reflection to extract EnumDisplayNameAttribute values at startup, then caches for fast access.
    /// Falls back to field name if attribute is not present.
    /// When members share a value, the first declared label supplies the text for exact and composed results; if none has a label, the first declared name does.
    /// Uses array-based lookup for enums with small ranges (≤256 values) and dictionary-based lookup for larger enums.
    /// Undeclared flags combinations compose the fewest declared display names covering every bit in declaration order joined with ", "; undeclared bits fall back to the runtime format.
    /// Thread-safe with concurrent dictionary operations.
    /// Performance: O(1) lookups for both array and dictionary strategies.
    /// </remarks>
    public static class EnumDisplayNameCache<T>
        where T : unmanaged, Enum
    {
        private const string FlagSeparator = ", ";
        private const int MaxCompositionSearchNodes = 16384;
        private static readonly EnumDisplayNameCacheData Cache;

        static EnumDisplayNameCache()
        {
            Type type = typeof(T);
            bool isFlags = type.IsDefined(typeof(FlagsAttribute), inherit: false);
            FieldInfo[] fields = EnumValues.GetFieldsInDeclarationOrder(type);
            int fieldCount = fields.Length;
            T[] fieldValues = new T[fieldCount];
            for (int i = 0; i < fieldCount; ++i)
            {
                fieldValues[i] = (T)fields[i].GetValue(null);
            }

            // Authored labels go in before names, so an unlabelled alias never hides one.
            Dictionary<ulong, string> labels = new(fieldCount);
            for (int i = 0; i < fieldCount; ++i)
            {
                if (
                    fields[i]
                        .IsAttributeDefined(
                            out EnumDisplayNameAttribute displayName,
                            inherit: false
                        )
                    && displayName.DisplayName != null
                    && EnumNumericHelper<T>.TryConvertToUInt64(fieldValues[i], out ulong key)
                )
                {
                    labels.TryAdd(key, displayName.DisplayName);
                }
            }
            for (int i = 0; i < fieldCount; ++i)
            {
                if (EnumNumericHelper<T>.TryConvertToUInt64(fieldValues[i], out ulong key))
                {
                    labels.TryAdd(key, fields[i].Name);
                }
            }

            bool useArray = EnumLookupStrategy<T>.TryComputeArrayWindow(
                fieldValues,
                out ulong windowMinValue,
                out int windowLength
            );
            if (useArray && isFlags)
            {
                int flagWindowLength = GetSmallFlagWindowLength(EnumValues<T>.Values);
                if (flagWindowLength != 0)
                {
                    windowMinValue = 0;
                    windowLength = flagWindowLength;
                }
            }

            string[] namesArray;
            ConcurrentDictionary<ulong, string> namesDict;
            ulong minValue;
            int arrayLength;

            if (useArray)
            {
                minValue = windowMinValue;
                arrayLength = windowLength;
                namesArray = new string[arrayLength];

                foreach (KeyValuePair<ulong, string> label in labels)
                {
                    // Unsigned subtraction must match lookups for enum windows crossing zero.
                    ulong index = unchecked(label.Key - minValue);
                    if (index < (ulong)arrayLength)
                    {
                        namesArray[index] = label.Value;
                    }
                }
                namesDict = null;
            }
            else
            {
                namesDict = new ConcurrentDictionary<ulong, string>(
                    Environment.ProcessorCount,
                    fieldCount
                );

                foreach (KeyValuePair<ulong, string> label in labels)
                {
                    namesDict.TryAdd(label.Key, label.Value);
                }
                namesArray = null;
                minValue = 0;
                arrayLength = 0;
            }

            ulong[] flagKeys = Array.Empty<ulong>();
            string[] flagNames = Array.Empty<string>();
            int flagCount = 0;
            if (isFlags && fieldCount != 0)
            {
                ulong[] candidateKeys = new ulong[fieldCount];
                string[] candidateNames = new string[fieldCount];
                for (int i = 0; i < fieldCount; ++i)
                {
                    T value = fieldValues[i];
                    if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key) || key == 0)
                    {
                        continue;
                    }

                    bool duplicate = false;
                    for (int j = 0; j < flagCount; ++j)
                    {
                        if (candidateKeys[j] == key)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate)
                    {
                        continue;
                    }

                    if (!labels.TryGetValue(key, out string displayName))
                    {
                        continue;
                    }

                    candidateKeys[flagCount] = key;
                    candidateNames[flagCount] = displayName;
                    ++flagCount;
                }

                flagKeys = candidateKeys;
                flagNames = candidateNames;
            }

            Cache = new EnumDisplayNameCacheData(
                namesArray,
                namesDict,
                useArray,
                minValue,
                arrayLength,
                isFlags,
                flagKeys,
                flagNames,
                flagCount
            );
        }

        /// <summary>Returns the first declared label, or the first declared name when no member with the value has a label.</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string ToDisplayName(T value)
        {
            if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key))
            {
                return value.ToString("G");
            }

            EnumDisplayNameCacheData cache = Cache;
            if (cache.useArray && cache.namesArray != null)
            {
                ulong index = key - cache.minValue;
                if (index < (ulong)cache.arrayLength)
                {
                    string existing = cache.namesArray[index];
                    if (existing != null)
                    {
                        return existing;
                    }

                    string generated = GenerateDisplayName(value, key, cache);
                    string prior = Interlocked.CompareExchange(
                        ref cache.namesArray[index],
                        generated,
                        null
                    );
                    return prior ?? generated;
                }
            }

            ConcurrentDictionary<ulong, string> namesDict = cache.namesDict;
            if (namesDict != null)
            {
                if (namesDict.TryGetValue(key, out string name))
                {
                    return name;
                }
            }

            // Cache only declared members; arbitrary values and flag combinations would grow the cache without bound.

            return GenerateDisplayName(value, key, cache);
        }

        private static string GenerateDisplayName(
            T value,
            ulong key,
            EnumDisplayNameCacheData cache
        )
        {
            if (cache.isFlags && key != 0 && TryComposeDisplayName(key, cache, out string composed))
            {
                return composed;
            }

            return value.ToString("G");
        }

        private static bool TryComposeDisplayName(
            ulong remaining,
            EnumDisplayNameCacheData cache,
            out string composed
        )
        {
            int flagCount = cache.flagCount;
            if (remaining == 0 || flagCount == 0)
            {
                composed = null;
                return false;
            }

            int[] candidates = ArrayPool<int>.Shared.Rent(flagCount);
            char[] output = null;
            try
            {
                int candidateCount = 0;
                ulong union = 0;
                for (int i = 0; i < flagCount; ++i)
                {
                    ulong flagBits = cache.flagKeys[i];
                    if (flagBits == 0 || (remaining & flagBits) != flagBits)
                    {
                        continue;
                    }
                    candidates[candidateCount] = i;
                    ++candidateCount;
                    union |= flagBits;
                }
                if (union != remaining)
                {
                    composed = null;
                    return false;
                }

                Dictionary<(ulong Mask, int Start), int> memo =
                    8 < candidateCount ? new Dictionary<(ulong Mask, int Start), int>() : null;
                int nodes = MaxCompositionSearchNodes;
                bool exhausted = false;
                int remainingSlots = MinFlagCount(
                    remaining,
                    0,
                    candidates,
                    candidateCount,
                    cache,
                    memo,
                    ref nodes,
                    ref exhausted
                );
                if (remainingSlots == int.MaxValue || exhausted)
                {
                    return TryBuildFallbackCover(
                        candidates,
                        candidateCount,
                        cache,
                        remaining,
                        out composed
                    );
                }

                Span<int> chosen = stackalloc int[64];
                int chosenCount = 0;
                int nextStart = 0;
                ulong mask = remaining;
                while (0 < remainingSlots)
                {
                    bool selected = false;
                    for (int i = nextStart; i < candidateCount; ++i)
                    {
                        int index = candidates[i];
                        ulong nextMask = mask & ~cache.flagKeys[index];
                        int needed = MinFlagCount(
                            nextMask,
                            i + 1,
                            candidates,
                            candidateCount,
                            cache,
                            memo,
                            ref nodes,
                            ref exhausted
                        );
                        if (exhausted)
                        {
                            return TryBuildFallbackCover(
                                candidates,
                                candidateCount,
                                cache,
                                remaining,
                                out composed
                            );
                        }
                        if (needed != remainingSlots - 1)
                        {
                            continue;
                        }
                        chosen[chosenCount] = index;
                        ++chosenCount;
                        mask = nextMask;
                        nextStart = i + 1;
                        --remainingSlots;
                        selected = true;
                        break;
                    }
                    if (!selected)
                    {
                        return TryBuildFallbackCover(
                            candidates,
                            candidateCount,
                            cache,
                            remaining,
                            out composed
                        );
                    }
                }

                int outputCapacity = (chosenCount - 1) * FlagSeparator.Length;
                for (int i = 0; i < chosenCount; ++i)
                {
                    outputCapacity += cache.flagNames[chosen[i]].Length;
                }
                output = ArrayPool<char>.Shared.Rent(outputCapacity);
                int outputLength = 0;
                for (int i = 0; i < chosenCount; ++i)
                {
                    if (0 < i)
                    {
                        FlagSeparator.AsSpan().CopyTo(output.AsSpan(outputLength));
                        outputLength += FlagSeparator.Length;
                    }
                    string flagName = cache.flagNames[chosen[i]];
                    flagName.AsSpan().CopyTo(output.AsSpan(outputLength));
                    outputLength += flagName.Length;
                }

                composed = new string(output, 0, outputLength);
                return true;
            }
            finally
            {
                ArrayPool<int>.Shared.Return(candidates);
                if (output != null)
                {
                    ArrayPool<char>.Shared.Return(output);
                }
            }
        }

        private static bool TryBuildFallbackCover(
            int[] candidates,
            int candidateCount,
            EnumDisplayNameCacheData cache,
            ulong remaining,
            out string composed
        )
        {
            int capacity = 0;
            for (int i = 0; i < candidateCount; ++i)
            {
                capacity += cache.flagNames[candidates[i]].Length + FlagSeparator.Length;
            }
            char[] output = ArrayPool<char>.Shared.Rent(capacity);
            try
            {
                int outputLength = 0;
                int appended = 0;
                ulong covered = 0;
                for (int i = 0; i < candidateCount; ++i)
                {
                    int index = candidates[i];
                    ulong flagBits = cache.flagKeys[index];
                    if ((flagBits & ~covered) == 0)
                    {
                        continue;
                    }
                    if (0 < appended)
                    {
                        FlagSeparator.AsSpan().CopyTo(output.AsSpan(outputLength));
                        outputLength += FlagSeparator.Length;
                    }
                    string flagName = cache.flagNames[index];
                    flagName.AsSpan().CopyTo(output.AsSpan(outputLength));
                    outputLength += flagName.Length;
                    covered |= flagBits;
                    ++appended;
                }
                if (covered != remaining)
                {
                    composed = null;
                    return false;
                }
                composed = new string(output, 0, outputLength);
                return true;
            }
            finally
            {
                ArrayPool<char>.Shared.Return(output);
            }
        }

        private static int MinFlagCount(
            ulong mask,
            int start,
            int[] candidates,
            int candidateCount,
            EnumDisplayNameCacheData cache,
            Dictionary<(ulong Mask, int Start), int> memo,
            ref int nodes,
            ref bool exhausted
        )
        {
            if (mask == 0)
            {
                return 0;
            }
            (ulong Mask, int Start) key = (mask, start);
            if (memo != null && memo.TryGetValue(key, out int cached))
            {
                return cached;
            }
            if (exhausted || nodes <= 0)
            {
                exhausted = true;
                return int.MaxValue;
            }
            --nodes;
            ulong bit = mask & (0UL - mask);
            int best = int.MaxValue;
            for (int i = start; i < candidateCount; ++i)
            {
                int index = candidates[i];
                ulong flagBits = cache.flagKeys[index];
                if ((flagBits & bit) == 0)
                {
                    continue;
                }
                int next = MinFlagCount(
                    mask & ~flagBits,
                    start,
                    candidates,
                    candidateCount,
                    cache,
                    memo,
                    ref nodes,
                    ref exhausted
                );
                if (exhausted)
                {
                    return int.MaxValue;
                }
                if (next != int.MaxValue && next + 1 < best)
                {
                    best = next + 1;
                }
            }
            if (memo != null)
            {
                memo[key] = best;
            }
            return best;
        }

        private static int GetSmallFlagWindowLength(ReadOnlySpan<T> values)
        {
            ulong mask = 0;
            foreach (T value in values)
            {
                if (
                    !EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key)
                    || EnumLookupStrategy<T>.MaximumArrayLength <= key
                )
                {
                    return 0;
                }
                mask |= key;
            }

            return (int)mask + 1;
        }
    }

    /// <summary>
    /// Extension methods for enum types providing allocation-free flag checking and cached name conversions.
    /// </summary>
    /// <remarks>
    /// Thread Safety: All methods are thread-safe.
    /// Performance: Methods use caching and aggressive inlining for optimal performance.
    /// </remarks>
    public static class EnumExtensions
    {
        /// <summary>
        /// Checks if an enum value has a specific flag set without boxing allocation.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type (must be a flags enum for meaningful results).</typeparam>
        /// <param name="value">The enum value to check.</param>
        /// <param name="flag">The flag to check for.</param>
        /// <returns>True if the flag is set, false otherwise.</returns>
        /// <remarks>
        /// Null handling: N/A - operates on value types.
        /// Thread-safe: Yes.
        /// Performance: O(1) - uses bitwise operations on underlying numeric type.
        /// Allocations: Zero allocations (no boxing). Falls back to built-in HasFlag for unsupported enum sizes.
        /// Edge cases: Works with enum sizes 1, 2, 4, or 8 bytes. Larger sizes fall back to HasFlag.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool HasFlagNoAlloc<T>(this T value, T flag)
            where T : unmanaged, Enum
        {
            if (
                !EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong valueUnderlying)
                || !EnumNumericHelper<T>.TryConvertToUInt64(flag, out ulong flagUnderlying)
            )
            {
                return value.HasFlag(flag);
            }

            return (valueUnderlying & flagUnderlying) == flagUnderlying;
        }

        /// <summary>
        /// Enumerates every declared non-zero flag value whose bits are set in <paramref name="flags"/>.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="flags">The flag mask to inspect.</param>
        /// <returns>A struct enumerator over matching declared values in <see cref="EnumValues{T}.Values"/> order.</returns>
        /// <remarks>
        /// Aliases and declared composite values are yielded as declared. Zero values and bits not declared by any member are ignored.
        /// Iterating after cache initialization allocates nothing.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UniqueFlagsEnumerator<T> GetUniqueFlags<T>(this T flags)
            where T : unmanaged, Enum
        {
            return new UniqueFlagsEnumerator<T>(flags);
        }

        /// <summary>
        /// Enumerates each distinct declared non-zero flag value whose bits are set in <paramref name="flags"/>.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="flags">The flag mask to inspect.</param>
        /// <returns>A struct enumerator that yields each matching value once, in unsigned numeric order.</returns>
        /// <remarks>
        /// Members that share a value are yielded once. Declared composite values are included. Zero values and bits not declared by any member are ignored.
        /// Iterating after cache initialization allocates nothing. Use <see cref="GetUniqueFlags{T}"/> to visit every alias.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static DistinctFlagsEnumerator<T> GetDistinctFlags<T>(this T flags)
            where T : unmanaged, Enum
        {
            return new DistinctFlagsEnumerator<T>(flags);
        }

        /// <summary>
        /// Converts an enum value to its display name using the EnumDisplayNameAttribute if present, otherwise the field name.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to convert.</param>
        /// <returns>The display name string from the attribute, or the enum's ToString() if not cached.</returns>
        /// <remarks>
        /// Null handling: N/A - operates on value types.
        /// Thread-safe: Yes.
        /// Performance: O(1) - uses cached lookups via EnumDisplayNameCache.
        /// Allocations: Zero for cached values, one string allocation for uncached values on first access.
        /// Edge cases: Returns ToString("G") for values not in the cache. When members share a value, the first declared label supplies the text, or the first declared name if none has a label. A null label counts as no label. Undeclared [Flags] combinations compose the fewest declared display names covering every bit in declaration order, joined with ", ".
        /// </remarks>
        public static string ToDisplayName<T>(this T value)
            where T : unmanaged, Enum
        {
            return EnumDisplayNameCache<T>.ToDisplayName(value);
        }

        /// <summary>Gets the display name of a declared enum value and fails for every other value.</summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to look up.</param>
        /// <param name="name">The text <see cref="ToDisplayName{T}"/> returns for a declared value, otherwise null.</param>
        /// <returns>True when a member declares exactly this value.</returns>
        /// <remarks>
        /// Null handling: N/A - operates on value types.
        /// Thread-safe: Yes.
        /// Performance: One declared-value check, then one cached lookup when the value is declared.
        /// Allocations: None after the caches are initialized, whether or not the value is declared.
        /// Edge cases: Aliases, zero and composite members succeed when declared. An undeclared flags combination fails even if <see cref="ToDisplayName{T}"/> has already composed its text.
        /// </remarks>
        public static bool TryGetDeclaredDisplayName<T>(this T value, out string name)
            where T : unmanaged, Enum
        {
            if (EnumValues<T>.IsDefined(value))
            {
                name = EnumDisplayNameCache<T>.ToDisplayName(value);
                return true;
            }

            name = null;
            return false;
        }

        /// <summary>
        /// Converts a collection of enum values to their display names.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="enumerable">The collection of enum values to convert.</param>
        /// <returns>An enumerable of display name strings.</returns>
        /// <remarks>
        /// Null handling: Throws if enumerable is null when enumerated.
        /// Thread-safe: Yes for reads.
        /// Performance: O(n) where n is the number of enum values. Uses cached lookups.
        /// Allocations: Allocates LINQ iterator. Minimal allocations for cached display names.
        /// Edge cases: Empty collection returns empty enumerable.
        /// Laziness: Uses deferred execution - values are transformed only when enumerated.
        /// </remarks>
        public static IEnumerable<string> ToDisplayNames<T>(this IEnumerable<T> enumerable)
            where T : unmanaged, Enum
        {
            return enumerable.Select(value => value.ToDisplayName());
        }

        /// <summary>
        /// Converts an enum value to its name string using a high-performance cache.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to convert.</param>
        /// <returns>The cached name string, or ToString("G") if not cached.</returns>
        /// <remarks>
        /// Null handling: N/A - operates on value types.
        /// Thread-safe: Yes.
        /// Performance: O(1) - uses cached lookups via EnumNameCache.
        /// Allocations: Declared values allocate nothing once the cache exists. Undeclared values allocate once when the cache can keep them: values inside the lookup range of an enum that spans at most 256 values, and combinations of a flags enum with at most eight distinct declared bits. Any other undeclared value allocates on every call.
        /// Edge cases: Returns ToString("G") for values not in the cache. When members share a value, the running backend chooses the name exactly as ToString("G") does. To read the text back, use <see cref="EnumNameCache{T}.TryParseWithFallback(ReadOnlySpan{char}, out T, bool)"/>, because flags text can hold several names.
        /// </remarks>
        public static string ToCachedName<T>(this T value)
            where T : unmanaged, Enum
        {
            return EnumNameCache<T>.ToCachedName(value);
        }

        /// <summary>
        /// Converts a collection of enum values to their cached name strings.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="enumerable">The collection of enum values to convert.</param>
        /// <returns>An enumerable of cached name strings.</returns>
        /// <remarks>
        /// Null handling: Throws if enumerable is null when enumerated.
        /// Thread-safe: Yes for reads.
        /// Performance: O(n) where n is the number of enum values. Uses cached lookups.
        /// Allocations: Allocates LINQ iterator. Minimal allocations for cached names.
        /// Edge cases: Empty collection returns empty enumerable.
        /// Laziness: Uses deferred execution - values are transformed only when enumerated.
        /// </remarks>
        public static IEnumerable<string> ToCachedNames<T>(this IEnumerable<T> enumerable)
            where T : unmanaged, Enum
        {
            return enumerable.Select(value => value.ToCachedName());
        }

        /// <summary>
        /// Writes an enum value's cached name into a character span without returning a string.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to format.</param>
        /// <param name="destination">The buffer that receives the name.</param>
        /// <param name="charsWritten">The number of characters written, or zero when the buffer is too small.</param>
        /// <returns>True when the name was written; otherwise, false.</returns>
        /// <remarks>
        /// Null handling: Not applicable; <typeparamref name="T"/> is a value type.
        /// Thread-safe: Yes.
        /// Performance: O(1) for cached values; formatting an uncached value uses the runtime's general format.
        /// Allocations: Zero for cached values. An undeclared value the cache cannot keep allocates its name on every call; see <see cref="ToCachedName{T}"/>.
        /// Edge cases: A destination shorter than the name returns false and leaves the buffer unchanged.
        /// </remarks>
        public static bool TryFormatCachedName<T>(
            this T value,
            Span<char> destination,
            out int charsWritten
        )
            where T : unmanaged, Enum
        {
            string name = EnumNameCache<T>.ToCachedName(value);
            return TryCopyCachedName(name, destination, out charsWritten);
        }

        /// <summary>
        /// Converts an enum value to the 64-bit two's-complement pattern of its underlying type,
        /// without boxing.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to convert.</param>
        /// <param name="result">The converted bit pattern, or 0 when conversion fails.</param>
        /// <returns>True when <paramref name="value"/> was converted; otherwise, false.</returns>
        /// <remarks>
        /// Null handling: Not applicable; <typeparamref name="T"/> is a value type.
        /// Thread-safe: Yes.
        /// Performance: O(1).
        /// Allocations: None. Prefer this overload wherever the enum type is known at compile time;
        /// the <see cref="Enum"/> overload exists for editor tooling, which only ever holds enum
        /// values as <see cref="object"/> and so cannot supply a type argument.
        /// Edge cases: Signed underlying types are sign-extended, matching the boxed overload
        /// exactly, so the two agree for every member of every shape.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// if (Direction.Left.TryConvertToUInt64(out ulong pattern))
        /// {
        ///     Debug.Log(pattern);
        /// }
        /// ]]></code>
        /// </example>
        public static bool TryConvertToUInt64<T>(this T value, out ulong result)
            where T : unmanaged, Enum
        {
            return EnumNumericHelper<T>.TryConvertToUInt64(value, out result);
        }

        /// <summary>
        /// Converts an enum value to the signed 64-bit pattern Unity's serialized properties store,
        /// without boxing.
        /// </summary>
        /// <typeparam name="T">The unmanaged enum type.</typeparam>
        /// <param name="value">The enum value to convert.</param>
        /// <param name="result">The converted value, or 0 when conversion fails.</param>
        /// <returns>True when <paramref name="value"/> was converted; otherwise, false.</returns>
        /// <remarks>
        /// Null handling: Not applicable; <typeparamref name="T"/> is a value type.
        /// Thread-safe: Yes.
        /// Performance: O(1).
        /// Allocations: None.
        /// Edge cases: Identical bit pattern to the <see cref="Enum"/> overload.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// if (Direction.Left.TryConvertToInt64(out long serialized))
        /// {
        ///     property.longValue = serialized;
        /// }
        /// ]]></code>
        /// </example>
        public static bool TryConvertToInt64<T>(this T value, out long result)
            where T : unmanaged, Enum
        {
            if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong unsigned))
            {
                result = 0L;
                return false;
            }

            result = unchecked((long)unsigned);
            return true;
        }

        /// <summary>
        /// Converts a boxed enum value to the 64-bit two's-complement pattern of its underlying type.
        /// </summary>
        /// <param name="value">The enum value to convert.</param>
        /// <param name="result">The converted bit pattern, or 0 when conversion fails.</param>
        /// <returns>True when <paramref name="value"/> was converted; otherwise, false.</returns>
        /// <remarks>
        /// Null handling: A null value returns false.
        /// Thread-safe: Yes.
        /// Performance: O(1).
        /// Allocations: None beyond the caller's existing box.
        /// Edge cases: Signed underlying types are sign-extended, so a negative member converts to
        /// its full 64-bit pattern rather than overflowing; <see cref="ulong"/>-backed members above
        /// <see cref="long.MaxValue"/> convert without overflowing. This is the boxed counterpart of
        /// the generic path used by <see cref="ToCachedName{T}"/> and
        /// <see cref="HasFlagNoAlloc{T}"/>, and exists because editor tooling only ever holds enum
        /// values as <see cref="object"/>.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// // Editor tooling holds enum members as object, so the type is not known statically.
        /// object member = System.Enum.GetValues(enumType).GetValue(0);
        /// if (member is Enum boxed && boxed.TryConvertToUInt64(out ulong pattern))
        /// {
        ///     Debug.Log(pattern);
        /// }
        /// ]]></code>
        /// </example>
        public static bool TryConvertToUInt64(this Enum value, out ulong result)
        {
            if (value == null)
            {
                result = 0UL;
                return false;
            }

            // No single signed or unsigned conversion covers every enum underlying type.
            IConvertible convertible = value;
            switch (Type.GetTypeCode(value.GetType()))
            {
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.Int32:
                case TypeCode.Int64:
                    result = unchecked((ulong)convertible.ToInt64(CultureInfo.InvariantCulture));
                    return true;
                case TypeCode.Byte:
                case TypeCode.UInt16:
                case TypeCode.UInt32:
                case TypeCode.UInt64:
                    result = convertible.ToUInt64(CultureInfo.InvariantCulture);
                    return true;
                default:
                    result = 0UL;
                    return false;
            }
        }

        /// <summary>
        /// Converts a boxed enum value to the signed 64-bit pattern Unity's serialized properties store.
        /// </summary>
        /// <param name="value">The enum value to convert.</param>
        /// <param name="result">The converted value, or 0 when conversion fails.</param>
        /// <returns>True when <paramref name="value"/> was converted; otherwise, false.</returns>
        /// <remarks>
        /// Null handling: A null value returns false.
        /// Thread-safe: Yes.
        /// Performance: O(1).
        /// Allocations: None beyond the caller's existing box.
        /// Edge cases: Total over every underlying type, including negative members and
        /// <see cref="ulong"/>-backed members above <see cref="long.MaxValue"/>, which round-trip
        /// through Unity's serialized properties as the same bit pattern.
        /// </remarks>
        /// <example>
        /// <code><![CDATA[
        /// if (option.Value is Enum boxed && boxed.TryConvertToInt64(out long serialized))
        /// {
        ///     property.longValue = serialized;
        /// }
        /// ]]></code>
        /// </example>
        public static bool TryConvertToInt64(this Enum value, out long result)
        {
            if (!value.TryConvertToUInt64(out ulong unsigned))
            {
                result = 0L;
                return false;
            }

            result = unchecked((long)unsigned);
            return true;
        }

        private static bool TryCopyCachedName(
            string name,
            Span<char> destination,
            out int charsWritten
        )
        {
            if (name == null || destination.Length < name.Length)
            {
                charsWritten = 0;
                return false;
            }

            name.AsSpan().CopyTo(destination);
            charsWritten = name.Length;
            return true;
        }
    }

    /// <summary>
    /// Internal helper class for converting enum values to their underlying numeric representation without boxing.
    /// </summary>
    /// <typeparam name="T">The unmanaged enum type.</typeparam>
    internal static class EnumNumericHelper<T>
        where T : struct, Enum
    {
        /// <summary>
        /// True when the enum's underlying type is signed and can therefore hold negative members.
        /// </summary>
        public static readonly bool IsSigned = ResolveIsSigned();

        private static readonly TypeCode UnderlyingType = Type.GetTypeCode(typeof(T));

        // Sign-extend negative members so every width shares the same 64-bit modular key space.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryConvertToUInt64(T value, out ulong result)
        {
            ReadOnlySpan<T> buffer = MemoryMarshal.CreateReadOnlySpan(ref value, 1);
            switch (UnderlyingType)
            {
                case TypeCode.SByte:
                    result = unchecked((ulong)(long)MemoryMarshal.Cast<T, sbyte>(buffer)[0]);
                    return true;
                case TypeCode.Byte:
                    result = MemoryMarshal.Cast<T, byte>(buffer)[0];
                    return true;
                case TypeCode.Int16:
                    result = unchecked((ulong)(long)MemoryMarshal.Cast<T, short>(buffer)[0]);
                    return true;
                case TypeCode.UInt16:
                    result = MemoryMarshal.Cast<T, ushort>(buffer)[0];
                    return true;
                case TypeCode.Int32:
                    result = unchecked((ulong)(long)MemoryMarshal.Cast<T, int>(buffer)[0]);
                    return true;
                case TypeCode.UInt32:
                    result = MemoryMarshal.Cast<T, uint>(buffer)[0];
                    return true;
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    result = MemoryMarshal.Cast<T, ulong>(buffer)[0];
                    return true;
                default:
                    result = default;
                    return false;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool TryConvertFromUInt64(ulong bits, out T result)
        {
            T value = default;
            Span<T> buffer = MemoryMarshal.CreateSpan(ref value, 1);
            switch (UnderlyingType)
            {
                case TypeCode.SByte:
                    MemoryMarshal.Cast<T, sbyte>(buffer)[0] = unchecked((sbyte)bits);
                    result = value;
                    return true;
                case TypeCode.Byte:
                    MemoryMarshal.Cast<T, byte>(buffer)[0] = unchecked((byte)bits);
                    result = value;
                    return true;
                case TypeCode.Int16:
                    MemoryMarshal.Cast<T, short>(buffer)[0] = unchecked((short)bits);
                    result = value;
                    return true;
                case TypeCode.UInt16:
                    MemoryMarshal.Cast<T, ushort>(buffer)[0] = unchecked((ushort)bits);
                    result = value;
                    return true;
                case TypeCode.Int32:
                    MemoryMarshal.Cast<T, int>(buffer)[0] = unchecked((int)bits);
                    result = value;
                    return true;
                case TypeCode.UInt32:
                    MemoryMarshal.Cast<T, uint>(buffer)[0] = unchecked((uint)bits);
                    result = value;
                    return true;
                case TypeCode.Int64:
                case TypeCode.UInt64:
                    MemoryMarshal.Cast<T, ulong>(buffer)[0] = bits;
                    result = value;
                    return true;
                default:
                    result = default;
                    return false;
            }
        }

        /// <summary>
        /// Orders two converted keys the way the enum's own members order, so a signed
        /// enum's negative members sort below its positive ones instead of above them.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsLessThan(ulong left, ulong right)
        {
            if (IsSigned)
            {
                return unchecked((long)left) < unchecked((long)right);
            }

            return left < right;
        }

        private static bool ResolveIsSigned()
        {
            switch (Type.GetTypeCode(Enum.GetUnderlyingType(typeof(T))))
            {
                case TypeCode.SByte:
                case TypeCode.Int16:
                case TypeCode.Int32:
                case TypeCode.Int64:
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// Internal helper that decides whether an enum's values are dense enough for the
    /// array-indexed lookup strategy the name caches prefer.
    /// </summary>
    /// <typeparam name="T">The unmanaged enum type.</typeparam>
    internal static class EnumLookupStrategy<T>
        where T : struct, Enum
    {
        /// <summary>
        /// Largest number of array slots a name cache will allocate for an enum.
        /// </summary>
        public const int MaximumArrayLength = 256;

        /// <summary>
        /// Computes the array-lookup window for a set of enum values.
        /// </summary>
        /// <param name="values">The enum's declared values.</param>
        /// <param name="minValue">The converted key that maps to array index 0.</param>
        /// <param name="arrayLength">The number of array slots the window spans.</param>
        /// <returns>True when an array lookup is worthwhile, false to use a dictionary.</returns>
        /// <remarks>
        /// Range is measured in the enum's OWN ordering (see <see cref="EnumNumericHelper{T}.IsLessThan"/>),
        /// which is what keeps a small signed enum such as `{ -2, -1, 0, 1 }` on the array
        /// path. Measuring it on unsigned keys made every signed enum with a negative
        /// member look billions of slots wide and silently demoted it to the dictionary.
        /// </remarks>
        public static bool TryComputeArrayWindow(
            ReadOnlySpan<T> values,
            out ulong minValue,
            out int arrayLength
        )
        {
            if (values.IsEmpty)
            {
                minValue = 0;
                arrayLength = 0;
                return false;
            }

            ulong minKey = 0;
            ulong maxKey = 0;
            bool hasAny = false;

            foreach (T value in values)
            {
                if (!EnumNumericHelper<T>.TryConvertToUInt64(value, out ulong key))
                {
                    minValue = 0;
                    arrayLength = 0;
                    return false;
                }

                if (!hasAny)
                {
                    minKey = key;
                    maxKey = key;
                    hasAny = true;
                    continue;
                }

                if (EnumNumericHelper<T>.IsLessThan(key, minKey))
                {
                    minKey = key;
                }

                if (EnumNumericHelper<T>.IsLessThan(maxKey, key))
                {
                    maxKey = key;
                }
            }

            if (!hasAny)
            {
                minValue = 0;
                arrayLength = 0;
                return false;
            }

            // Modular subtraction preserves window width across zero and unsigned wrap.
            ulong span = unchecked(maxKey - minKey);
            if ((ulong)MaximumArrayLength <= span)
            {
                minValue = 0;
                arrayLength = 0;
                return false;
            }

            minValue = minKey;
            arrayLength = (int)span + 1;
            return true;
        }
    }
}
