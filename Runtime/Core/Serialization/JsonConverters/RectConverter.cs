// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts rectangles to and from JSON, including unbounded dimensions when enabled.</summary>
    public sealed class RectConverter : JsonConverter<Rect>
    {
        public static readonly RectConverter Instance = new();

        private static readonly JsonEncodedText XProp = JsonEncodedText.Encode(nameof(Rect.x));
        private static readonly JsonEncodedText YProp = JsonEncodedText.Encode(nameof(Rect.y));
        private static readonly JsonEncodedText WProp = JsonEncodedText.Encode(nameof(Rect.width));
        private static readonly JsonEncodedText HProp = JsonEncodedText.Encode(nameof(Rect.height));

        private RectConverter() { }

        public override Rect Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            float x = 0f;
            float y = 0f;
            float w = 0f;
            float h = 0f;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new Rect(x, y, w, h);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(nameof(Rect.x)))
                    {
                        reader.Read();
                        x = JsonInfinity.ReadFinite(ref reader);
                    }
                    else if (reader.ValueTextEquals(nameof(Rect.y)))
                    {
                        reader.Read();
                        y = JsonInfinity.ReadFinite(ref reader);
                    }
                    else if (reader.ValueTextEquals(nameof(Rect.width)))
                    {
                        reader.Read();
                        w = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Rect.height)))
                    {
                        reader.Read();
                        h = JsonInfinity.Read(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Rect");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Rect");
        }

        public override void Write(Utf8JsonWriter writer, Rect value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber(XProp, value.x);
            writer.WriteNumber(YProp, value.y);
            JsonInfinity.Write(writer, WProp, value.width, options);
            JsonInfinity.Write(writer, HProp, value.height, options);
            writer.WriteEndObject();
        }
    }
}
