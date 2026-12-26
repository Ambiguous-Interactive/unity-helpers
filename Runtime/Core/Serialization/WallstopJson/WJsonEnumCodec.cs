// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Buffers;
    using System.Text;
    using System.Text.Json;
    using System.Text.Json.Serialization;

    /// <summary>
    /// Serves the declared names of an enum from a table, and leaves every other value to the
    /// System.Text.Json converter that filled the table.
    /// </summary>
    internal sealed class WJsonEnumCodec<T> : WJsonCodec<T>
        where T : struct, Enum
    {
        // Past this many names the converter's own dictionary is faster than a scan.
        private const int MaxScannedNames = 64;

        private readonly WJsonConverterCodec<T> _converter;
        private readonly Func<T, int> _indexOf;
        private readonly T[] _values;
        private readonly byte[][] _utf8Names;
        private readonly JsonEncodedText[] _encodedNames;

        internal WJsonEnumCodec(
            JsonConverter<T> converter,
            T[] values,
            Func<T, int> indexOf,
            JsonSerializerOptions options
        )
        {
            _converter = new WJsonConverterCodec<T>(converter);
            _indexOf = indexOf;
            _values = values;
            int count = values.Length;
            _utf8Names = new byte[count][];
            _encodedNames = new JsonEncodedText[count];
            for (int index = 0; index < count; ++index)
            {
                LearnName(converter, index, options);
            }
        }

        /// <inheritdoc />
        public override T Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && !reader.ValueIsEscaped)
            {
                ReadOnlySpan<byte> raw = reader.ValueSpan;
                int count = Math.Min(_utf8Names.Length, MaxScannedNames);
                for (int index = 0; index < count; ++index)
                {
                    byte[] name = _utf8Names[index];
                    if (name != null && raw.SequenceEqual(name))
                    {
                        return _values[index];
                    }
                }
            }

            return _converter.Read(ref reader, options);
        }

        /// <inheritdoc />
        internal override void WriteValue(
            Utf8JsonWriter writer,
            T value,
            JsonSerializerOptions options
        )
        {
            int index = _indexOf(value);
            if (0 <= index && _utf8Names[index] != null)
            {
                writer.WriteStringValue(_encodedNames[index]);
                return;
            }

            _converter.WriteValue(writer, value, options);
        }

        /// <summary>
        /// Asks the converter for the name of one value, and keeps it only when the converter reads
        /// that name back as the same value and the escaped form matches byte for byte.
        /// </summary>
        private void LearnName(JsonConverter<T> converter, int index, JsonSerializerOptions options)
        {
            ArrayBufferWriter<byte> buffer = new();
            using (Utf8JsonWriter writer = new(buffer))
            {
                converter.Write(writer, _values[index], options);
                writer.Flush();
            }

            Utf8JsonReader reader = new(buffer.WrittenSpan);
            if (!reader.Read() || reader.TokenType != JsonTokenType.String)
            {
                return;
            }

            string name = reader.GetString();
            JsonEncodedText encodedName = JsonEncodedText.Encode(name, options.Encoder);
            if (!reader.ValueSpan.SequenceEqual(encodedName.EncodedUtf8Bytes))
            {
                return;
            }

            T decoded = converter.Read(ref reader, typeof(T), options);
            if (_indexOf(decoded) == index)
            {
                _utf8Names[index] = Encoding.UTF8.GetBytes(name);
                _encodedNames[index] = encodedName;
            }
        }
    }
}
