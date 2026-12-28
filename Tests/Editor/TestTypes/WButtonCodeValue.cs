// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Editor.TestTypes
{
    using System;
    using System.Globalization;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    // Its JSON is a string that holds digits, so without the quotes it would be a number.
    [JsonConverter(typeof(Converter))]
    public readonly struct WButtonCodeValue : IEquatable<WButtonCodeValue>
    {
        public readonly int number;

        public WButtonCodeValue(int number)
        {
            this.number = number;
        }

        public bool Equals(WButtonCodeValue other)
        {
            return number == other.number;
        }

        public override bool Equals(object obj)
        {
            return obj is WButtonCodeValue other && Equals(other);
        }

        public override int GetHashCode()
        {
            return number;
        }

        private sealed class Converter : JsonConverter<WButtonCodeValue>
        {
            public override WButtonCodeValue Read(
                ref Utf8JsonReader reader,
                Type typeToConvert,
                JsonSerializerOptions options
            )
            {
                return new WButtonCodeValue(
                    int.Parse(reader.GetString(), CultureInfo.InvariantCulture)
                );
            }

            public override void Write(
                Utf8JsonWriter writer,
                WButtonCodeValue value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStringValue(value.number.ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
