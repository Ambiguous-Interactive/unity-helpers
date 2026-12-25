// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Threading;

    /// <summary>Provides cached names, values and parsing for an enum known by its runtime type.</summary>
    public static class EnumValues
    {
        private static readonly ConcurrentDictionary<Type, Array> Values = new();
        private static readonly Func<Type, Array> CreateValues = Enum.GetValues;
        private static readonly ConcurrentDictionary<Type, EnumMetadata> Metadata = new();
        private static readonly Func<Type, EnumMetadata> CreateMetadata = ReadMetadata;
        private static readonly ConcurrentDictionary<Type, string[]> DeclarationNames = new();
        private static readonly Func<Type, string[]> CreateDeclarationNames = ReadDeclarationNames;

        /// <summary>Gets the shared values in unsigned numeric order, retaining aliases.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <returns>The same cached array for subsequent calls with this type.</returns>
        /// <remarks>Never modify the returned array. Cache publication is thread-safe; failed reads are not cached.</remarks>
        /// <exception cref="ArgumentNullException">The type is null.</exception>
        /// <exception cref="ArgumentException">The type is not an enum.</exception>
        public static Array Of(Type enumType)
        {
            Type type = RequireEnumType(enumType);
            return Values.GetOrAdd(type, CreateValues);
        }

        /// <summary>Tries to read shared declared values without throwing for unsupported enum types.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <param name="values">The shared array, or null when the type is unsupported.</param>
        /// <returns>Whether the enum values could be read.</returns>
        /// <remarks>Never modify the returned array. ArgumentException, InvalidOperationException and NotSupportedException produce false; other exceptions propagate.</remarks>
        public static bool TryGetValues(Type enumType, out Array values)
        {
            return TryRead(enumType, Values, CreateValues, out values);
        }

        /// <summary>Gets a read-only view of the cached names in the same order as <see cref="Of"/>.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <returns>All declared names in unsigned numeric order, including aliases.</returns>
        /// <remarks>The view shares the cache used for parsing. Values are not boxed until the first parse. Use <c>ToArray()</c> for a mutable copy.</remarks>
        /// <exception cref="ArgumentNullException">The type is null.</exception>
        /// <exception cref="ArgumentException">The type is not an enum.</exception>
        public static ReadOnlySpan<string> GetNames(Type enumType)
        {
            Type type = RequireEnumType(enumType);
            return Metadata.GetOrAdd(type, CreateMetadata).Names;
        }

        /// <summary>Gets the cached names in declaration order, including aliases.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <returns>A shared read-only view in metadata order, or reflection order when tokens are unavailable.</returns>
        /// <remarks>Use <see cref="GetNames"/> when pairing names by index with <see cref="Of"/>.</remarks>
        /// <exception cref="ArgumentNullException">The type is null.</exception>
        /// <exception cref="ArgumentException">The type is not an enum.</exception>
        /// <exception cref="InvalidOperationException">The runtime cannot provide matching enum fields and values.</exception>
        public static ReadOnlySpan<string> GetNamesInDeclarationOrder(Type enumType)
        {
            Type type = RequireEnumType(enumType);
            return DeclarationNames.GetOrAdd(type, CreateDeclarationNames);
        }

        /// <summary>Tries to read the cached names in the same order as <see cref="Of"/>.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <param name="names">The shared read-only view, or an empty span on failure.</param>
        /// <returns>Whether both names and values can be read, even if no names are declared.</returns>
        /// <remarks>Values are not boxed until the first parse.</remarks>
        public static bool TryGetNames(Type enumType, out ReadOnlySpan<string> names)
        {
            bool found = TryRead(enumType, Metadata, CreateMetadata, out EnumMetadata cached);
            names = found ? cached.Names : default;
            return found;
        }

        /// <summary>Parses a declared name on a runtime enum type.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <param name="name">The declared name to match.</param>
        /// <param name="ignoreCase">Whether ordinal case folding is applied.</param>
        /// <param name="value">The boxed enum value, or null when no unique declared name matches.</param>
        /// <returns>Whether exactly one distinct declared value matched.</returns>
        /// <remarks>Names matching distinct values under the selected comparison are ambiguous and fail. Aliases with one value are accepted.</remarks>
        public static bool TryParse(
            Type enumType,
            ReadOnlySpan<char> name,
            bool ignoreCase,
            out object value
        )
        {
            return TryParseCore(enumType, name, ignoreCase, allowFallback: false, out value);
        }

        /// <summary>Parses a declared name first, then tries the runtime's numeric, whitespace and flags rules.</summary>
        /// <param name="enumType">The enum type to read.</param>
        /// <param name="text">A name, number or comma-separated list of names.</param>
        /// <param name="ignoreCase">Whether to match names without regard to case.</param>
        /// <param name="value">The boxed enum value, or null on failure.</param>
        /// <returns>False for null or unsupported types, invalid text or ambiguous names.</returns>
        /// <remarks>Declared names reuse cached values. Fallback can allocate and accepts undeclared numbers within the underlying type's range.</remarks>
        public static bool TryParseWithFallback(
            Type enumType,
            ReadOnlySpan<char> text,
            bool ignoreCase,
            out object value
        )
        {
            return TryParseCore(enumType, text, ignoreCase, allowFallback: true, out value);
        }

        /// <summary>Converts an integer to a runtime enum type when the underlying type can hold it.</summary>
        /// <param name="enumType">The enum type to create.</param>
        /// <param name="value">The numeric value.</param>
        /// <param name="result">The boxed enum value, or null when the value cannot be represented.</param>
        /// <returns>Whether the enum value was created.</returns>
        /// <remarks>The value need not be declared. Values outside the underlying type's range fail.</remarks>
        public static bool TryFromInteger(Type enumType, long value, out object result)
        {
            if (enumType == null || !enumType.IsEnum)
            {
                result = null;
                return false;
            }

            Type underlying = Enum.GetUnderlyingType(enumType);
            if (!IsInRange(underlying, value))
            {
                result = null;
                return false;
            }

            try
            {
                result = Enum.ToObject(enumType, value);
                return true;
            }
            catch (ArgumentException)
            {
                result = null;
                return false;
            }
        }

        internal static FieldInfo[] GetFieldsInDeclarationOrder(Type type)
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static;
            FieldInfo[] fields = type.GetFields(Flags);
            try
            {
                Array.Sort(fields, CompareFieldDeclaration);
                return fields;
            }
            catch (Exception exception)
                when (exception is NotSupportedException || exception is InvalidOperationException)
            {
                // Sorting may have moved some fields before the runtime rejected a token.
                return type.GetFields(Flags);
            }
        }

        internal static bool TryParseDeclaredName<T>(
            ReadOnlySpan<char> name,
            StringComparison comparison,
            ReadOnlySpan<string> names,
            ReadOnlySpan<T> values,
            out T value,
            out bool ambiguous
        )
        {
            bool found = false;
            T candidate = default;
            int nameCount = names.Length;
            for (int index = 0; index < nameCount; ++index)
            {
                if (!name.Equals(names[index].AsSpan(), comparison))
                {
                    continue;
                }

                T current = values[index];
                if (found && !EqualityComparer<T>.Default.Equals(candidate, current))
                {
                    value = default;
                    ambiguous = true;
                    return false;
                }

                candidate = current;
                found = true;
            }

            value = candidate;
            ambiguous = false;
            return found;
        }

        internal static bool CanUseFallback<T>(
            ReadOnlySpan<char> text,
            StringComparison comparison,
            ReadOnlySpan<string> names,
            ReadOnlySpan<T> values
        )
        {
            if (text.IsWhiteSpace())
            {
                return false;
            }
            if (comparison != StringComparison.OrdinalIgnoreCase)
            {
                return comparison == StringComparison.Ordinal;
            }

            while (!text.IsEmpty)
            {
                int comma = text.IndexOf(',');
                ReadOnlySpan<char> token = (comma < 0 ? text : text.Slice(0, comma)).Trim();
                if (
                    !TryParseDeclaredName(
                        token,
                        comparison,
                        names,
                        values,
                        out _,
                        out bool ambiguous
                    ) && ambiguous
                )
                {
                    return false;
                }
                if (comma < 0)
                {
                    break;
                }
                text = text.Slice(comma + 1);
            }
            return true;
        }

        private static int CompareFieldDeclaration(FieldInfo left, FieldInfo right)
        {
            return left.MetadataToken.CompareTo(right.MetadataToken);
        }

        private static string[] ReadDeclarationNames(Type enumType)
        {
            // Only publish menu labels for types whose values the parser can read.
            int count = Metadata.GetOrAdd(enumType, CreateMetadata).Names.Length;
            FieldInfo[] fields = GetFieldsInDeclarationOrder(enumType);
            if (fields.Length != count)
            {
                throw new InvalidOperationException(
                    "Enum fields and names have different lengths."
                );
            }
            string[] names = new string[count];
            for (int index = 0; index < count; ++index)
            {
                names[index] = fields[index].Name;
            }
            return names;
        }

        private static Type RequireEnumType(Type enumType)
        {
            if (enumType == null)
            {
                throw new ArgumentNullException(nameof(enumType));
            }
            return GetEnumType(enumType)
                ?? throw new ArgumentException("The type must be an enum.", nameof(enumType));
        }

        private static Type GetEnumType(Type enumType)
        {
            // A TypeDelegator can compare equal to the real type but order signed names differently.
            Type type = enumType?.UnderlyingSystemType;
            return type != null && type.IsEnum ? type : null;
        }

        private static bool TryRead<T>(
            Type enumType,
            ConcurrentDictionary<Type, T> cache,
            Func<Type, T> create,
            out T result
        )
        {
            try
            {
                Type type = GetEnumType(enumType);
                if (type != null)
                {
                    result = cache.GetOrAdd(type, create);
                    return true;
                }
            }
            catch (Exception exception) when (IsUnsupportedType(exception))
            {
                // Unsupported metadata uses the common failure result below.
            }
            result = default;
            return false;
        }

        private static bool IsUnsupportedType(Exception exception)
        {
            return exception
                is ArgumentException
                    or InvalidOperationException
                    or NotSupportedException;
        }

        private static bool TryParseCore(
            Type enumType,
            ReadOnlySpan<char> text,
            bool ignoreCase,
            bool allowFallback,
            out object value
        )
        {
            try
            {
                Type type = GetEnumType(enumType);
                if (type == null)
                {
                    value = null;
                    return false;
                }

                EnumMetadata metadata = Metadata.GetOrAdd(type, CreateMetadata);
                ReadOnlySpan<string> names = metadata.Names;
                ReadOnlySpan<object> values = GetBoxedValues(type, metadata);
                StringComparison comparison = ignoreCase
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal;

                if (
                    TryParseDeclaredName(
                        text,
                        comparison,
                        names,
                        values,
                        out object declared,
                        out bool ambiguous
                    )
                )
                {
                    value = declared;
                    return true;
                }
                if (
                    allowFallback
                    && !ambiguous
                    && CanUseFallback(text, comparison, names, values)
                    && Enum.TryParse(type, text.ToString(), ignoreCase, out object parsed)
                )
                {
                    value = parsed;
                    return true;
                }
            }
            catch (Exception exception) when (IsUnsupportedType(exception))
            {
                // A runtime may expose names without supporting boxed values for this type.
            }
            value = null;
            return false;
        }

        private static EnumMetadata ReadMetadata(Type enumType)
        {
            // Some types expose names but no values, so those must prove both before publishing.
            Array values = CanBoxValues(enumType) ? null : Enum.GetValues(enumType);
            string[] names = Enum.GetNames(enumType);
            if (values != null)
            {
                RequireMatchingLength(names, values);
            }
            return new EnumMetadata(names);
        }

        private static bool CanBoxValues(Type enumType)
        {
            try
            {
                // Unity's Mono can box a value of an open generic enum whose values it cannot list.
                return !enumType.ContainsGenericParameters
                    && IsInRange(Enum.GetUnderlyingType(enumType), 0)
                    && Enum.ToObject(enumType, 0) != null;
            }
            catch (Exception exception) when (IsUnsupportedType(exception))
            {
                return false;
            }
        }

        private static object[] GetBoxedValues(Type enumType, EnumMetadata metadata)
        {
            object[] published = Volatile.Read(ref metadata.BoxedValues);
            if (published != null)
            {
                return published;
            }

            // Pair names with a private copy so a caller editing Of(type) cannot change parsing.
            Array values = Enum.GetValues(enumType);
            RequireMatchingLength(metadata.Names, values);
            int count = values.Length;
            object[] copy = new object[count];
            for (int index = 0; index < count; ++index)
            {
                copy[index] = values.GetValue(index);
            }

            // Publish only a full copy, and keep the first one so repeated parses share its boxes.
            return Interlocked.CompareExchange(ref metadata.BoxedValues, copy, null) ?? copy;
        }

        private static void RequireMatchingLength(string[] names, Array values)
        {
            if (names.Length != values.Length)
            {
                throw new InvalidOperationException(
                    "Enum names and values have different lengths."
                );
            }
        }

        private static bool IsInRange(Type underlying, long value)
        {
            switch (Type.GetTypeCode(underlying))
            {
                case TypeCode.SByte:
                    return sbyte.MinValue <= value && value <= sbyte.MaxValue;
                case TypeCode.Byte:
                    return 0 <= value && value <= byte.MaxValue;
                case TypeCode.Int16:
                    return short.MinValue <= value && value <= short.MaxValue;
                case TypeCode.UInt16:
                    return 0 <= value && value <= ushort.MaxValue;
                case TypeCode.Int32:
                    return int.MinValue <= value && value <= int.MaxValue;
                case TypeCode.UInt32:
                    return 0 <= value && value <= uint.MaxValue;
                case TypeCode.Int64:
                    return true;
                case TypeCode.UInt64:
                    return 0 <= value;
                default:
                    return false;
            }
        }

        private sealed class EnumMetadata
        {
            public readonly string[] Names;
            public object[] BoxedValues;

            public EnumMetadata(string[] names)
            {
                Names = names;
            }
        }
    }
}
