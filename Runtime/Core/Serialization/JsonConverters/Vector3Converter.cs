// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Vector3 components to and from JSON, including named infinities when enabled.</summary>
    public sealed class Vector3Converter : JsonConverter<Vector3>
    {
        public static readonly Vector3Converter Instance = new();

        private static readonly JsonEncodedText XProp = JsonEncodedText.Encode(nameof(Vector3.x));
        private static readonly JsonEncodedText YProp = JsonEncodedText.Encode(nameof(Vector3.y));
        private static readonly JsonEncodedText ZProp = JsonEncodedText.Encode(nameof(Vector3.z));

        private Vector3Converter() { }

        public override Vector3 Read(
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
            float z = 0;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new Vector3(x, y, z);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(nameof(Vector3.x)))
                    {
                        reader.Read();
                        x = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector3.y)))
                    {
                        reader.Read();
                        y = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector3.z)))
                    {
                        reader.Read();
                        z = JsonInfinity.Read(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Vector3");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Vector3");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Vector3 value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            JsonInfinity.Write(writer, XProp, value.x, options);
            JsonInfinity.Write(writer, YProp, value.y, options);
            JsonInfinity.Write(writer, ZProp, value.z, options);
            writer.WriteEndObject();
        }
    }
}
