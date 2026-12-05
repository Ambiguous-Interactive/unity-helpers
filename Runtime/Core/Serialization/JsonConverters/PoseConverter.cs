// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Unity poses to and from JSON.</summary>
    public sealed class PoseConverter : JsonConverter<Pose>
    {
        public static readonly PoseConverter Instance = new();

        private static readonly JsonEncodedText PositionProp = JsonEncodedText.Encode(
            nameof(Pose.position)
        );
        private static readonly JsonEncodedText RotationProp = JsonEncodedText.Encode(
            nameof(Pose.rotation)
        );

        private PoseConverter() { }

        public override Pose Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            Pose pose = new();

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return pose;
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(PositionProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        pose.position = JsonSerializer.Deserialize<Vector3>(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(RotationProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        pose.rotation = JsonSerializer.Deserialize<Quaternion>(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Pose");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Pose");
        }

        public override void Write(Utf8JsonWriter writer, Pose value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WritePropertyName(PositionProp);
            JsonSerializer.Serialize(writer, value.position, options);
            writer.WritePropertyName(RotationProp);
            JsonSerializer.Serialize(writer, value.rotation, options);
            writer.WriteEndObject();
        }
    }
}
