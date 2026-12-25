// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Extension
{
    using System;
    using System.Collections.Generic;
    using System.Collections.Immutable;
    using System.Globalization;
    using System.Text;
    using Serialization;
    using WallstopStudios.UnityHelpers.Utils;

    /// <summary>
    /// Defines string casing formats for text transformation.
    /// </summary>
    public enum StringCase
    {
        /// <summary>Invalid string case placeholder.</summary>
        [Obsolete("Please use a valid StringCase enum value.")]
        None = 0,

        /// <summary>PascalCase - FirstLetterCapitalized for each word, no separators (e.g., "HelloWorld").</summary>
        PascalCase = 1,

        /// <summary>camelCase - first letter lowercase, subsequent words capitalized, no separators (e.g., "helloWorld").</summary>
        CamelCase = 2,

        /// <summary>snake_case - all lowercase with underscores between words (e.g., "hello_world").</summary>
        SnakeCase = 3,

        /// <summary>kebab-case - all lowercase with hyphens between words (e.g., "hello-world").</summary>
        KebabCase = 4,

        /// <summary>Title Case - Each Word Capitalized With Spaces (e.g., "Hello World").</summary>
        TitleCase = 5,

        /// <summary>lowercase - all characters converted to lowercase (e.g., "hello world").</summary>
        LowerCase = 6,

        /// <summary>UPPERCASE - all characters converted to uppercase (e.g., "HELLO WORLD").</summary>
        UpperCase = 7,

        /// <summary>lowercase invariant - culture-invariant lowercase conversion.</summary>
        LowerInvariant = 8,

        /// <summary>UPPERCASE INVARIANT - culture-invariant uppercase conversion.</summary>
        UpperInvariant = 9,
    }

    /// <summary>
    /// Extension methods for string manipulation including case conversion, encoding, serialization, and text analysis.
    /// </summary>
    /// <remarks>
    /// Thread Safety: All methods are thread-safe as they operate on immutable strings.
    /// Performance: Methods use StringBuilder and pooled buffers for efficiency where possible.
    /// Allocations: Most methods allocate new strings; some use pooled resources to minimize intermediate allocations.
    /// </remarks>
    public static class StringExtensions
    {
        private const char CombiningDotAbove = '\u0307';
        private const char CapitalIWithDot = '\u0130';
        private const int MaxInitialTokenCapacity = 64;
        private const int MaxStackEditDistanceLength = 128;

        private const char SlugSeparator = '-';

        private static readonly ImmutableHashSet<char> WordSeparators = new HashSet<char>
        {
            '_',
            '-',
            ' ',
            '\r',
            '\n',
            '\t',
            '.',
            '"',
        }.ToImmutableHashSet();

        private static readonly ImmutableHashSet<char> CharsToStrip = new HashSet<char>
        {
            '\'',
        }.ToImmutableHashSet();
        private static readonly string CombiningDotAboveString = CombiningDotAbove.ToString();
        private static readonly string CapitalIWithDotString = CapitalIWithDot.ToString();

        // Default UTF-8 replaces invalid bytes; this Try API must refuse them.
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true
        );

        /// <summary>
        /// Centers a string within a field of the specified total length by padding spaces on both sides.
        /// </summary>
        /// <param name="input">The string to center.</param>
        /// <param name="length">The total width of the resulting string.</param>
        /// <returns>
        /// The centered string when <paramref name="length"/> exceeds the input length; otherwise the original string.
        /// </returns>
        /// <remarks>
        /// Returns the original string when <paramref name="length"/> is less than or equal to the input length.
        /// Uses space characters for padding; does not truncate.
        /// </remarks>
        /// <example>
        /// <code>
        /// string s = "hi";
        /// string centered = s.Center(6); // "  hi  "
        /// </code>
        /// </example>
        public static string Center(this string input, int length)
        {
            int inputLength = input == null ? 0 : input.Length;
            if (input == null || length <= inputLength)
            {
                return input;
            }

            return input.PadLeft((length - inputLength) / 2 + inputLength).PadRight(length);
        }

        /// <summary>
        /// Converts a string to its UTF-8 byte array representation.
        /// </summary>
        /// <param name="input">The string to convert.</param>
        /// <returns>A byte array containing the UTF-8 encoded bytes, or an empty array if input is null or empty.</returns>
        /// <remarks>
        /// Null handling: Returns Array.Empty&lt;byte&gt;() if input is null or empty.
        /// Thread-safe: Yes.
        /// Performance: O(n) where n is the string length.
        /// Allocations: Allocates a new byte array. Returns cached empty array for null/empty input.
        /// Edge cases: Empty or null strings return empty array.
        /// </remarks>
        public static byte[] GetBytes(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return Array.Empty<byte>();
            }
            return Encoding.UTF8.GetBytes(input);
        }

        /// <summary>
        /// Converts a UTF-8 byte array to a string.
        /// </summary>
        /// <param name="bytes">The byte array to convert.</param>
        /// <returns>The decoded string, or an empty string if bytes is null or empty.</returns>
        /// <remarks>
        /// Null handling: Returns string.Empty if bytes is null or empty.
        /// Thread-safe: Yes.
        /// Performance: O(n) where n is the byte array length.
        /// Allocations: Allocates a new string.
        /// Edge cases: Empty or null byte arrays return empty string.
        /// Decoding policy: forgiving. This mirrors the BCL's own byte-array-to-string behavior for
        /// a general-purpose conversion of caller-owned bytes; package internals that decode
        /// untrusted payloads use strict decoders and refuse instead.
        /// </remarks>
        public static string GetString(this byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return string.Empty;
            }
            return Encoding.UTF8.GetString(bytes);
        }

        /// <summary>
        /// Serializes an object to a JSON string representation.
        /// </summary>
        /// <typeparam name="T">The type of the value to serialize.</typeparam>
        /// <param name="value">The value to serialize to JSON.</param>
        /// <returns>A JSON string representation of the value.</returns>
        /// <remarks>
        /// Null handling: Behavior depends on Serializer.JsonStringify implementation.
        /// Thread-safe: Yes.
        /// Performance: O(n) where n is the complexity of the object graph.
        /// Allocations: Allocates new string and intermediate serialization structures.
        /// Edge cases: Complex object graphs may serialize with circular reference handling depending on serializer.
        /// </remarks>
        public static string ToJson<T>(this T value)
        {
            return Serializer.JsonStringify(value);
        }

        /// <summary>
        /// Counts the single-character insertions, deletions and substitutions that turn one string into the other.
        /// </summary>
        /// <param name="source1">The first string. Null counts as empty.</param>
        /// <param name="source2">The second string. Null counts as empty.</param>
        /// <returns>The number of edits, from zero for equal strings to the length of the longer one.</returns>
        /// <remarks>Compares UTF-16 code units exactly. Does not allocate once the array pool is warm.</remarks>
        public static int LevenshteinDistance(this string source1, string source2)
        {
            return LevenshteinDistance(source1.AsSpan(), source2.AsSpan(), ignoreCase: false);
        }

        /// <summary>
        /// Counts the single-character edits between two strings, optionally ignoring case.
        /// </summary>
        /// <param name="source1">The first string. Null counts as empty.</param>
        /// <param name="source2">The second string. Null counts as empty.</param>
        /// <param name="ignoreCase">True to treat letters that differ only in case as equal.</param>
        /// <returns>The number of edits, from zero to the length of the longer string.</returns>
        /// <remarks>
        /// See <see cref="LevenshteinDistance(ReadOnlySpan{char},ReadOnlySpan{char},bool)"/> for the case rule.
        /// </remarks>
        public static int LevenshteinDistance(this string source1, string source2, bool ignoreCase)
        {
            return LevenshteinDistance(source1.AsSpan(), source2.AsSpan(), ignoreCase);
        }

        /// <summary>
        /// Counts the single-character edits between two pieces of text, such as slices of longer strings.
        /// </summary>
        /// <param name="source1">The first text. It may overlap <paramref name="source2"/>.</param>
        /// <param name="source2">The second text.</param>
        /// <param name="ignoreCase">
        /// True to treat letters that differ only in case as equal. Each UTF-16 code unit is compared by its
        /// <see cref="char.ToUpperInvariant"/> form, so the result does not depend on the current culture, and
        /// letters outside the Basic Multilingual Plane keep their case.
        /// </param>
        /// <returns>The number of edits, from zero to the length of the longer text.</returns>
        /// <remarks>
        /// Takes time proportional to the product of both lengths, after skipping the text that both share at the
        /// start and the end. Working memory grows with the shorter text only: the stack for up to 128 characters,
        /// otherwise the shared array pool. Does not allocate once that pool is warm.
        /// </remarks>
        public static int LevenshteinDistance(
            this ReadOnlySpan<char> source1,
            ReadOnlySpan<char> source2,
            bool ignoreCase = false
        )
        {
            ReadOnlySpan<char> longer = source1;
            ReadOnlySpan<char> shorter = source2;
            int longerLength = longer.Length;
            int length = shorter.Length;
            if (longerLength < length)
            {
                longer = source2;
                shorter = source1;
                (longerLength, length) = (length, longerLength);
            }

            int start = 0;
            while (start < length && AreEqual(shorter[start], longer[start], ignoreCase))
            {
                ++start;
            }

            while (
                start < length
                && AreEqual(shorter[length - 1], longer[longerLength - 1], ignoreCase)
            )
            {
                --length;
                --longerLength;
            }

            length -= start;
            longerLength -= start;
            if (length == 0)
            {
                return longerLength;
            }

            longer = longer.Slice(start, longerLength);
            shorter = shorter.Slice(start, length);
            Span<int> stackRow =
                length <= MaxStackEditDistanceLength ? stackalloc int[length] : default;
            if (!stackRow.IsEmpty)
            {
                if (!ignoreCase)
                {
                    return EditDistance(longer, shorter, stackRow, ignoreCase: false);
                }

                Span<char> stackFolded =
                    length <= MaxStackEditDistanceLength ? stackalloc char[length] : default;
                FoldCase(shorter, stackFolded);
                return EditDistance(longer, stackFolded, stackRow, ignoreCase: true);
            }

            using PooledArray<int> rowLease = SystemArrayPool<int>.Get(length, out int[] row);
            if (!ignoreCase)
            {
                return EditDistance(longer, shorter, row.AsSpan(0, length), ignoreCase: false);
            }

            using PooledArray<char> foldedLease = SystemArrayPool<char>.Get(
                length,
                out char[] folded
            );
            Span<char> foldedText = folded.AsSpan(0, length);
            FoldCase(shorter, foldedText);
            return EditDistance(longer, foldedText, row.AsSpan(0, length), ignoreCase: true);
        }

        public static string ToPascalCase(this string value, string separator = "")
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            using PooledResource<List<CaseToken>> tokensBuffer = Buffers<CaseToken>.GetList(
                Math.Min(value.Length, MaxInitialTokenCapacity),
                out List<CaseToken> tokens
            );
            TokenizeForCase(value, tokens);
            if (tokens.Count == 0)
            {
                return string.Empty;
            }

            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder stringBuilder
            );

            bool isFirstWord = true;
            foreach (CaseToken token in tokens)
            {
                if (token.Kind != CaseTokenKind.Word)
                {
                    continue;
                }

                ReadOnlySpan<char> word = value.AsSpan(token.Start, token.Length);
                if (!TryFindFirstSanitizedCharacter(word, out int firstCharacterIndex))
                {
                    continue;
                }

                if (!isFirstWord && !string.IsNullOrEmpty(separator))
                {
                    _ = stringBuilder.Append(separator);
                }

                AppendSanitizedWordWithCasing(
                    stringBuilder,
                    word,
                    firstCharacterIndex,
                    uppercaseFirstLetter: true
                );
                isFirstWord = false;
            }

            return stringBuilder.ToString();
        }

        public static bool NeedsLowerInvariantConversion(this string input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return false;
            }

            foreach (char inputCharacter in input)
            {
                if (char.ToLowerInvariant(inputCharacter) != inputCharacter)
                {
                    return true;
                }
            }

            return false;
        }

        public static bool NeedsTrim(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            return char.IsWhiteSpace(input[0]) || char.IsWhiteSpace(input[^1]);
        }

        /// <summary>
        /// Shortens a string to at most <paramref name="maxLength"/> characters, marking what was
        /// removed with <paramref name="ellipsis"/>.
        /// </summary>
        /// <param name="input">The string to shorten.</param>
        /// <param name="maxLength">The maximum length of the result.</param>
        /// <param name="ellipsis">The marker appended in place of the removed text.</param>
        /// <returns>The original string when it already fits, otherwise a string of at most <paramref name="maxLength"/> characters.</returns>
        /// <remarks>
        /// The result never exceeds <paramref name="maxLength"/>. When the ellipsis alone would not
        /// fit there is no room to mark the elision, so it is dropped and the input is cut instead.
        /// The cut never lands between the halves of a surrogate pair, so the result is always
        /// well-formed UTF-16 and may be one character shorter than requested.
        /// </remarks>
        public static string Truncate(this string input, int maxLength, string ellipsis = "...")
        {
            if (string.IsNullOrEmpty(input) || maxLength < 0)
            {
                return input;
            }

            if (input.Length <= maxLength)
            {
                return input;
            }

            if (string.IsNullOrEmpty(ellipsis) || maxLength < ellipsis.Length)
            {
                return input.Substring(0, WholeCharacterLength(input, maxLength));
            }

            int truncateLength = WholeCharacterLength(input, maxLength - ellipsis.Length);
            return input.Substring(0, truncateLength) + ellipsis;
        }

        public static string ToCamelCase(this string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            if (IsAlreadyCamelCase(value))
            {
                return value;
            }

            using PooledResource<List<CaseToken>> tokensBuffer = Buffers<CaseToken>.GetList(
                Math.Min(value.Length, MaxInitialTokenCapacity),
                out List<CaseToken> tokens
            );
            TokenizeForCase(value, tokens);
            if (tokens.Count == 0)
            {
                return string.Empty;
            }

            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder stringBuilder
            );

            foreach (CaseToken token in tokens)
            {
                if (token.Kind != CaseTokenKind.Word)
                {
                    continue;
                }

                ReadOnlySpan<char> word = value.AsSpan(token.Start, token.Length);
                if (!TryFindFirstSanitizedCharacter(word, out int firstCharacterIndex))
                {
                    continue;
                }

                AppendSanitizedWordWithCasing(
                    stringBuilder,
                    word,
                    firstCharacterIndex,
                    uppercaseFirstLetter: true
                );
            }

            int length = stringBuilder.Length;
            if (length == 0)
            {
                return string.Empty;
            }

            int writeIndex = 0;
            for (int readIndex = 0; readIndex < length; ++readIndex)
            {
                char current = stringBuilder[readIndex];
                if (current == CombiningDotAbove)
                {
                    continue;
                }

                if (current == CapitalIWithDot)
                {
                    current = char.ToLowerInvariant('I');
                }

                if (writeIndex == 0)
                {
                    current = char.ToLowerInvariant(current);
                }

                stringBuilder[writeIndex] = current;
                ++writeIndex;
            }

            if (writeIndex == 0)
            {
                return string.Empty;
            }

            stringBuilder.Length = writeIndex;
            return stringBuilder.ToString();
        }

        public static string ToSnakeCase(this string value)
        {
            return ToDelimitedCase(value, '_');
        }

        public static string ToKebabCase(this string value)
        {
            return ToDelimitedCase(value, '-');
        }

        public static string ToTitleCase(this string value, bool preserveSeparators = true)
        {
            return ToTitleCaseInternal(value, preserveSeparators);
        }

        /// <summary>
        /// Converts a string to a URL- and filename-safe slug: lowercase ASCII letters and digits,
        /// single hyphens between words, no leading or trailing hyphen.
        /// </summary>
        /// <param name="value">The text to slugify.</param>
        /// <returns>
        /// The slug, or <see cref="string.Empty"/> when the input is null, empty, or contains no
        /// ASCII letter or digit once accents are folded.
        /// </returns>
        /// <remarks>
        /// <para>
        /// Word boundaries come from the same tokenizer the casing family uses, so
        /// <c>"PlayerHPMax"</c> slugs to <c>"player-hp-max"</c> rather than to one run.
        /// </para>
        /// <para>
        /// Accents are folded to their ASCII base rather than dropped, so <c>"Café"</c> keeps all
        /// four of its letters and slugs to <c>"cafe"</c>. Characters with no ASCII form, emoji and
        /// ideographic scripts among them, are removed, which is why a string written entirely in
        /// such a script slugs to empty. Check for that rather than assuming a non-empty input
        /// yields a non-empty slug.
        /// </para>
        /// <para>
        /// <see cref="ToKebabCase"/> is not a substitute: it preserves punctuation and accents, so
        /// <c>"Café Menu -- 50% Off!"</c> kebabs to <c>"café-menu-50%-off!"</c> and slugs to
        /// <c>"cafe-menu-50-off"</c>.
        /// </para>
        /// </remarks>
        /// <example>
        /// <code>
        /// string key = "Level 10: The Descent".Slugify();   // "level-10-the-descent"
        /// </code>
        /// </example>
        public static string Slugify(this string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            string delimited = ToDelimitedCase(FoldDiacritics(value), SlugSeparator);
            if (string.IsNullOrEmpty(delimited))
            {
                return string.Empty;
            }

            using PooledResource<StringBuilder> pooled = Buffers.GetStringBuilder(
                delimited.Length,
                out StringBuilder builder
            );

            bool separatorPending = false;
            int delimitedLength = delimited.Length;
            for (int i = 0; i < delimitedLength; ++i)
            {
                char current = delimited[i];
                bool isAsciiAlphanumeric =
                    current is >= '0' and <= '9'
                    || current is >= 'a' and <= 'z'
                    || current is >= 'A' and <= 'Z';
                if (!isAsciiAlphanumeric)
                {
                    separatorPending = 0 < builder.Length;
                    continue;
                }

                if (separatorPending)
                {
                    builder.Append(SlugSeparator);
                    separatorPending = false;
                }

                // Invariant casing keeps Turkish I from becoming a non-ASCII character.
                builder.Append(char.ToLowerInvariant(current));
            }

            return builder.ToString();
        }

        /// <summary>Reports whether a value is a nonempty canonical ASCII slug.</summary>
        /// <remarks>Only lowercase letters, digits, and single interior hyphens are accepted.</remarks>
        public static bool IsSlug(this string value)
        {
            return TryValidateSlug(value, out _);
        }

        /// <summary>Validates a nonempty canonical ASCII slug without rewriting the value.</summary>
        /// <param name="value">The identifier to validate.</param>
        /// <param name="reason">Null on success, otherwise a description of the invalid form.</param>
        /// <returns>Whether the value is a valid slug identifier.</returns>
        public static bool TryValidateSlug(this string value, out string reason)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                reason = "A slug must contain at least one lowercase letter or digit.";
                return false;
            }
            bool separator = true;
            int length = value.Length;
            for (int index = 0; index < length; ++index)
            {
                char character = value[index];
                if (character is >= 'a' and <= 'z' || character is >= '0' and <= '9')
                {
                    separator = false;
                    continue;
                }
                if (character != SlugSeparator)
                {
                    reason =
                        "A slug may contain only lowercase ASCII letters, digits, and hyphens.";
                    return false;
                }
                if (separator || index == length - 1)
                {
                    reason = "A slug may contain only single interior hyphens.";
                    return false;
                }
                separator = true;
            }
            reason = null;
            return true;
        }

        public static bool ContainsIgnoreCase(this string input, string value)
        {
            if (input == null || value == null)
            {
                return false;
            }

            return 0 <= input.IndexOf(value, StringComparison.OrdinalIgnoreCase);
        }

        public static bool EqualsIgnoreCase(this string input, string value)
        {
            return string.Equals(input, value, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Reverses the characters of a string.
        /// </summary>
        /// <param name="input">The string to reverse.</param>
        /// <returns>The reversed string, or the input when it is null or a single character.</returns>
        /// <remarks>
        /// Surrogate pairs are kept intact, so a string containing emoji or any other non-BMP
        /// character reverses to well-formed UTF-16 rather than to replacement characters.
        /// Combining marks are reversed along with everything else, so text that uses them is
        /// re-ordered rather than re-rendered; reversing twice still returns the original.
        /// </remarks>
        public static string Reverse(this string input)
        {
            if (input == null || input.Length <= 1)
            {
                return input;
            }

            int len = input.Length;
            return string.Create(len, input, static (span, src) =>
            {
                int write = 0;
                for (int read = src.Length - 1; 0 <= read; --read)
                {
                    char current = src[read];
                    if (
                        0 < read
                        && char.IsLowSurrogate(current)
                        && char.IsHighSurrogate(src[read - 1])
                    )
                    {
                        span[write++] = src[read - 1];
                        span[write++] = current;
                        --read;
                        continue;
                    }

                    span[write++] = current;
                }
            });
        }

        public static string RemoveWhitespace(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return input;
            }

            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                input.Length,
                out StringBuilder stringBuilder
            );

            foreach (char c in input)
            {
                if (!char.IsWhiteSpace(c))
                {
                    _ = stringBuilder.Append(c);
                }
            }

            return stringBuilder.ToString();
        }

        public static int CountOccurrences(this string input, char character)
        {
            if (string.IsNullOrEmpty(input))
            {
                return 0;
            }

            int count = 0;
            foreach (char c in input)
            {
                if (c == character)
                {
                    ++count;
                }
            }

            return count;
        }

        public static int CountOccurrences(this string input, string substring)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(substring))
            {
                return 0;
            }

            int count = 0;
            int index = 0;

            while (0 <= (index = input.IndexOf(substring, index, StringComparison.Ordinal)))
            {
                ++count;
                index += substring.Length;
            }

            return count;
        }

        public static bool IsNumeric(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            foreach (char c in input)
            {
                if (!char.IsDigit(c))
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsAlphabetic(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            foreach (char c in input)
            {
                if (!char.IsLetter(c))
                {
                    return false;
                }
            }

            return true;
        }

        public static bool IsAlphanumeric(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return false;
            }

            foreach (char c in input)
            {
                if (!char.IsLetterOrDigit(c))
                {
                    return false;
                }
            }

            return true;
        }

        public static string ToBase64(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            byte[] bytes = input.GetBytes();
            return Convert.ToBase64String(bytes);
        }

        /// <summary>Decodes Base64 as strict UTF-8, returning empty text for invalid input.</summary>
        /// <remarks>The temporary byte array is privately owned and returned in finally.</remarks>
        public static string FromBase64(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }

            if (TryDecodeBase64Utf8(input, out string decoded))
            {
                return decoded;
            }

            return string.Empty;
        }

        public static string Repeat(this string input, int count)
        {
            if (string.IsNullOrEmpty(input) || count <= 0)
            {
                return string.Empty;
            }

            if (count == 1)
            {
                return input;
            }

            int inputLength = input.Length;
            int estimated = 0;
            if (1 < count && 0 < inputLength)
            {
                int maxMultiplier = int.MaxValue / inputLength;
                if (count <= maxMultiplier)
                {
                    estimated = inputLength * count;
                }
            }
            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                estimated,
                out StringBuilder stringBuilder
            );

            for (int i = 0; i < count; ++i)
            {
                _ = stringBuilder.Append(input);
            }

            return stringBuilder.ToString();
        }

        public static string[] SplitCamelCase(this string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return Array.Empty<string>();
            }

            using PooledResource<List<string>> listBuffer = Buffers<string>.List.Get(
                out List<string> words
            );
            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                input.Length,
                out StringBuilder currentWord
            );

            int inputLength = input.Length;
            for (int i = 0; i < inputLength; ++i)
            {
                char current = input[i];

                if (WordSeparators.Contains(current))
                {
                    if (0 < currentWord.Length)
                    {
                        words.Add(currentWord.ToString());
                        currentWord.Clear();
                    }
                    continue;
                }

                if (char.IsUpper(current) && 0 < i)
                {
                    char previous = input[i - 1];
                    if (!char.IsUpper(previous) && !WordSeparators.Contains(previous))
                    {
                        if (0 < currentWord.Length)
                        {
                            words.Add(currentWord.ToString());
                            currentWord.Clear();
                        }
                    }
                    else if (i + 1 < input.Length && char.IsLower(input[i + 1]))
                    {
                        if (0 < currentWord.Length)
                        {
                            words.Add(currentWord.ToString());
                            currentWord.Clear();
                        }
                    }
                }

                _ = currentWord.Append(current);
            }

            if (0 < currentWord.Length)
            {
                words.Add(currentWord.ToString());
            }

            return words.ToArray();
        }

        public static string ReplaceFirst(this string input, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(oldValue))
            {
                return input;
            }

            int index = input.IndexOf(oldValue, StringComparison.Ordinal);
            if (index < 0)
            {
                return input;
            }

            int oldLen = oldValue.Length;
            int newLen = input.Length - oldLen + (newValue?.Length ?? 0);
            return string.Create(newLen, (input, index, oldLen, newValue), static (dst, state) =>
            {
                state.input.AsSpan(0, state.index).CopyTo(dst);
                int pos = state.index;
                if (state.newValue != null)
                {
                    state.newValue.AsSpan().CopyTo(dst.Slice(pos));
                    pos += state.newValue.Length;
                }
                state.input.AsSpan(state.index + state.oldLen).CopyTo(dst.Slice(pos));
            });
        }

        public static string ReplaceLast(this string input, string oldValue, string newValue)
        {
            if (string.IsNullOrEmpty(input) || string.IsNullOrEmpty(oldValue))
            {
                return input;
            }

            int index = input.LastIndexOf(oldValue, StringComparison.Ordinal);
            if (index < 0)
            {
                return input;
            }

            int oldLen = oldValue.Length;
            int newLen = input.Length - oldLen + (newValue?.Length ?? 0);
            return string.Create(newLen, (input, index, oldLen, newValue), static (dst, state) =>
            {
                state.input.AsSpan(0, state.index).CopyTo(dst);
                int pos = state.index;
                if (state.newValue != null)
                {
                    state.newValue.AsSpan().CopyTo(dst.Slice(pos));
                    pos += state.newValue.Length;
                }
                state.input.AsSpan(state.index + state.oldLen).CopyTo(dst.Slice(pos));
            });
        }

        public static string ToCase(this string value, StringCase stringCase)
        {
            switch (stringCase)
            {
                case StringCase.PascalCase:
                    return value.ToPascalCase();
                case StringCase.CamelCase:
                    return value.ToCamelCase();
                case StringCase.SnakeCase:
                    return value.ToSnakeCase();
                case StringCase.KebabCase:
                    return value.ToKebabCase();
                case StringCase.TitleCase:
                    return value.ToTitleCase(preserveSeparators: false);
                case StringCase.LowerCase:
                    return value == null
                        ? string.Empty
                        : RemoveCombiningDotAboveIfPresent(value.ToLowerInvariant());
                case StringCase.UpperCase:
                    return value?.ToUpperInvariant() ?? string.Empty;
                case StringCase.LowerInvariant:
                    return value == null
                        ? string.Empty
                        : RemoveCombiningDotAboveIfPresent(value.ToLowerInvariant());
                case StringCase.UpperInvariant:
                    return value?.ToUpperInvariant() ?? string.Empty;
#pragma warning disable CS0618
                case StringCase.None:
#pragma warning restore CS0618
                default:
                    return value ?? string.Empty;
            }
        }

        private static void TokenizeForCase(string value, List<CaseToken> tokens)
        {
            tokens.Clear();
            if (string.IsNullOrEmpty(value))
            {
                return;
            }

            CaseTokenKind? currentKind = null;
            CharacterCategory lastCategory = CharacterCategory.None;
            int tokenStart = 0;
            int valueLength = value.Length;
            for (int i = 0; i < valueLength; ++i)
            {
                char current = value[i];
                bool isSeparator = WordSeparators.Contains(current) || char.IsWhiteSpace(current);
                if (isSeparator)
                {
                    if (currentKind == CaseTokenKind.Word && tokenStart < i)
                    {
                        tokens.Add(CreateWordToken(value, tokenStart, i - tokenStart));
                    }

                    if (currentKind != CaseTokenKind.Separator)
                    {
                        currentKind = CaseTokenKind.Separator;
                        tokenStart = i;
                    }

                    lastCategory = CharacterCategory.None;
                    continue;
                }

                CharacterCategory category = CategorizeChar(current);
                if (currentKind == CaseTokenKind.Separator && tokenStart < i)
                {
                    tokens.Add(
                        new CaseToken(CaseTokenKind.Separator, tokenStart, i - tokenStart, false)
                    );
                }

                if (currentKind != CaseTokenKind.Word)
                {
                    currentKind = CaseTokenKind.Word;
                    tokenStart = i;
                    lastCategory = CharacterCategory.None;
                }
                else if (ShouldStartNewWord(category, lastCategory, value, i) && tokenStart < i)
                {
                    tokens.Add(CreateWordToken(value, tokenStart, i - tokenStart));
                    tokenStart = i;
                    lastCategory = CharacterCategory.None;
                }

                if (category != CharacterCategory.Other)
                {
                    lastCategory = category;
                }
            }

            if (currentKind == CaseTokenKind.Separator && tokenStart < valueLength)
            {
                tokens.Add(
                    new CaseToken(
                        CaseTokenKind.Separator,
                        tokenStart,
                        valueLength - tokenStart,
                        false
                    )
                );
            }
            else if (currentKind == CaseTokenKind.Word && tokenStart < valueLength)
            {
                tokens.Add(CreateWordToken(value, tokenStart, valueLength - tokenStart));
            }
        }

        private static CharacterCategory CategorizeChar(char value)
        {
            if (char.IsDigit(value))
            {
                return CharacterCategory.Digit;
            }

            if (char.IsLetter(value))
            {
                return char.IsUpper(value) ? CharacterCategory.Upper : CharacterCategory.Lower;
            }

            return CharacterCategory.Other;
        }

        private static bool ShouldStartNewWord(
            CharacterCategory currentCategory,
            CharacterCategory lastCategory,
            string value,
            int index
        )
        {
            if (
                lastCategory == CharacterCategory.None
                || currentCategory == CharacterCategory.Other
            )
            {
                return false;
            }

            if (currentCategory == CharacterCategory.Upper)
            {
                if (
                    lastCategory == CharacterCategory.Lower
                    || lastCategory == CharacterCategory.Digit
                )
                {
                    return true;
                }

                if (lastCategory == CharacterCategory.Upper)
                {
                    int nextIndex = index + 1;
                    if (nextIndex < value.Length && char.IsLower(value[nextIndex]))
                    {
                        return true;
                    }
                }
            }

            bool lastWasDigit = lastCategory == CharacterCategory.Digit;
            bool currentIsDigit = currentCategory == CharacterCategory.Digit;
            bool lastWasLetter =
                lastCategory == CharacterCategory.Lower || lastCategory == CharacterCategory.Upper;
            bool currentIsLetter =
                currentCategory == CharacterCategory.Lower
                || currentCategory == CharacterCategory.Upper;

            if (currentIsDigit && lastWasLetter)
            {
                return true;
            }

            if (currentIsLetter && lastWasDigit)
            {
                return currentCategory == CharacterCategory.Upper;
            }

            return false;
        }

        private static CaseToken CreateWordToken(string value, int start, int length)
        {
            bool hasUppercase = false;
            int end = start + length;
            for (int i = start; i < end; ++i)
            {
                char current = value[i];
                if (char.IsLetter(current) && char.IsUpper(current))
                {
                    hasUppercase = true;
                    break;
                }
            }

            return new CaseToken(CaseTokenKind.Word, start, length, hasUppercase);
        }

        private static string SanitizeWord(ReadOnlySpan<char> value)
        {
            using PooledResource<StringBuilder> builderResource = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder builder
            );

            foreach (char current in value)
            {
                if (!CharsToStrip.Contains(current))
                {
                    _ = builder.Append(current);
                }
            }

            return builder.ToString();
        }

        private static bool TryFindFirstSanitizedCharacter(ReadOnlySpan<char> value, out int index)
        {
            int valueLength = value.Length;
            for (int i = 0; i < valueLength; ++i)
            {
                if (!CharsToStrip.Contains(value[i]))
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        private static bool ContainsSurrogate(ReadOnlySpan<char> value, int startIndex)
        {
            ReadOnlySpan<char> remaining = value.Slice(startIndex);
            foreach (char current in remaining)
            {
                if (char.IsSurrogate(current))
                {
                    return true;
                }
            }

            return false;
        }

        private static void AppendSanitizedWordWithCasing(
            StringBuilder builder,
            ReadOnlySpan<char> word,
            int firstCharacterIndex,
            bool uppercaseFirstLetter
        )
        {
            char firstCharacter = word[firstCharacterIndex];
            _ = builder.Append(
                uppercaseFirstLetter
                    ? char.ToUpperInvariant(firstCharacter)
                    : char.ToLowerInvariant(firstCharacter)
            );

            ReadOnlySpan<char> remaining = word.Slice(firstCharacterIndex + 1);
            foreach (char current in remaining)
            {
                if (CharsToStrip.Contains(current))
                {
                    continue;
                }

                _ = builder.Append(char.ToLowerInvariant(current));
            }
        }

        private static void AppendSanitizedLowerInvariant(
            StringBuilder builder,
            ReadOnlySpan<char> word,
            int firstCharacterIndex
        )
        {
            if (!ContainsSurrogate(word, firstCharacterIndex))
            {
                AppendSanitizedWordWithCasing(
                    builder,
                    word,
                    firstCharacterIndex,
                    uppercaseFirstLetter: false
                );
                return;
            }

            string sanitized = SanitizeWord(word);
            _ = builder.Append(sanitized.ToLowerInvariant());
        }

        /// <summary>
        /// Replaces accented characters with their unaccented ASCII base, leaving everything else
        /// alone.
        /// </summary>
        /// <remarks>
        /// Normalization is skipped when the string is already in Form D, and refused input is
        /// returned unchanged rather than thrown from: <see cref="string.Normalize(NormalizationForm)"/>
        /// throws <see cref="ArgumentException"/> on a lone surrogate, which is a shape real data
        /// arrives in, and a slug is not worth failing a caller over.
        /// </remarks>
        private static string FoldDiacritics(string value)
        {
            string decomposed;
            try
            {
                if (value.IsNormalized(NormalizationForm.FormD))
                {
                    decomposed = value;
                }
                else
                {
                    decomposed = value.Normalize(NormalizationForm.FormD);
                }
            }
            catch (ArgumentException)
            {
                return value;
            }

            int firstMark = -1;
            int decomposedLength = decomposed.Length;
            for (int i = 0; i < decomposedLength; ++i)
            {
                if (
                    CharUnicodeInfo.GetUnicodeCategory(decomposed[i])
                    == UnicodeCategory.NonSpacingMark
                )
                {
                    firstMark = i;
                    break;
                }
            }

            if (firstMark < 0)
            {
                return decomposed;
            }

            using PooledResource<StringBuilder> pooled = Buffers.GetStringBuilder(
                decomposed.Length,
                out StringBuilder builder
            );
            builder.Append(decomposed, 0, firstMark);
            int decomposedLength2 = decomposed.Length;
            for (int i = firstMark; i < decomposedLength2; ++i)
            {
                char current = decomposed[i];
                if (CharUnicodeInfo.GetUnicodeCategory(current) != UnicodeCategory.NonSpacingMark)
                {
                    builder.Append(current);
                }
            }

            return builder.ToString();
        }

        private static string ToDelimitedCase(string value, char delimiter)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            using PooledResource<List<CaseToken>> tokensBuffer = Buffers<CaseToken>.GetList(
                Math.Min(value.Length, MaxInitialTokenCapacity),
                out List<CaseToken> tokens
            );
            TokenizeForCase(value, tokens);
            if (tokens.Count == 0)
            {
                return string.Empty;
            }

            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder stringBuilder
            );

            bool previousWasWord = false;
            bool previousWasNumeric = false;
            bool previousHadUppercase = false;
            bool forceDelimiter = false;

            int tokensCount = tokens.Count;
            for (int i = 0; i < tokensCount; ++i)
            {
                CaseToken token = tokens[i];
                if (token.Kind == CaseTokenKind.Separator)
                {
                    if (previousWasWord)
                    {
                        forceDelimiter = true;
                    }

                    continue;
                }

                ReadOnlySpan<char> sanitized = value.AsSpan(token.Start, token.Length);
                if (!TryFindFirstSanitizedCharacter(sanitized, out int firstCharacterIndex))
                {
                    continue;
                }

                bool isNumeric = true;
                bool hasLetter = false;
                int sanitizedLength = sanitized.Length;
                for (int j = firstCharacterIndex; j < sanitizedLength; ++j)
                {
                    char current = sanitized[j];
                    if (CharsToStrip.Contains(current))
                    {
                        continue;
                    }

                    if (!char.IsDigit(current))
                    {
                        isNumeric = false;
                    }

                    if (char.IsLetter(current))
                    {
                        hasLetter = true;
                    }
                }

                bool startsWithDigit = char.IsDigit(sanitized[firstCharacterIndex]);
                bool tokenHasUppercase = token.HasUppercase;

                bool nextWordHasUppercase = false;
                int tokensCount2 = tokens.Count;
                for (int lookahead = i + 1; lookahead < tokensCount2; ++lookahead)
                {
                    CaseToken lookaheadToken = tokens[lookahead];
                    if (lookaheadToken.Kind == CaseTokenKind.Separator)
                    {
                        continue;
                    }

                    ReadOnlySpan<char> lookaheadSanitized = value.AsSpan(
                        lookaheadToken.Start,
                        lookaheadToken.Length
                    );
                    if (!TryFindFirstSanitizedCharacter(lookaheadSanitized, out _))
                    {
                        continue;
                    }

                    nextWordHasUppercase = lookaheadToken.HasUppercase;
                    break;
                }

                bool allowDigitLetterContinuation =
                    previousWasWord
                    && !forceDelimiter
                    && startsWithDigit
                    && hasLetter
                    && !tokenHasUppercase
                    && !previousHadUppercase
                    && !nextWordHasUppercase;

                bool allowNumericContinuation =
                    previousWasWord
                    && !forceDelimiter
                    && isNumeric
                    && !previousWasNumeric
                    && !previousHadUppercase
                    && !nextWordHasUppercase;

                if (!allowDigitLetterContinuation && !allowNumericContinuation && previousWasWord)
                {
                    if (0 < stringBuilder.Length && stringBuilder[^1] != delimiter)
                    {
                        _ = stringBuilder.Append(delimiter);
                    }
                }

                AppendSanitizedLowerInvariant(stringBuilder, sanitized, firstCharacterIndex);
                previousWasWord = true;
                previousWasNumeric = isNumeric;
                previousHadUppercase = tokenHasUppercase;
                forceDelimiter = false;
            }

            return stringBuilder.ToString();
        }

        private static bool StartsWithLowercaseWord(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            int valueLength = value.Length;
            for (int i = 0; i < valueLength; ++i)
            {
                char c = value[i];
                if (CharsToStrip.Contains(c))
                {
                    continue;
                }

                if (WordSeparators.Contains(c) || char.IsWhiteSpace(c))
                {
                    continue;
                }

                if (char.IsLetter(c))
                {
                    return char.IsLower(c);
                }

                if (char.IsDigit(c))
                {
                    return false;
                }
            }

            return false;
        }

        private static void AppendTitleCasedWord(StringBuilder builder, ReadOnlySpan<char> word)
        {
            if (word.IsEmpty)
            {
                return;
            }

            bool firstLetterHandled = false;
            foreach (char current in word)
            {
                if (!firstLetterHandled && char.IsLetter(current))
                {
                    _ = builder.Append(char.ToUpperInvariant(current));
                    firstLetterHandled = true;
                }
                else if (!firstLetterHandled && char.IsDigit(current))
                {
                    _ = builder.Append(current);
                }
                else if (!firstLetterHandled)
                {
                    _ = builder.Append(current);
                }
                else if (char.IsLetter(current))
                {
                    _ = builder.Append(char.ToLowerInvariant(current));
                }
                else
                {
                    _ = builder.Append(current);
                }
            }
        }

        private static void AppendLowerInvariant(StringBuilder builder, ReadOnlySpan<char> value)
        {
            if (value.IsEmpty)
            {
                return;
            }

            foreach (char current in value)
            {
                _ = builder.Append(
                    char.IsLetter(current) ? char.ToLowerInvariant(current) : current
                );
            }
        }

        private static bool IsAllUppercaseLetters(ReadOnlySpan<char> value)
        {
            if (value.IsEmpty)
            {
                return false;
            }

            bool foundLetter = false;
            foreach (char current in value)
            {
                if (!char.IsLetter(current))
                {
                    continue;
                }

                foundLetter = true;
                if (!char.IsUpper(current))
                {
                    return false;
                }
            }

            return foundLetter;
        }

        private static string ToTitleCaseInternal(string value, bool preserveSeparators)
        {
            if (string.IsNullOrEmpty(value))
            {
                return string.Empty;
            }

            using PooledResource<List<CaseToken>> tokensBuffer = Buffers<CaseToken>.GetList(
                Math.Min(value.Length, MaxInitialTokenCapacity),
                out List<CaseToken> tokens
            );
            TokenizeForCase(value, tokens);
            if (tokens.Count == 0)
            {
                return string.Empty;
            }

            bool startsWithLowerWord = StartsWithLowercaseWord(value);

            using PooledResource<StringBuilder> stringBuilderBuffer = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder stringBuilder
            );

            CaseTokenKind? previousTokenKind = null;
            int previousWordLength = 0;
            bool pendingSpace = false;

            foreach (CaseToken token in tokens)
            {
                if (token.Kind == CaseTokenKind.Separator)
                {
                    if (preserveSeparators)
                    {
                        _ = stringBuilder.Append(value, token.Start, token.Length);
                    }
                    else if (0 < stringBuilder.Length)
                    {
                        pendingSpace = true;
                    }

                    previousTokenKind = CaseTokenKind.Separator;
                    previousWordLength = 0;
                    continue;
                }

                ReadOnlySpan<char> sanitized = value.AsSpan(token.Start, token.Length);
                if (sanitized.IsEmpty)
                {
                    previousTokenKind = CaseTokenKind.Word;
                    continue;
                }

                bool implicitBoundary = previousTokenKind == CaseTokenKind.Word;
                bool treatAsContinuation =
                    implicitBoundary
                    && startsWithLowerWord
                    && previousWordLength <= 1
                    && IsAllUppercaseLetters(sanitized);

                if (implicitBoundary && !treatAsContinuation)
                {
                    bool shouldInsertSpace = !startsWithLowerWord;
                    if (preserveSeparators)
                    {
                        if (shouldInsertSpace)
                        {
                            _ = stringBuilder.Append(' ');
                        }
                    }
                    else if (shouldInsertSpace && 0 < stringBuilder.Length)
                    {
                        pendingSpace = true;
                    }
                }

                if (!preserveSeparators && pendingSpace)
                {
                    _ = stringBuilder.Append(' ');
                    pendingSpace = false;
                }

                if (treatAsContinuation)
                {
                    AppendLowerInvariant(stringBuilder, sanitized);
                    previousWordLength += sanitized.Length;
                }
                else
                {
                    AppendTitleCasedWord(stringBuilder, sanitized);
                    previousWordLength = sanitized.Length;
                }

                previousTokenKind = CaseTokenKind.Word;
            }

            if (stringBuilder.Length == 0)
            {
                return string.Empty;
            }

            return stringBuilder.ToString();
        }

        // Cut before a surrogate pair so truncation cannot create an unencodable character.
        private static int WholeCharacterLength(string input, int length)
        {
            if (
                0 < length
                && length < input.Length
                && char.IsHighSurrogate(input[length - 1])
                && char.IsLowSurrogate(input[length])
            )
            {
                return length - 1;
            }

            return length;
        }

        private static bool IsAlreadyCamelCase(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }

            bool hasSeenLetter = false;

            int valueLength = value.Length;
            for (int i = 0; i < valueLength; ++i)
            {
                char c = value[i];

                if (WordSeparators.Contains(c) || char.IsWhiteSpace(c) || CharsToStrip.Contains(c))
                {
                    return false;
                }

                if (char.IsLetter(c))
                {
                    if (!hasSeenLetter)
                    {
                        if (!char.IsLower(c))
                        {
                            return false;
                        }

                        hasSeenLetter = true;
                    }

                    if (char.IsUpper(c))
                    {
                        int nextIndex = i + 1;
                        if (nextIndex < value.Length && char.IsUpper(value[nextIndex]))
                        {
                            return false;
                        }
                    }
                }
                else if (!char.IsDigit(c))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool IsLikelyBase64(string s)
        {
            int len = s.Length;
            if (len == 0 || (len & 3) != 0)
            {
                return false;
            }

            int padding = 0;
            if (s[len - 1] == '=')
            {
                padding = 1;
                if (s[len - 2] == '=')
                {
                    padding = 2;
                }
            }

            int effectiveLen = len - padding;
            for (int i = 0; i < effectiveLen; ++i)
            {
                char c = s[i];
                bool isAlphaUpper = c is >= 'A' and <= 'Z';
                bool isAlphaLower = c is >= 'a' and <= 'z';
                bool isDigit = c is >= '0' and <= '9';
                bool isPlusSlash = c == '+' || c == '/';
                if (!(isAlphaUpper || isAlphaLower || isDigit || isPlusSlash))
                {
                    return false;
                }
            }

            for (int i = 0; i < effectiveLen; ++i)
            {
                if (s[i] == '=')
                {
                    return false;
                }
            }

            return true;
        }

        private static bool TryDecodeBase64Utf8(string s, out string result)
        {
            if (!IsLikelyBase64(s))
            {
                result = string.Empty;
                return false;
            }

            int len = s.Length;
            int padding = 0;
            if (0 < len && s[len - 1] == '=')
            {
                padding = 1;
                if (1 < len && s[len - 2] == '=')
                {
                    padding = 2;
                }
            }

            int outputLen = (len >> 2) * 3 - padding;
            if (outputLen < 0)
            {
                result = string.Empty;
                return false;
            }

            byte[] buffer = SystemArrayPool<byte>.RentForPrivateOwner(outputLen);
            try
            {
                int k = 0;
                for (int i = 0; i < len; i += 4)
                {
                    int v0 = Base64Map(s[i]);
                    int v1 = Base64Map(s[i + 1]);
                    char c2 = s[i + 2];
                    char c3 = s[i + 3];
                    int v2 = c2 == '=' ? 0 : Base64Map(c2);
                    int v3 = c3 == '=' ? 0 : Base64Map(c3);

                    if (v0 < 0 || v1 < 0 || (c2 != '=' && v2 < 0) || (c3 != '=' && v3 < 0))
                    {
                        result = string.Empty;
                        return false;
                    }

                    if (k < outputLen)
                    {
                        buffer[k++] = (byte)((v0 << 2) | (v1 >> 4));
                    }
                    if (k < outputLen)
                    {
                        buffer[k++] = (byte)((v1 << 4) | (v2 >> 2));
                    }
                    if (k < outputLen)
                    {
                        buffer[k++] = (byte)((v2 << 6) | v3);
                    }
                }

                try
                {
                    result = StrictUtf8.GetString(buffer.AsSpan(0, outputLen));
                    return true;
                }
                catch (ArgumentException)
                {
                    // Valid Base64 can decode to invalid UTF-8; refuse instead of substituting characters.
                    result = string.Empty;
                    return false;
                }
            }
            finally
            {
                SystemArrayPool<byte>.ReturnForPrivateOwner(
                    buffer,
                    PooledArrayClearPolicy<byte>.ClearOnReturn
                );
            }
        }

        private static int Base64Map(char c)
        {
            if (c is >= 'A' and <= 'Z')
            {
                return c - 'A';
            }
            if (c is >= 'a' and <= 'z')
            {
                return c - 'a' + 26;
            }
            if (c is >= '0' and <= '9')
            {
                return c - '0' + 52;
            }
            if (c == '+')
            {
                return 62;
            }
            if (c == '/')
            {
                return 63;
            }
            return -1;
        }

        private static string RemoveCombiningDotAboveIfPresent(string value)
        {
            if (string.IsNullOrEmpty(value))
            {
                return value;
            }

            bool containsSpecialCharacter = false;
            int valueLength = value.Length;
            for (int i = 0; i < valueLength; ++i)
            {
                char c = value[i];
                if (c == CombiningDotAbove || c == CapitalIWithDot)
                {
                    containsSpecialCharacter = true;
                    break;
                }
            }

            if (!containsSpecialCharacter)
            {
                return value;
            }

            using PooledResource<StringBuilder> builderResource = Buffers.GetStringBuilder(
                value.Length,
                out StringBuilder builder
            );

            int valueLength11 = value.Length;
            for (int i = 0; i < valueLength11; ++i)
            {
                char c = value[i];
                if (c == CombiningDotAbove)
                {
                    continue;
                }

                if (c == CapitalIWithDot)
                {
                    _ = builder.Append(char.ToLowerInvariant('I'));
                    continue;
                }

                _ = builder.Append(c);
            }

            return builder.ToString();
        }

        /// <summary>Fills one row per character of <paramref name="longer"/>, reusing the same row.</summary>
        /// <param name="longer">The text to walk. Folded here when <paramref name="ignoreCase"/> is set.</param>
        /// <param name="shorter">The text of one row, already folded when <paramref name="ignoreCase"/> is set.</param>
        /// <param name="row">Scratch space with one entry per character of <paramref name="shorter"/>.</param>
        /// <param name="ignoreCase">Whether to fold each character of <paramref name="longer"/>.</param>
        private static int EditDistance(
            ReadOnlySpan<char> longer,
            ReadOnlySpan<char> shorter,
            Span<int> row,
            bool ignoreCase
        )
        {
            int rowLength = row.Length;
            for (int index = 0; index < rowLength; ++index)
            {
                row[index] = index + 1;
            }

            int distance = 0;
            int longerLength = longer.Length;
            for (int longerIndex = 0; longerIndex < longerLength; ++longerIndex)
            {
                char current = longer[longerIndex];
                if (ignoreCase)
                {
                    current = FoldCase(current);
                }

                int diagonal = longerIndex;
                distance = longerIndex + 1;
                for (int index = 0; index < rowLength; ++index)
                {
                    ref int cell = ref row[index];
                    int above = cell;
                    int substitution = shorter[index] == current ? diagonal : diagonal + 1;
                    int cheapest = (above < distance ? above : distance) + 1;
                    distance = cheapest < substitution ? cheapest : substitution;

                    diagonal = above;
                    cell = distance;
                }
            }

            return distance;
        }

        private static bool AreEqual(char left, char right, bool ignoreCase)
        {
            return left == right || (ignoreCase && FoldCase(left) == FoldCase(right));
        }

        private static void FoldCase(ReadOnlySpan<char> text, Span<char> folded)
        {
            int length = text.Length;
            for (int index = 0; index < length; ++index)
            {
                folded[index] = FoldCase(text[index]);
            }
        }

        private static char FoldCase(char value)
        {
            if (value < 128)
            {
                return 'a' <= value && value <= 'z' ? (char)(value - 32) : value;
            }

            return char.ToUpperInvariant(value);
        }

        private enum CharacterCategory
        {
            None,
            Lower,
            Upper,
            Digit,
            Other,
        }

        private enum CaseTokenKind
        {
            Word,
            Separator,
        }

        private readonly struct CaseToken
        {
            public CaseTokenKind Kind { get; }

            public int Start { get; }

            public int Length { get; }

            public bool HasUppercase { get; }

            public CaseToken(CaseTokenKind kind, int start, int length, bool hasUppercase)
            {
                Kind = kind;
                Start = start;
                Length = length;
                HasUppercase = hasUppercase;
            }
        }
    }
}
