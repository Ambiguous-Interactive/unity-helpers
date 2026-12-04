// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.JsonConverters
{
    using System.Text.Json;
    using System.Text.Json.Serialization;

    internal static class JsonInfinity
    {
        private const string PositiveLiteral = "Infinity";
        private const string NegativeLiteral = "-Infinity";

        internal static float Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && AllowsNamedLiterals(options))
            {
                if (reader.ValueTextEquals(PositiveLiteral))
                {
                    return float.PositiveInfinity;
                }

                if (reader.ValueTextEquals(NegativeLiteral))
                {
                    return float.NegativeInfinity;
                }
            }

            return ReadFinite(ref reader);
        }

        internal static float ReadFinite(ref Utf8JsonReader reader)
        {
            float value = reader.GetSingle();
            if (float.IsInfinity(value))
            {
                throw new JsonException("JSON number is outside the range of a finite float.");
            }

            return value;
        }

        internal static void Write(
            Utf8JsonWriter writer,
            JsonEncodedText property,
            float value,
            JsonSerializerOptions options
        )
        {
            if (float.IsInfinity(value) && AllowsNamedLiterals(options))
            {
                writer.WriteString(property, value < 0f ? NegativeLiteral : PositiveLiteral);
                return;
            }

            writer.WriteNumber(property, value);
        }

        private static bool AllowsNamedLiterals(JsonSerializerOptions options)
        {
            return options != null
                && (options.NumberHandling & JsonNumberHandling.AllowNamedFloatingPointLiterals)
                    != 0;
        }
    }
}
