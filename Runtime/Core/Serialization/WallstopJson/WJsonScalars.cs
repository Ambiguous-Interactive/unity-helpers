// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Text.Json;
    using System.Text.Json.Serialization;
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
        private static T ReadText<T>(
            ref Utf8JsonReader reader,
            JsonSerializerOptions options,
            JsonConverter<T> converter
        )
        {
            return reader.TokenType == JsonTokenType.String
                ? JsonSerializer.Deserialize(
                    ref reader,
                    Number<T>.Info(options.NumberHandling, converter)
                )
                : throw WJsonCodecs.Declined();
        }

        /* Quoted numbers and non-finite floats use the same built-in number handling as
           System.Text.Json. Supply the closed metadata explicitly for reflection-free players. */
        private abstract class Number<T> : WJsonCodec<T>
        {
            // The options gate allows only two flags, so at most four entries per numeric type.
            private static readonly ConcurrentDictionary<
                JsonNumberHandling,
                JsonTypeInfo<T>
            > Profiles = new();

            internal static JsonTypeInfo<T> Info(
                JsonNumberHandling handling,
                JsonConverter<T> converter
            )
            {
                if (Profiles.TryGetValue(handling, out JsonTypeInfo<T> known))
                {
                    return known;
                }

                JsonSerializerOptions options = new()
                {
                    // Only a scalar is written here. The calling codec and writer own the graph depth.
                    MaxDepth = int.MaxValue,
                    NumberHandling = handling,
                    TypeInfoResolver = JsonTypeInfoResolver.Combine(),
                };
                return Profiles.GetOrAdd(
                    handling,
                    JsonMetadataServices.CreateValueInfo<T>(options, converter)
                );
            }

            internal sealed override bool ChecksElementDepth(JsonSerializerOptions options)
            {
                return options.NumberHandling != JsonNumberHandling.Strict;
            }
        }

        private sealed class BooleanCodec : WJsonCodec<bool>
        {
            public override bool Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.GetBoolean();
            }

            internal override void WriteValue(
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

            internal override void WriteValue(
                Utf8JsonWriter writer,
                string value,
                JsonSerializerOptions options
            )
            {
                writer.WriteStringValue(value);
            }
        }

        private sealed class ByteCodec : Number<byte>
        {
            public override byte Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetByte()
                    : ReadText(ref reader, options, JsonMetadataServices.ByteConverter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                byte value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class SByteCodec : Number<sbyte>
        {
            public override sbyte Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetSByte()
                    : ReadText(ref reader, options, JsonMetadataServices.SByteConverter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                sbyte value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int16Codec : Number<short>
        {
            public override short Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt16()
                    : ReadText(ref reader, options, JsonMetadataServices.Int16Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                short value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt16Codec : Number<ushort>
        {
            public override ushort Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt16()
                    : ReadText(ref reader, options, JsonMetadataServices.UInt16Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                ushort value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int32Codec : Number<int>
        {
            public override int Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt32()
                    : ReadText(ref reader, options, JsonMetadataServices.Int32Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                int value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt32Codec : Number<uint>
        {
            public override uint Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt32()
                    : ReadText(ref reader, options, JsonMetadataServices.UInt32Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                uint value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class Int64Codec : Number<long>
        {
            public override long Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetInt64()
                    : ReadText(ref reader, options, JsonMetadataServices.Int64Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                long value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class UInt64Codec : Number<ulong>
        {
            public override ulong Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetUInt64()
                    : ReadText(ref reader, options, JsonMetadataServices.UInt64Converter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                ulong value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class DecimalCodec : Number<decimal>
        {
            public override decimal Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetDecimal()
                    : ReadText(ref reader, options, JsonMetadataServices.DecimalConverter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                decimal value,
                JsonSerializerOptions options
            )
            {
                writer.WriteNumberValue(value);
            }
        }

        private sealed class SingleCodec : Number<float>
        {
            public override float Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetSingle()
                    : ReadText(ref reader, options, JsonMetadataServices.SingleConverter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                float value,
                JsonSerializerOptions options
            )
            {
                if (float.IsNaN(value) || float.IsInfinity(value))
                {
                    JsonSerializer.Serialize(
                        writer,
                        value,
                        Number<float>.Info(
                            options.NumberHandling,
                            JsonMetadataServices.SingleConverter
                        )
                    );
                    return;
                }

                writer.WriteNumberValue(value);
            }
        }

        private sealed class DoubleCodec : Number<double>
        {
            public override double Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
            {
                return reader.TokenType == JsonTokenType.Number
                    ? reader.GetDouble()
                    : ReadText(ref reader, options, JsonMetadataServices.DoubleConverter);
            }

            internal override void WriteValue(
                Utf8JsonWriter writer,
                double value,
                JsonSerializerOptions options
            )
            {
                if (double.IsNaN(value) || double.IsInfinity(value))
                {
                    JsonSerializer.Serialize(
                        writer,
                        value,
                        Number<double>.Info(
                            options.NumberHandling,
                            JsonMetadataServices.DoubleConverter
                        )
                    );
                    return;
                }

                writer.WriteNumberValue(value);
            }
        }
    }
}
