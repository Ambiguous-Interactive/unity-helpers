// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization.Metadata;

    /// <summary>
    /// The codecs of the built-in value types.
    /// </summary>
    internal static class WJsonScalars
    {
        private static readonly Dictionary<Type, WJsonCodec> Codecs = new()
        {
            { typeof(bool), new BooleanCodec() },
            { typeof(byte), new ByteCodec() },
            { typeof(sbyte), new SByteCodec() },
            { typeof(short), new Int16Codec() },
            { typeof(ushort), new UInt16Codec() },
            { typeof(int), new Int32Codec() },
            { typeof(uint), new UInt32Codec() },
            { typeof(long), new Int64Codec() },
            { typeof(ulong), new UInt64Codec() },
            { typeof(decimal), new DecimalCodec() },
            { typeof(float), new SingleCodec() },
            { typeof(double), new DoubleCodec() },
            { typeof(string), new StringCodec() },
            { typeof(char), new WJsonConverterCodec<char>(JsonMetadataServices.CharConverter) },
            {
                typeof(byte[]),
                new WJsonConverterCodec<byte[]>(JsonMetadataServices.ByteArrayConverter)
            },
            { typeof(Guid), new WJsonConverterCodec<Guid>(JsonMetadataServices.GuidConverter) },
            {
                typeof(DateTime),
                new WJsonConverterCodec<DateTime>(JsonMetadataServices.DateTimeConverter)
            },
            {
                typeof(DateTimeOffset),
                new WJsonConverterCodec<DateTimeOffset>(
                    JsonMetadataServices.DateTimeOffsetConverter
                )
            },
            {
                typeof(TimeSpan),
                new WJsonConverterCodec<TimeSpan>(JsonMetadataServices.TimeSpanConverter)
            },
        };

        internal static WJsonCodec<T> Get<T>()
        {
            return
                Codecs.TryGetValue(typeof(T), out WJsonCodec codec) && codec is WJsonCodec<T> typed
                ? typed
                : throw WJsonCodecs.Declined();
        }

        /// <summary>
        /// Reads a number that is not a number token, such as <c>"12"</c> or <c>"NaN"</c>.
        /// </summary>
        private static T ReadText<T>(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            return reader.TokenType == JsonTokenType.String
                ? JsonSerializer.Deserialize<T>(ref reader, options)
                : throw WJsonCodecs.Declined();
        }

        private sealed class BooleanCodec : WJsonCodec<bool>
        {
            public override bool Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.GetBoolean();
            }

            public override void Write(
                Utf8JsonWriter writer,
                bool value,
                JsonSerializerOptions options
            )
            {
                writer.WriteBooleanValue(value);
            }
        }

        private sealed class StringCodec : WJsonCodec<string>
        {
            public override string Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.GetString();
            }

            public override void Write(
                Utf8JsonWriter writer,
                string value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStringValue(value);
            }
        }

        private sealed class ByteCodec : WJsonCodec<byte>
        {
            public override byte Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetByte()
                    : ReadText<byte>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                byte value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class SByteCodec : WJsonCodec<sbyte>
        {
            public override sbyte Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetSByte()
                    : ReadText<sbyte>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                sbyte value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int16Codec : WJsonCodec<short>
        {
            public override short Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt16()
                    : ReadText<short>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                short value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt16Codec : WJsonCodec<ushort>
        {
            public override ushort Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt16()
                    : ReadText<ushort>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                ushort value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int32Codec : WJsonCodec<int>
        {
            public override int Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt32()
                    : ReadText<int>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                int value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt32Codec : WJsonCodec<uint>
        {
            public override uint Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt32()
                    : ReadText<uint>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                uint value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int64Codec : WJsonCodec<long>
        {
            public override long Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt64()
                    : ReadText<long>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                long value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt64Codec : WJsonCodec<ulong>
        {
            public override ulong Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt64()
                    : ReadText<ulong>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                ulong value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class DecimalCodec : WJsonCodec<decimal>
        {
            public override decimal Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetDecimal()
                    : ReadText<decimal>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                decimal value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class SingleCodec : WJsonCodec<float>
        {
            public override float Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetSingle()
                    : ReadText<float>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                float value,
                JsonSerializerOptions options
            )
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    JsonSerializer.Serialize(writer, value, options);
                    return;
                }

                writer.WriteNumberValue(value);
            }
        }

        private sealed class DoubleCodec : WJsonCodec<double>
        {
            public override double Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetDouble()
                    : ReadText<double>(ref reader, options);
            }

            public override void Write(
                Utf8JsonWriter writer,
                double value,
                JsonSerializerOptions options
            )
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    JsonSerializer.Serialize(writer, value, options);
                    return;
                }

                writer.WriteNumberValue(value);
            }
        }
    }
}
