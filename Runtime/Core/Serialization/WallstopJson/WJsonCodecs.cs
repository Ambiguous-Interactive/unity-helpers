// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Buffers;
    using System.Runtime.ExceptionServices;
    using System.Text;
    using System.Text.Encodings.Web;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;

    /// <summary>
    /// Decides whether generated code may serve a call, and runs it.
    /// </summary>
    /// <remarks>
    /// A refusal hands the call to System.Text.Json before any user code has run. Once decoding
    /// or encoding has started, retrying could repeat side effects or save a different value.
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

        internal static Exception AccessFailed(Exception error)
        {
#if !NET5_0_OR_GREATER
            /* The .NET Standard builds of System.Text.Json used by Unity invoke members through
               reflection. Preserve their exception boundary without invoking the member twice. */
            error = new System.Reflection.TargetInvocationException(error);
#endif
            return new AccessException(error);
        }

        /// <summary>The signal that generated code cannot serve this value.</summary>
        internal static Exception Declined()
        {
            return new NotSupportedException("Generated JSON code does not serve this value.");
        }

        internal static bool TryRead<T>(
            ReadOnlySpan<byte> utf8Json,
            Type type,
            JsonSerializerOptions options,
            out T value
        )
        {
            if (CanReadAs<T>(type) && TryGetCodec(type, options, out WJsonCodec codec))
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
            JsonReaderOptions readerOptions = new()
            {
                AllowTrailingCommas = options.AllowTrailingCommas,
                CommentHandling = options.ReadCommentHandling,
                MaxDepth = WJsonCodecContext.EffectiveMaxDepth(options),
            };
            Utf8JsonReader reader = new(utf8Json, readerOptions);
            try
            {
                if (!reader.Read())
                {
                    throw new JsonException("Expected a JSON value.");
                }

                T parsed = codec is WJsonCodec<T> typed
                    ? typed.Read(ref reader, options)
                    : (T)codec.ReadObject(ref reader, options);
                if (reader.Read())
                {
                    throw new JsonException("Unexpected content after the JSON value.");
                }

                value = parsed;
                return true;
            }
            catch (AccessException error)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
            catch (Exception error)
                when (error
                        is JsonException
                            or FormatException
                            or InvalidOperationException
                            or NotSupportedException
                )
            {
                // Match the serializer's public exception type, retaining the precise reader error.
                throw new JsonException(
                    $"Invalid JSON at byte {reader.TokenStartIndex}. {error.Message}",
                    error
                );
            }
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
            if (!CanReadAs<T>(type) || !TryGetCodec(type, options, out WJsonCodec codec))
            {
                value = default;
                return false;
            }

            byte[] buffer = null;
            int used = 0;
            bool encoded = false;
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
                encoded = true;
                return TryRead(new ReadOnlySpan<byte>(buffer, 0, used), codec, options, out value);
            }
            catch (ArgumentException) when (!encoded)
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

        internal static void CheckDepth(Utf8JsonWriter writer, JsonSerializerOptions options)
        {
            if (WJsonCodecContext.EffectiveMaxDepth(options) <= writer.CurrentDepth)
            {
                throw new JsonException("The JSON value exceeds the configured maximum depth.");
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
            catch (AccessException error)
            {
                ExceptionDispatchInfo.Capture(error.InnerException).Throw();
                throw;
            }
        }

        internal static bool TryGetCodec(
            Type type,
            JsonSerializerOptions options,
            out WJsonCodec codec
        )
        {
            if (!WJsonCodecRegistry.Contains(type))
            {
                codec = null;
                return false;
            }

            if (WJsonOptionsPlan.TryFind(options, out WJsonOptionsPlan plan))
            {
                return plan.TryGetCodec(type, options, out codec);
            }

            /* Normally reflection handles cold or mutable options. Without that fallback,
               bind for this call only so later option changes cannot leave a stale codec. */
            codec = JsonSerializer.IsReflectionEnabledByDefault ? null : Build(type, options);
            return codec != null;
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
#if UNITY_6000_5_OR_NEWER
            // Unity supplies System.Text.Json 8, which has no custom indentation settings.
            return true;
#else
            JsonWriterOptions defaults = new();
            return !options.WriteIndented
                || (
                    options.IndentCharacter == defaults.IndentCharacter
                    && options.IndentSize == defaults.IndentSize
                    && string.Equals(options.NewLine, defaults.NewLine, StringComparison.Ordinal)
                );
#endif
        }

        /// <summary>Whether generated code serves <paramref name="type"/> under these options.</summary>
        internal static bool Serves(Type type, JsonSerializerOptions options)
        {
            return WJsonCodecRegistry.Contains(type) && Build(type, options) != null;
        }

        internal static bool IgnoresNulls(JsonSerializerOptions options)
        {
#pragma warning disable SYSLIB0020 // Obsolete, but it still works, and DefaultIgnoreCondition does not show it.
            return options.IgnoreNullValues;
#pragma warning restore SYSLIB0020
        }

        /// <summary>Whether the generated and AOT writers can rely on the standard member names and selection.</summary>
        internal static bool UsesDefaultMetadata(IJsonTypeInfoResolver resolver)
        {
            return resolver == null
#if UNITY_5_3_OR_NEWER
                || ReferenceEquals(resolver, JsonConverters.GeometryJsonTypeInfoResolver.Default)
#endif
                || (
                    resolver.GetType() == typeof(DefaultJsonTypeInfoResolver)
                    && ((DefaultJsonTypeInfoResolver)resolver).Modifiers.Count == 0
                );
        }

        internal static bool UsesKnownConverters(JsonSerializerOptions options)
        {
            JavaScriptEncoder encoder = options.Encoder;
            if (encoder != null && encoder.GetType().Assembly != typeof(JavaScriptEncoder).Assembly)
            {
                return false;
            }

            // A converter can claim a nested value or change its answer after metadata was cached.
            Type package = typeof(JsonConverters.WJsonConverterRegistry);
            foreach (JsonConverter converter in options.Converters)
            {
                Type type = converter.GetType();
                if (type.Assembly == typeof(JsonConverter).Assembly)
                {
                    /* Even a framework factory can capture arbitrary code in an enum naming
                       policy. It must never run twice or keep a caller's options alive. */
                    if (!WJsonOptionsPlan.IsPackageConverter(converter))
                    {
                        return false;
                    }
                }
                else if (
                    type.Assembly != package.Assembly
                    || !string.Equals(type.Namespace, package.Namespace, StringComparison.Ordinal)
                )
                {
                    return false;
                }
            }

            return true;
        }

        private static bool CanReadAs<T>(Type type)
        {
            return type == typeof(T) || typeof(T).IsAssignableFrom(type);
        }

        private static bool Supports(JsonSerializerOptions options)
        {
            const JsonNumberHandling SupportedNumbers =
                JsonNumberHandling.AllowReadingFromString
                | JsonNumberHandling.AllowNamedFloatingPointLiterals;

            ReferenceHandler references = options.ReferenceHandler;
            return UsesDefaultMetadata(options.TypeInfoResolver)
                && UsesStableNames(options.PropertyNamingPolicy)
                && UsesKnownConverters(options)
                && (references == null || references == ReferenceHandler.IgnoreCycles)
                && (options.NumberHandling & ~SupportedNumbers) == 0
                && options.DefaultIgnoreCondition == JsonIgnoreCondition.Never
                && !IgnoresNulls(options)
                && options.UnmappedMemberHandling == JsonUnmappedMemberHandling.Skip
                && options.PreferredObjectCreationHandling == JsonObjectCreationHandling.Replace
#if !UNITY_6000_5_OR_NEWER
                && options.AllowDuplicateProperties
                && !options.RespectNullableAnnotations
                && !options.RespectRequiredConstructorParameters
#endif
            ;
        }

        private static bool UsesStableNames(JsonNamingPolicy policy)
        {
            // A custom policy can change after System.Text.Json cached the original names.
            return policy == null
                || ReferenceEquals(policy, JsonNamingPolicy.CamelCase)
                || ReferenceEquals(policy, JsonNamingPolicy.SnakeCaseLower)
                || ReferenceEquals(policy, JsonNamingPolicy.SnakeCaseUpper)
                || ReferenceEquals(policy, JsonNamingPolicy.KebabCaseLower)
                || ReferenceEquals(policy, JsonNamingPolicy.KebabCaseUpper);
        }

        private sealed class AccessException : Exception
        {
            internal AccessException(Exception cause)
                : base(null, cause) { }
        }
    }
}
