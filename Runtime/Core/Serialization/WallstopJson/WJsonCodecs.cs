// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Buffers;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;

    /// <summary>
    /// Decides whether generated code may serve a call, and runs it.
    /// </summary>
    /// <remarks>
    /// Each method that answers <c>false</c> leaves the call to System.Text.Json, which starts again
    /// from the first byte. Generated code therefore never has to reproduce an error: it only has to
    /// be right when it answers <c>true</c>.
    /// </remarks>
    internal static class WJsonCodecs
    {
        private const int MaxUtf8BytesPerChar = 3;

        // Longer text is measured first, so that the pool is not asked for three times its size.
        private const int MaxCharsWithoutCounting = 256 * 1024;

        private static readonly UTF8Encoding StrictUtf8 = new(
            encoderShouldEmitUTF8Identifier: false,
            throwOnInvalidBytes: true
        );

        /// <summary>The signal that generated code cannot serve this value.</summary>
        internal static Exception Declined()
        {
            return new NotSupportedException("Generated JSON code does not serve this value.");
        }

        /// <summary>
        /// Refuses to open an object or array whose content System.Text.Json might find too deep.
        /// </summary>
        internal static void EnsureDepth(Utf8JsonWriter writer, int maxDepth)
        {
            if (maxDepth <= writer.CurrentDepth + 1)
            {
                throw Declined();
            }
        }

        internal static bool TryRead<T>(
            ReadOnlySpan<byte> utf8Json,
            Type type,
            JsonSerializerOptions options,
            out T value
        )
        {
            if (TryGetCodec(type, options, out WJsonCodec codec))
            {
                return TryRead(utf8Json, codec, options, out value);
            }

            value = default;
            return false;
        }

        internal static bool TryRead<T>(
            ReadOnlySpan<byte> utf8Json,
            WJsonCodec codec,
            JsonSerializerOptions options,
            out T value
        )
        {
            try
            {
                JsonReaderOptions readerOptions = new()
                {
                    AllowTrailingCommas = options.AllowTrailingCommas,
                    CommentHandling = options.ReadCommentHandling,
                    MaxDepth = WJsonCodecContext.EffectiveMaxDepth(options),
                };
                Utf8JsonReader reader = new(utf8Json, readerOptions);
                if (reader.Read())
                {
                    T read = codec is WJsonCodec<T> typed
                        ? typed.Read(ref reader, options)
                        : (T)codec.ReadObject(ref reader, options);

                    // Reading on rejects anything that follows the value.
                    if (!reader.Read())
                    {
                        value = read;
                        return true;
                    }
                }
            }
            catch (Exception)
            {
                // System.Text.Json reads the payload again and reports what is wrong with it.
            }

            value = default;
            return false;
        }

        /// <summary>
        /// Reads JSON text through the same UTF-8 form that System.Text.Json makes of it.
        /// </summary>
        internal static bool TryReadText<T>(
            string json,
            Type type,
            JsonSerializerOptions options,
            out T value
        )
        {
            if (!TryGetCodec(type, options, out WJsonCodec codec))
            {
                value = default;
                return false;
            }

            byte[] buffer = null;
            int used = 0;
            try
            {
                int length = json.Length;
                int capacity =
                    length <= MaxCharsWithoutCounting
                        ? length * MaxUtf8BytesPerChar
                        : StrictUtf8.GetByteCount(json);
                buffer = ArrayPool<byte>.Shared.Rent(capacity);

                // Text that cannot be encoded leaves its first part in the buffer.
                used = buffer.Length;
                used = StrictUtf8.GetBytes(json, 0, length, buffer, 0);
                return TryRead(new ReadOnlySpan<byte>(buffer, 0, used), codec, options, out value);
            }
            catch (ArgumentException)
            {
                // Text with an unpaired surrogate, which System.Text.Json reports itself.
                value = default;
                return false;
            }
            finally
            {
                if (buffer != null)
                {
                    Array.Clear(buffer, 0, used);
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
        }

        internal static bool TryWrite(
            Utf8JsonWriter writer,
            object value,
            WJsonCodec codec,
            JsonSerializerOptions options
        )
        {
            try
            {
                codec.WriteObject(writer, value, options);
                writer.Flush();
                return true;
            }
            catch (Exception)
            {
                // System.Text.Json writes the value again and reports what is wrong with it.
                return false;
            }
        }

        internal static bool TryGetCodec(
            Type type,
            JsonSerializerOptions options,
            out WJsonCodec codec
        )
        {
            if (
                !WJsonCodecRegistry.Contains(type)
                || !WJsonOptionsPlan.TryFind(options, out WJsonOptionsPlan plan)
            )
            {
                codec = null;
                return false;
            }

            return plan.TryGetCodec(type, options, out codec);
        }

        /// <summary>
        /// Builds the codec of <paramref name="type"/>, or answers <c>null</c> when these options need
        /// something that generated code does not do.
        /// </summary>
        internal static WJsonCodec Build(Type type, JsonSerializerOptions options)
        {
            try
            {
                return Supports(options) ? new WJsonCodecContext(options).Contract(type) : null;
            }
            catch (Exception)
            {
                // A naming policy or converter that throws does so again inside System.Text.Json.
                return null;
            }
        }

        /// <summary>
        /// Whether indented output has the shape that a writer gives it when nobody asks for another.
        /// </summary>
        internal static bool UsesDefaultLayout(JsonSerializerOptions options)
        {
            JsonWriterOptions defaults = new();
            return !options.WriteIndented
                || (
                    options.IndentCharacter == defaults.IndentCharacter
                    && options.IndentSize == defaults.IndentSize
                    && string.Equals(options.NewLine, defaults.NewLine, StringComparison.Ordinal)
                );
        }

        /// <summary>Whether generated code serves <paramref name="type"/> under these options.</summary>
        internal static bool Serves(Type type, JsonSerializerOptions options)
        {
            return WJsonCodecRegistry.Contains(type) && Build(type, options) != null;
        }

        private static bool Supports(JsonSerializerOptions options)
        {
            const JsonNumberHandling SupportedNumbers =
                JsonNumberHandling.AllowReadingFromString
                | JsonNumberHandling.AllowNamedFloatingPointLiterals;

            ReferenceHandler references = options.ReferenceHandler;
            return JsonSerializer.IsReflectionEnabledByDefault
                && UsesDefaultMetadata(options.TypeInfoResolver)
                && (references == null || references == ReferenceHandler.IgnoreCycles)
                && (options.NumberHandling & ~SupportedNumbers) == 0
                && options.DefaultIgnoreCondition == JsonIgnoreCondition.Never
                && !IgnoresNulls(options)
                && options.UnmappedMemberHandling == JsonUnmappedMemberHandling.Skip
                && options.PreferredObjectCreationHandling == JsonObjectCreationHandling.Replace
                && options.AllowDuplicateProperties
                && !options.RespectNullableAnnotations
                && !options.RespectRequiredConstructorParameters;
        }

        private static bool IgnoresNulls(JsonSerializerOptions options)
        {
#pragma warning disable SYSLIB0020 // Obsolete, but it still works, and DefaultIgnoreCondition does not show it.
            return options.IgnoreNullValues;
#pragma warning restore SYSLIB0020
        }

        private static bool UsesDefaultMetadata(IJsonTypeInfoResolver resolver)
        {
            return resolver == null
                || (
                    resolver.GetType() == typeof(DefaultJsonTypeInfoResolver)
                    && ((DefaultJsonTypeInfoResolver)resolver).Modifiers.Count == 0
                );
        }
    }
}
