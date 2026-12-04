// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts Vector4 components to and from JSON, including named infinities when enabled.</summary>
    public sealed class Vector4Converter : JsonConverter<Vector4>
    {
        public static readonly Vector4Converter Instance = new();

        private static readonly JsonEncodedText XProp = JsonEncodedText.Encode(nameof(Vector4.x));
        private static readonly JsonEncodedText YProp = JsonEncodedText.Encode(nameof(Vector4.y));
        private static readonly JsonEncodedText ZProp = JsonEncodedText.Encode(nameof(Vector4.z));
        private static readonly JsonEncodedText WProp = JsonEncodedText.Encode(nameof(Vector4.w));

        private Vector4Converter() { }

        public override Vector4 Read(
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
            float w = 0;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new Vector4(x, y, z, w);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(nameof(Vector4.x)))
                    {
                        reader.Read();
                        x = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector4.y)))
                    {
                        reader.Read();
                        y = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector4.z)))
                    {
                        reader.Read();
                        z = JsonInfinity.Read(ref reader, options);
                    }
                    else if (reader.ValueTextEquals(nameof(Vector4.w)))
                    {
                        reader.Read();
                        w = JsonInfinity.Read(ref reader, options);
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Vector4");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Vector4");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Vector4 value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            JsonInfinity.Write(writer, XProp, value.x, options);
            JsonInfinity.Write(writer, YProp, value.y, options);
            JsonInfinity.Write(writer, ZProp, value.z, options);
            JsonInfinity.Write(writer, WProp, value.w, options);
            writer.WriteEndObject();
        }
    }
}
