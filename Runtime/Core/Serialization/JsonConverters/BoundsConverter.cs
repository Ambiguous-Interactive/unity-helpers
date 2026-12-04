// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts bounds to and from JSON, including unbounded dimensions when enabled.</summary>
    public sealed class BoundsConverter : JsonConverter<Bounds>
    {
        public static readonly BoundsConverter Instance = new();

        private static readonly JsonEncodedText CenterProp = JsonEncodedText.Encode("center");
        private static readonly JsonEncodedText SizeProp = JsonEncodedText.Encode("size");

        private BoundsConverter() { }

        private static Vector3 ReadCompleteVector(
            ref Utf8JsonReader reader,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Vector3 must be an object");
            }

            bool haveX = false;
            bool haveY = false;
            bool haveZ = false;
            float x = 0;
            float y = 0;
            float z = 0;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    if (!haveX || !haveY || !haveZ)
                    {
                        throw new JsonException("Incomplete JSON for Vector3");
                    }
                    return new Vector3(x, y, z);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals(nameof(Vector3.x)))
                    {
                        reader.Read();
                        x = JsonInfinity.Read(ref reader, options);
                        haveX = true;
                    }
                    else if (reader.ValueTextEquals(nameof(Vector3.y)))
                    {
                        reader.Read();
                        y = JsonInfinity.Read(ref reader, options);
                        haveY = true;
                    }
                    else if (reader.ValueTextEquals(nameof(Vector3.z)))
                    {
                        reader.Read();
                        z = JsonInfinity.Read(ref reader, options);
                        haveZ = true;
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Vector3");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Vector3");
        }

        public override Bounds Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            Vector3 center = default;
            Vector3 size = default;
            bool haveCenter = false;
            bool haveSize = false;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new Bounds(haveCenter ? center : default, haveSize ? size : default);
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("center"))
                    {
                        reader.Read();
                        center = ReadCompleteVector(ref reader, options);
                        haveCenter = true;
                    }
                    else if (reader.ValueTextEquals("size"))
                    {
                        reader.Read();
                        size = ReadCompleteVector(ref reader, options);
                        haveSize = true;
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Bounds");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Bounds");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Bounds value,
            JsonSerializerOptions options
        )
        {
            Vector3 size = value.size;
            Vector3 extents = value.extents;
            if (
                (float.IsInfinity(size.x) && !float.IsInfinity(extents.x))
                || (float.IsInfinity(size.y) && !float.IsInfinity(extents.y))
                || (float.IsInfinity(size.z) && !float.IsInfinity(extents.z))
            )
            {
                throw new ArgumentException(
                    "A finite bounds extent overflowed when converted to size.",
                    nameof(value)
                );
            }

            writer.WriteStartObject();
            writer.WritePropertyName(CenterProp);
            JsonSerializer.Serialize(writer, value.center, options);
            writer.WritePropertyName(SizeProp);
            JsonSerializer.Serialize(writer, size, options);
            writer.WriteEndObject();
        }
    }
}
