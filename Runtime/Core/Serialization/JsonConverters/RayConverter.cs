// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Unity rays to and from JSON.</summary>
    public sealed class RayConverter : JsonConverter<Ray>
    {
        public static readonly RayConverter Instance = new();

        private static readonly JsonEncodedText OriginProp = JsonEncodedText.Encode(
            nameof(Ray.origin)
        );
        private static readonly JsonEncodedText DirectionProp = JsonEncodedText.Encode(
            nameof(Ray.direction)
        );

        private RayConverter() { }

        public override Ray Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            Ray ray = new();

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
                        ray.origin = JsonSerializer.Deserialize<Vector3>(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(DirectionProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        ray.direction = JsonSerializer.Deserialize<Vector3>(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Ray");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Ray");
        }

        public override void Write(Utf8JsonWriter writer, Ray value, JsonSerializerOptions options)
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
