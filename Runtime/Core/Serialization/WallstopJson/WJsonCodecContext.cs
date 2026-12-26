// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using System.Text.Json.Serialization.Metadata;

    /// <summary>
    /// Hands the codecs for one set of options to generated code.
    /// </summary>
    /// <remarks>
    /// Every method throws when the options would make System.Text.Json treat the type in a way that
    /// generated code does not reproduce. <c>Serializer</c> then uses the ordinary path.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public sealed class WJsonCodecContext
    {
        // What System.Text.Json uses when MaxDepth is zero.
        private const int DefaultMaxDepth = 64;

        internal JsonSerializerOptions Options { get; }

        private int _memberDepth;

        private readonly Dictionary<Type, WJsonCodec> _contracts = new();

        internal WJsonCodecContext(JsonSerializerOptions options)
        {
            Options = options;
        }

        internal static int EffectiveMaxDepth(JsonSerializerOptions options)
        {
            int maxDepth = options.MaxDepth;
            return maxDepth == 0 ? DefaultMaxDepth : maxDepth;
        }

        /// <summary>The codec of a built-in type such as <c>int</c> or <c>string</c>.</summary>
        public WJsonCodec<T> Scalar<T>()
        {
            RequireUnclaimed(typeof(T));
            return WJsonScalars.Get<T>();
        }

        /// <summary>The codec of an enum.</summary>
        /// <param name="values">The distinct declared values.</param>
        /// <param name="indexOf">The position of a value in <paramref name="values"/>, or -1.</param>
        public WJsonCodec<T> Enumeration<T>(T[] values, Func<T, int> indexOf)
            where T : struct, Enum
        {
            JsonConverter claimer = FindClaimer(typeof(T));
            JsonConverter converter = claimer switch
            {
                // This direct call also makes IL2CPP compile the converter that the other cases create.
                null => JsonMetadataServices.GetEnumConverter<T>(Options),
                // GetConverter requires metadata even for an enum claimed by a known factory.
                JsonStringEnumConverter
                or JsonStringEnumConverter<T>
                or JsonNumberEnumConverter<T> => ((JsonConverterFactory)claimer).CreateConverter(
                    typeof(T),
                    Options
                ),
                _ => null,
            };

            return converter is JsonConverter<T> typed
                ? new WJsonEnumCodec<T>(typed, values, indexOf, Options)
                : throw WJsonCodecs.Declined();
        }

        /// <summary>The codec of a type that one of this package's converters writes.</summary>
        public WJsonCodec<T> Converted<T>()
        {
            return
                FindClaimer(typeof(T)) is JsonConverter<T> converter
                && converter.GetType().Assembly == typeof(WJsonCodecContext).Assembly
                ? new WJsonConverterCodec<T>(converter)
                : throw WJsonCodecs.Declined();
        }

        /// <summary>The codec of another <c>[WJsonContract]</c> type.</summary>
        public WJsonCodec<T> Contract<T>()
        {
            return Contract(typeof(T)) is WJsonCodec<T> typed
                ? RememberDepth(typed)
                : throw WJsonCodecs.Declined();
        }

        /// <summary>The codec of a nullable value.</summary>
        public WJsonCodec<T?> Nullable<T>(WJsonCodec<T> element)
            where T : struct
        {
            RequireUnclaimed(typeof(T?));
            return new WJsonNullableCodec<T>(element);
        }

        /// <summary>The codec of an array.</summary>
        public WJsonCodec<T[]> Array<T>(WJsonCodec<T> element)
        {
            RequireUnclaimed(typeof(T[]));
            return RememberDepth(new WJsonArrayCodec<T>(element));
        }

        /// <summary>The codec of a list.</summary>
        public WJsonCodec<List<T>> List<T>(WJsonCodec<T> element)
        {
            RequireUnclaimed(typeof(List<T>));
            return RememberDepth(new WJsonListCodec<T>(element));
        }

        internal WJsonCodec Contract(Type type)
        {
            if (_contracts.TryGetValue(type, out WJsonCodec known))
            {
                return known;
            }

            RequireUnclaimed(type);
            if (!WJsonCodecRegistry.TryCreate(type, out WJsonCodec codec))
            {
                throw WJsonCodecs.Declined();
            }

            int parentDepth = _memberDepth;
            _memberDepth = 0;
            codec.Bind(this);
            codec.ContainerDepth = _memberDepth + 1;
            _memberDepth = parentDepth;
            _contracts[type] = codec;
            return codec;
        }

        private WJsonCodec<T> RememberDepth<T>(WJsonCodec<T> member)
        {
            _memberDepth = Math.Max(_memberDepth, member.ContainerDepth);
            return member;
        }

        private void RequireUnclaimed(Type type)
        {
            if (FindClaimer(type) != null)
            {
                throw WJsonCodecs.Declined();
            }
        }

        private JsonConverter FindClaimer(Type type)
        {
            foreach (JsonConverter converter in Options.Converters)
            {
                if (converter != null && converter.CanConvert(type))
                {
                    return converter;
                }
            }

            return null;
        }
    }
}
