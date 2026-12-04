// MIT License - Copyright (c) 2025 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System;
    using System.Text.Json;
    using System.Text.Json.Serialization;
    using UnityEngine;

    /// <summary>Converts gradients and their color-space settings to and from JSON.</summary>
    public sealed class GradientConverter : JsonConverter<Gradient>
    {
        /// <summary>The number of keys a <see cref="Gradient"/> stores per channel.</summary>
        private const int MaximumKeys = 8;
        private const string ColorSpaceName = "colorSpace";

        public static readonly GradientConverter Instance = new();

        private static readonly JsonEncodedText ModeProp = JsonEncodedText.Encode("mode");
#if UNITY_2022_2_OR_NEWER
        private static readonly JsonEncodedText ColorSpaceProp = JsonEncodedText.Encode(
            ColorSpaceName
        );
#endif
        private static readonly JsonEncodedText ColorKeysProp = JsonEncodedText.Encode("colorKeys");
        private static readonly JsonEncodedText AlphaKeysProp = JsonEncodedText.Encode("alphaKeys");

        private static readonly JsonEncodedText ColorProp = JsonEncodedText.Encode("color");
        private static readonly JsonEncodedText AlphaProp = JsonEncodedText.Encode("alpha");
        private static readonly JsonEncodedText TimeProp = JsonEncodedText.Encode("time");

        private GradientConverter() { }

        /// <remarks>
        /// Unity's <see cref="Gradient"/> setters do not throw past the ceiling: they log an error
        /// and keep the first eight keys, so a payload with more silently loses the rest and fills
        /// the player log. Refusing it names the payload instead.
        /// </remarks>
        private static void RefuseKeyOverflow(int count, string member)
        {
            if (MaximumKeys < count)
            {
                throw new JsonException(
                    $"Gradient.{member} holds at most {MaximumKeys} keys, but the payload "
                        + $"delivered {count}."
                );
            }
        }

        private static GradientColorKey ReadColorKey(
            ref Utf8JsonReader reader,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Invalid colorKey token");
            }

            Color c = default;
            float t = 0f;
            bool haveColor = false;
            bool haveTime = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new GradientColorKey(haveColor ? c : default, haveTime ? t : 0f);
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("color"))
                    {
                        reader.Read();
                        c = JsonSerializer.Deserialize<Color>(ref reader, options);
                        haveColor = true;
                    }
                    else if (reader.ValueTextEquals("time"))
                    {
                        reader.Read();
                        t = reader.GetSingle();
                        haveTime = true;
                    }
                    else
                    {
                        throw new JsonException("Unknown property for GradientColorKey");
                    }
                }
            }
            throw new JsonException("Incomplete JSON for GradientColorKey");
        }

        private static GradientAlphaKey ReadAlphaKey(ref Utf8JsonReader reader)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException("Invalid alphaKey token");
            }

            float a = 0f;
            float t = 0f;
            bool haveA = false;
            bool haveT = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return new GradientAlphaKey(haveA ? a : 0f, haveT ? t : 0f);
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("alpha"))
                    {
                        reader.Read();
                        a = reader.GetSingle();
                        haveA = true;
                    }
                    else if (reader.ValueTextEquals("time"))
                    {
                        reader.Read();
                        t = reader.GetSingle();
                        haveT = true;
                    }
                    else
                    {
                        throw new JsonException("Unknown property for GradientAlphaKey");
                    }
                }
            }
            throw new JsonException("Incomplete JSON for GradientAlphaKey");
        }

        public override Gradient Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        )
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                throw new JsonException($"Invalid token type {reader.TokenType}");
            }

            GradientColorKey[] colorKeys = null;
            GradientAlphaKey[] alphaKeys = null;
            GradientMode mode = GradientMode.Blend;
            bool haveMode = false;
#if UNITY_2022_2_OR_NEWER
            ColorSpace? colorSpace = null;
#endif

            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    Gradient g = new();
                    if (colorKeys != null)
                    {
                        g.colorKeys = colorKeys;
                    }

                    if (alphaKeys != null)
                    {
                        g.alphaKeys = alphaKeys;
                    }

                    g.mode = haveMode ? mode : GradientMode.Blend;
#if UNITY_2022_2_OR_NEWER
                    if (colorSpace.HasValue)
                    {
                        g.colorSpace = colorSpace.Value;
                    }
#endif
                    return g;
                }
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    if (reader.ValueTextEquals("mode"))
                    {
                        reader.Read();
                        mode = JsonSerializer.Deserialize<GradientMode>(ref reader, options);
                        haveMode = true;
                    }
                    else if (reader.ValueTextEquals(ColorSpaceName))
                    {
                        reader.Read();
                        ColorSpace parsedColorSpace = JsonSerializer.Deserialize<ColorSpace>(
                            ref reader,
                            options
                        );
                        if (
                            parsedColorSpace
                            is not (
                                ColorSpace.Uninitialized
                                or ColorSpace.Gamma
                                or ColorSpace.Linear
                            )
                        )
                        {
                            throw new JsonException("Invalid color space for Gradient");
                        }
#if UNITY_2022_2_OR_NEWER
                        colorSpace = parsedColorSpace;
#endif
                    }
                    else if (reader.ValueTextEquals("colorKeys"))
                    {
                        reader.Read();
                        if (reader.TokenType != JsonTokenType.StartArray)
                        {
                            throw new JsonException("colorKeys must be an array");
                        }
                        JsonArrayAccumulator<GradientColorKey> colorAccumulator = default;
                        try
                        {
                            while (reader.Read())
                            {
                                if (reader.TokenType == JsonTokenType.EndArray)
                                {
                                    break;
                                }

                                colorAccumulator.Add(ReadColorKey(ref reader, options));
                            }
                            RefuseKeyOverflow(colorAccumulator.Count, "colorKeys");
                            colorKeys = colorAccumulator.Finish();
                        }
                        finally
                        {
                            colorAccumulator.Dispose();
                        }
                    }
                    else if (reader.ValueTextEquals("alphaKeys"))
                    {
                        reader.Read();
                        if (reader.TokenType != JsonTokenType.StartArray)
                        {
                            throw new JsonException("alphaKeys must be an array");
                        }
                        JsonArrayAccumulator<GradientAlphaKey> alphaAccumulator = default;
                        try
                        {
                            while (reader.Read())
                            {
                                if (reader.TokenType == JsonTokenType.EndArray)
                                {
                                    break;
                                }

                                alphaAccumulator.Add(ReadAlphaKey(ref reader));
                            }
                            RefuseKeyOverflow(alphaAccumulator.Count, "alphaKeys");
                            alphaKeys = alphaAccumulator.Finish();
                        }
                        finally
                        {
                            alphaAccumulator.Dispose();
                        }
                    }
                    else
                    {
                        throw new JsonException("Unknown property for Gradient");
                    }
                }
            }

            throw new JsonException("Incomplete JSON for Gradient");
        }

        public override void Write(
            Utf8JsonWriter writer,
            Gradient value,
            JsonSerializerOptions options
        )
        {
            writer.WriteStartObject();
            writer.WritePropertyName(ModeProp);
            JsonSerializer.Serialize(writer, value.mode, options);
#if UNITY_2022_2_OR_NEWER
            ColorSpace colorSpace = value.colorSpace;
            if (colorSpace != ColorSpace.Uninitialized)
            {
                writer.WritePropertyName(ColorSpaceProp);
                JsonSerializer.Serialize(writer, colorSpace, options);
            }
#endif

            writer.WritePropertyName(ColorKeysProp);
            writer.WriteStartArray();
            foreach (GradientColorKey ck in value.colorKeys)
            {
                writer.WriteStartObject();
                writer.WritePropertyName(ColorProp);
                JsonSerializer.Serialize(writer, ck.color, options);
                writer.WriteNumber(TimeProp, ck.time);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WritePropertyName(AlphaKeysProp);
            writer.WriteStartArray();
            foreach (GradientAlphaKey ak in value.alphaKeys)
            {
                writer.WriteStartObject();
                writer.WriteNumber(AlphaProp, ak.alpha);
                writer.WriteNumber(TimeProp, ak.time);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();

            writer.WriteEndObject();
        }
    }
}
