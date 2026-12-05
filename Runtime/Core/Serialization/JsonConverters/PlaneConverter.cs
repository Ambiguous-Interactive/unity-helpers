// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts planes to and from JSON without renormalizing their saved geometry.</summary>
    public sealed class PlaneConverter : JsonConverter<Plane>
    {
        public static readonly PlaneConverter Instance = new();

        private static readonly JsonEncodedText NormalProp = JsonEncodedText.Encode(
            nameof(Plane.normal)
        );
        private static readonly JsonEncodedText DistanceProp = JsonEncodedText.Encode(
            nameof(Plane.distance)
        );

        private PlaneConverter() { }

        public override Plane Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            Plane plane = new();

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return plane;
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(NormalProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        plane.normal = JsonSerializer.Deserialize<Vector3>(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(DistanceProp.EncodedUtf8Bytes))
                    {
                        reader.Read();
                        plane.distance = reader.GetSingle();
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Plane");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Plane");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Plane value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WritePropertyName(NormalProp);
            JsonSerializer.Serialize(writer, value.normal, options);
            writer.WriteNumber(DistanceProp, value.distance);
            writer.WriteEndObject();
        }
    }
}
