// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System.Text.Json;
    using WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters;

    internal sealed class WJsonArrayCodec<T> : WJsonCodec<T[]>
    {
        private readonly WJsonCodec<T> _element;
        private readonly int _maxDepth;

        internal WJsonArrayCodec(WJsonCodec<T> element, int maxDepth)
        {
            _element = element;
            _maxDepth = maxDepth;
        }

        /// <inheritdoc />
        public override T[] Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw WJsonCodecs.Declined();
            }

            JsonArrayAccumulator<T> elements = default;
            try
            {
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                    {
                        return elements.Finish();
                    }

                    T item = _element.Read(ref reader, options);
                    elements.Add(item);
                }
            }
            finally
            {
                elements.Dispose();
            }

            throw WJsonCodecs.Declined();
        }

        /// <inheritdoc />
        public override void Write(Utf8JsonWriter writer, T[] value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            WJsonCodecs.EnsureDepth(writer, _maxDepth);
            writer.WriteStartArray();
            foreach (T element in value)
            {
                _element.Write(writer, element, options);
            }

            writer.WriteEndArray();
        }
    }
}
