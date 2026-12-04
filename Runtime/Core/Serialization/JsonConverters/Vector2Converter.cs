// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Vector2 components to and from JSON, including named infinities when enabled.</summary>
    public sealed class Vector2Converter : JsonConverter<Vector2>
    {
        public static readonly Vector2Converter Instance = new();

        private static readonly JsonEncodedText XProp = JsonEncodedText.Encode(nameof(Vector2.x));
        private static readonly JsonEncodedText YProp = JsonEncodedText.Encode(nameof(Vector2.y));

        private Vector2Converter() { }

        public override Vector2 Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            float x = 0;
            float y = 0;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new Vector2(x, y);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(nameof(Vector2.x)))
                    {
                        reader.Read();
                        x = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector2.y)))
                    {
                        reader.Read();
                        y = JsonInfinity.Read(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Vector2");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Vector2");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Vector2 value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            JsonInfinity.Write(writer, XProp, value.x, options);
            JsonInfinity.Write(writer, YProp, value.y, options);
            writer.WriteEndObject();
        }
    }
}
