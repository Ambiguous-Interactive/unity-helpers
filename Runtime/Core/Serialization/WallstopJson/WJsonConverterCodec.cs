// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Calls one converter exactly as System.Text.Json calls a converter for a single value.
    /// </summary>
    internal sealed class WJsonConverterCodec<T> : WJsonCodec<T>
    {
        private readonly JsonConverter<T> _converter;
        private readonly bool _handlesNull;
        private readonly bool _checksElementDepth;

        internal WJsonConverterCodec(JsonConverter<T> converter, bool checksElementDepth = false)
        {
            _checksElementDepth = checksElementDepth;
            _converter = converter;
            _handlesNull = converter.HandleNull;
        }

        private static bool Consumed(
            JsonTokenType firstToken,
            int depth,
            long position,
            ref Utf8JsonReader reader
        )
        {
            switch (firstToken)
            {
                case JsonTokenType.StartObject:
                    return reader.TokenType == JsonTokenType.EndObject
                        && reader.CurrentDepth == depth;
                case JsonTokenType.StartArray:
                    return reader.TokenType == JsonTokenType.EndArray
                        && reader.CurrentDepth == depth;
                default:
                    return reader.BytesConsumed == position;
            }
        }

        /// <inheritdoc />
        public override T Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            JsonTokenType firstToken = reader.TokenType;
            if (firstToken == JsonTokenType.Null && default(T) == null && !_handlesNull)
            {
                return default;
            }

            int depth = reader.CurrentDepth;
            long position = reader.BytesConsumed;
            T value = _converter.Read(ref reader, typeof(T), options);
            if (!Consumed(firstToken, depth, position, ref reader))
            {
                throw WJsonCodecs.Declined();
            }

            return value;
        }

        internal override bool ChecksElementDepth(JsonSerializerOptions options)
        {
            return _checksElementDepth;
        }

        /// <inheritdoc />
        internal override void WriteValue(
            Utf8JsonWriter writer,
            T value,
            JsonSerializerOptions options
        )
        {
            if (value == null && !_handlesNull)
            {
                writer.WriteNullValue();
                return;
            }

            int depth = writer.CurrentDepth;
            try
            {
                _converter.Write(writer, value, options);
            }
            catch (InvalidOperationException error)
                when (depth < writer.CurrentDepth && writer.CurrentDepth == writer.Options.MaxDepth)
            {
                // A converter can reach the writer limit inside its own object or array.
                throw new JsonException(
                    "The converter exceeded the JSON writer depth limit.",
                    error
                );
            }

            if (writer.CurrentDepth != depth)
            {
                throw WJsonCodecs.Declined();
            }
        }
    }
}
