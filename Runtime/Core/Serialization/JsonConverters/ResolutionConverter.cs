// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts display resolutions and refresh rates to and from JSON.</summary>
    public sealed class ResolutionConverter : JsonConverter<Resolution>
    {
        /// <summary>Gets the shared resolution converter.</summary>
        public static readonly ResolutionConverter Instance = new();

        private static readonly JsonEncodedText WidthProp = JsonEncodedText.Encode("width");
        private static readonly JsonEncodedText HeightProp = JsonEncodedText.Encode("height");
        private static readonly JsonEncodedText RefreshRateProp = JsonEncodedText.Encode(
            "refreshRate"
        );
        private static readonly JsonEncodedText RefreshRatioProp = JsonEncodedText.Encode(
            "refreshRateRatio"
        );
        private static readonly JsonEncodedText RatioNumProp = JsonEncodedText.Encode("numerator");
        private static readonly JsonEncodedText RatioDenProp = JsonEncodedText.Encode(
            "denominator"
        );
        private static readonly JsonEncodedText RatioValProp = JsonEncodedText.Encode("value");

        private ResolutionConverter() { }

        private static int RoundRefreshRate(uint numerator, uint denominator)
        {
            if (denominator == 0)
            {
                return 0;
            }

            double rounded = Math.Round((double)numerator / denominator);
            return (int)Math.Min(rounded, int.MaxValue);
        }

        private static (uint? Numerator, uint? Denominator) ReadRefreshRateRatio(
            ref Utf8JsonReader reader
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("refreshRateRatio must be an object");
            }

            uint? numerator = null;
            uint? denominator = null;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return (numerator, denominator);
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals(RatioNumProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    numerator = reader.GetUInt32();
                }
                else if (reader.ValueTextEquals(RatioDenProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    denominator = reader.GetUInt32();
                }
                else if (reader.ValueTextEquals(RatioValProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    reader.GetSingle();
                }
                else
                {
                    throw new JsonException("Unknown property for refreshRateRatio");
                }
            }

            throw new JsonException("Incomplete JSON for refreshRateRatio");
        }

        /// <inheritdoc />
        public override Resolution Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            int width = 0;
            int height = 0;
            int? refreshRate = null;
            uint? numerator = null;
            uint? denominator = null;

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    Resolution resolution = new() { width = width, height = height };
#if UNITY_2022_2_OR_NEWER
                    if (numerator.HasValue && denominator.HasValue)
                    {
                        resolution.refreshRateRatio = new RefreshRate
                        {
                            numerator = numerator.Value,
                            denominator = denominator.Value,
                        };
                    }
                    else if (0 < refreshRate.GetValueOrDefault())
                    {
                        resolution.refreshRateRatio = new RefreshRate
                        {
                            numerator = (uint)refreshRate.Value,
                            denominator = 1,
                        };
                    }
#else
                    resolution.refreshRate = refreshRate
                        ?? RoundRefreshRate(
                            numerator.GetValueOrDefault(),
                            denominator.GetValueOrDefault()
                        );
#endif
                    return resolution;
                }

                if (reader.TokenType != JsonTokenType.PropertyName)
                {
                    continue;
                }

                if (reader.ValueTextEquals(WidthProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    width = reader.GetInt32();
                }
                else if (reader.ValueTextEquals(HeightProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    height = reader.GetInt32();
                }
                else if (reader.ValueTextEquals(RefreshRateProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    refreshRate = reader.GetInt32();
                }
                else if (reader.ValueTextEquals(RefreshRatioProp.EncodedUtf8Bytes))
                {
                    reader.Read();
                    (numerator, denominator) = ReadRefreshRateRatio(ref reader);
                }
                else
                {
                    throw new JsonException("Unknown property for Resolution");
                }
            }

            throw new JsonException("Incomplete JSON for Resolution");
        }

        /// <inheritdoc />
        public override void Write(
            Utf8JsonWriter writer,
            Resolution value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WriteNumber(WidthProp, value.width);
            writer.WriteNumber(HeightProp, value.height);
#if UNITY_2022_2_OR_NEWER
            RefreshRate ratio = value.refreshRateRatio;
            int hertz = RoundRefreshRate(ratio.numerator, ratio.denominator);
            writer.WriteNumber(RefreshRateProp, hertz);
            writer.WritePropertyName(RefreshRatioProp);
            writer.WriteStartObject();
            writer.WriteNumber(RatioNumProp, ratio.numerator);
            writer.WriteNumber(RatioDenProp, ratio.denominator);
            writer.WriteEndObject();
#else
            writer.WriteNumber(RefreshRateProp, value.refreshRate);
#endif
            writer.WriteEndObject();
        }
    }
}
