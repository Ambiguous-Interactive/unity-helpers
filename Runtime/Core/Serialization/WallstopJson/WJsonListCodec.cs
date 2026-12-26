// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System.Collections.Generic;
    using System.Text.Json;

    internal sealed class WJsonListCodec<T> : WJsonCodec<List<T>>
    {
        private readonly WJsonCodec<T> _element;

        internal WJsonListCodec(WJsonCodec<T> element)
        {
            _element = element;
        }

        /// <inheritdoc />
        public override List<T> Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.Null)
            {
                return null;
            }

            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw WJsonCodecs.Declined();
            }

            List<T> elements = new();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return elements;
                }

                T element = _element.Read(ref reader, options);
                elements.Add(element);
            }

            throw WJsonCodecs.Declined();
        }

        internal override bool ChecksElementDepth(JsonSerializerOptions options)
        {
            return true;
        }

        /// <inheritdoc />
        internal override void WriteValue(
            Utf8JsonWriter writer,
            List<T> value,
            JsonSerializerOptions options
        )
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStartArray();
            // As in System.Text.Json, an element getter can change the remaining list.
            for (int index = 0; index < value.Count; ++index)
            {
                // Check the first non-scalar element once, at the depth shared by all items.
                if (index == 0 && _element.ChecksElementDepth(options))
                {
                    WJsonCodecs.CheckDepth(writer, options);
                }
                _element.WriteValue(writer, value[index], options);
            }

            writer.WriteEndArray();
        }
    }
}
