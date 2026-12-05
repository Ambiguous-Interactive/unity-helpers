// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Unity 2D rays to and from JSON.</summary>
    public sealed class Ray2DConverter : JsonConverter<Ray2D>
    {
        public static readonly Ray2DConverter Instance = new();

        private static readonly JsonEncodedText OriginProp = JsonEncodedText.Encode(
            nameof(Ray2D.origin)
        );
        private static readonly JsonEncodedText DirectionProp = JsonEncodedText.Encode(
            nameof(Ray2D.direction)
        );

        private Ray2DConverter() { }

        public override Ray2D Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            Ray2D ray = new();

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return ray;
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(OriginProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        ray.origin = JsonSerializer.Deserialize<Vector2>(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(DirectionProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        ray.direction = JsonSerializer.Deserialize<Vector2>(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Ray2D");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Ray2D");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Ray2D value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WritePropertyName(OriginProp);
            JsonSerializer.Serialize(writer, value.origin, options);
            writer.WritePropertyName(DirectionProp);
            JsonSerializer.Serialize(writer, value.direction, options);
            writer.WriteEndObject();
        }
    }
}
