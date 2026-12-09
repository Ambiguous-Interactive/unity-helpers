// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto
{
    using System;
    using System.Runtime.InteropServices;
    using System.Threading;

    /// <summary>
    /// Resolves the <see cref="IWProtoScalarFormatter{T}"/> for a non-message type.
    /// </summary>
    /// <remarks>
    /// A second registry beside <see cref="WProtoFormatterProvider"/> rather than an entry in it,
    /// because the two answer different questions: that one says "how is this message's payload
    /// encoded", this one says "what wire type does this value carry and how is it written raw".
    /// A type has at most one of the two.
    /// </remarks>
    public static class WProtoScalarFormatterProvider
    {
        /// <summary>
        /// Registers <paramref name="formatter"/> for <typeparamref name="T"/>.
        /// </summary>
        /// <typeparam name="T">The value type.</typeparam>
        /// <param name="formatter">The formatter, or <c>null</c> to clear the registration.</param>
        /// <remarks>
        /// Last registration wins. Registration is not thread-safe against concurrent resolution
        /// and is meant to run once during startup, before anything serializes.
        /// </remarks>
        public static void Register<T>(IWProtoScalarFormatter<T> formatter)
        {
            Cache<T>.Formatter = formatter;
            WProtoGeneric<T>.Reset();
        }

        /// <summary>
        /// Gets the scalar formatter for <typeparamref name="T"/> without throwing.
        /// </summary>
        /// <typeparam name="T">The value type.</typeparam>
        /// <param name="formatter">Receives the formatter, or <c>null</c>.</param>
        /// <returns><c>true</c> when one is registered.</returns>
        public static bool TryGet<T>(out IWProtoScalarFormatter<T> formatter)
        {
            formatter = Cache<T>.Formatter;
            return formatter != null;
        }

        private static class Cache<T>
        {
            internal static IWProtoScalarFormatter<T> Formatter;
        }
    }

    /// <summary>
    /// The scalar formatters this package ships, one per shape the wire core already understands.
    /// </summary>
    public static class WProtoScalarFormatters
    {
        private static readonly object RegistrationGate = new object();

        private static bool _registered;

        /// <summary>
        /// Registers every built-in scalar formatter. Idempotent.
        /// </summary>
        /// <remarks>
        /// Called from <c>WProtoBootstrap</c> inside Unity. Outside a Unity runtime -- a plain
        /// <c>dotnet test</c> harness, say -- call it directly.
        /// </remarks>
        public static void RegisterAll()
        {
            if (Volatile.Read(ref _registered))
            {
                return;
            }

            // Publish all scalar registrations atomically so no thread observes a partially registered provider.
            lock (RegistrationGate)
            {
                if (_registered)
                {
                    return;
                }

                Install(WProtoProviderRegistrar.Instance);

                // Publish only after every registration is visible.
                Volatile.Write(ref _registered, true);
            }
        }

        /// <summary>Creates the scalar formatter for a concrete enum closure.</summary>
        /// <typeparam name="T">The enum type named by generated code.</typeparam>
        /// <param name="size">The size of the enum's underlying integer, in bytes.</param>
        /// <param name="signed">Whether the underlying integer is signed.</param>
        /// <returns>An AOT-compatible enum formatter.</returns>
        /// <remarks>
        /// Generated registrars call this with constants obtained from Roslyn. Keeping the numeric
        /// shape in generated source lets generic contracts encode enum arguments without boxing
        /// or a reflective formatter factory under IL2CPP. Registration validates that the type
        /// is an enum and that both constants match its underlying integer. Bounded value copies
        /// preserve native integer layout without unchecked memory-access helpers.
        /// </remarks>
        /// <exception cref="ArgumentException">The type is not an enum or its declared shape is incorrect.</exception>
        /// <exception cref="ArgumentOutOfRangeException">The size is not 1, 2, 4, or 8 bytes.</exception>
        public static IWProtoScalarFormatter<T> Enum<T>(int size, bool signed)
            where T : struct
        {
            if (size != 1 && size != 2 && size != 4 && size != 8)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(size),
                    size,
                    "Expected 1, 2, 4, or 8."
                );
            }

            Type enumType = typeof(T);
            if (!enumType.IsEnum)
            {
                throw new ArgumentException($"{enumType.FullName} is not an enum.");
            }

            TypeCode underlying = Type.GetTypeCode(enumType);
            int actualSize = underlying switch
            {
                TypeCode.SByte or TypeCode.Byte => 1,
                TypeCode.Int16 or TypeCode.UInt16 => 2,
                TypeCode.Int32 or TypeCode.UInt32 => 4,
                TypeCode.Int64 or TypeCode.UInt64 => 8,
                _ => 0,
            };
            if (actualSize != size)
            {
                throw new ArgumentException(
                    $"The declared enum size {size} does not match {enumType.FullName}.",
                    nameof(size)
                );
            }

            bool actualSigned =
                underlying is TypeCode.SByte or TypeCode.Int16 or TypeCode.Int32 or TypeCode.Int64;
            if (actualSigned != signed)
            {
                throw new ArgumentException(
                    $"The declared enum signedness does not match {enumType.FullName}.",
                    nameof(signed)
                );
            }

            return new EnumFormatter<T>(size, signed);
        }

        /// <summary>Hands every built-in scalar formatter to <paramref name="registrar"/>.</summary>
        /// <param name="registrar">Receives each registration in installation order.</param>
        internal static void Install(IWProtoBuiltInRegistrar registrar)
        {
            registrar.RegisterScalar(new Int32Formatter());
            registrar.RegisterScalar(new Int64Formatter());
            registrar.RegisterScalar(new UInt32Formatter());
            registrar.RegisterScalar(new UInt64Formatter());
            registrar.RegisterScalar(new Int16Formatter());
            registrar.RegisterScalar(new UInt16Formatter());
            registrar.RegisterScalar(new CharFormatter());
            registrar.RegisterScalar(new SByteFormatter());
            registrar.RegisterScalar(new ByteFormatter());
            registrar.RegisterScalar(new BooleanFormatter());
            registrar.RegisterScalar(new SingleFormatter());
            registrar.RegisterScalar(new DoubleFormatter());
            registrar.RegisterScalar(new StringFormatter());
            registrar.RegisterScalar(new BytesFormatter());
        }

        private sealed class Int32Formatter : IWProtoScalarFormatter<int>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in int value)
            {
                return value == 0;
            }

            public int MeasureValue(in int value)
            {
                return WProtoSizes.Int32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in int value)
            {
                return writer.TryWriteInt32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out int value)
            {
                return reader.TryReadInt32(out value);
            }
        }

        private sealed class EnumFormatter<T> : IWProtoScalarFormatter<T>
            where T : struct
        {
            public int WireType => WProtoWireType.Varint;

            private readonly int _size;
            private readonly bool _signed;

            internal EnumFormatter(int size, bool signed)
            {
                _size = size;
                _signed = signed;
            }

            public bool IsDefault(in T value)
            {
                return Numeric(value) == 0;
            }

            public int MeasureValue(in T value)
            {
                return _size == 8
                    ? WProtoSizes.Int64Size(Numeric(value))
                    : WProtoSizes.Int32Size(unchecked((int)Numeric(value)));
            }

            public bool WriteValue(ref WProtoWriter writer, in T value)
            {
                return _size == 8
                    ? writer.TryWriteInt64(Numeric(value))
                    : writer.TryWriteInt32(unchecked((int)Numeric(value)));
            }

            public bool TryReadValue(ref WProtoReader reader, out T value)
            {
                long numeric;
                if (_size == 8)
                {
                    if (!reader.TryReadInt64(out numeric))
                    {
                        value = default;
                        return false;
                    }
                }
                else
                {
                    if (!reader.TryReadInt32(out int narrow))
                    {
                        value = default;
                        return false;
                    }

                    numeric = narrow;
                }

                value = FromNumeric(numeric);
                return true;
            }

            private long Numeric(in T value)
            {
                T copy = value;
                ReadOnlySpan<T> buffer = MemoryMarshal.CreateReadOnlySpan(ref copy, 1);
                switch (_size)
                {
                    case 1:
                        return _signed
                            ? MemoryMarshal.Cast<T, sbyte>(buffer)[0]
                            : MemoryMarshal.Cast<T, byte>(buffer)[0];
                    case 2:
                        return _signed
                            ? MemoryMarshal.Cast<T, short>(buffer)[0]
                            : MemoryMarshal.Cast<T, ushort>(buffer)[0];
                    case 4:
                        return _signed
                            ? MemoryMarshal.Cast<T, int>(buffer)[0]
                            : unchecked((int)MemoryMarshal.Cast<T, uint>(buffer)[0]);
                    default:
                        return MemoryMarshal.Cast<T, long>(buffer)[0];
                }
            }

            private T FromNumeric(long numeric)
            {
                switch (_size)
                {
                    case 1:
                        byte narrowedByte = unchecked((byte)numeric);
                        return MemoryMarshal.Cast<byte, T>(
                            MemoryMarshal.CreateReadOnlySpan(ref narrowedByte, 1)
                        )[0];
                    case 2:
                        ushort narrowedUshort = unchecked((ushort)numeric);
                        return MemoryMarshal.Cast<ushort, T>(
                            MemoryMarshal.CreateReadOnlySpan(ref narrowedUshort, 1)
                        )[0];
                    case 4:
                        uint narrowedUint = unchecked((uint)numeric);
                        return MemoryMarshal.Cast<uint, T>(
                            MemoryMarshal.CreateReadOnlySpan(ref narrowedUint, 1)
                        )[0];
                    default:
                        ulong narrowedUlong = unchecked((ulong)numeric);
                        return MemoryMarshal.Cast<ulong, T>(
                            MemoryMarshal.CreateReadOnlySpan(ref narrowedUlong, 1)
                        )[0];
                }
            }
        }

        private sealed class Int64Formatter : IWProtoScalarFormatter<long>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in long value)
            {
                return value == 0;
            }

            public int MeasureValue(in long value)
            {
                return WProtoSizes.Int64Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in long value)
            {
                return writer.TryWriteInt64(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out long value)
            {
                return reader.TryReadInt64(out value);
            }
        }

        private sealed class UInt32Formatter : IWProtoScalarFormatter<uint>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in uint value)
            {
                return value == 0;
            }

            public int MeasureValue(in uint value)
            {
                return WProtoSizes.Varint32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in uint value)
            {
                return writer.TryWriteVarint32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out uint value)
            {
                return reader.TryReadVarint32(out value);
            }
        }

        private sealed class UInt64Formatter : IWProtoScalarFormatter<ulong>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in ulong value)
            {
                return value == 0;
            }

            public int MeasureValue(in ulong value)
            {
                return WProtoSizes.Varint64Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in ulong value)
            {
                return writer.TryWriteVarint64(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out ulong value)
            {
                return reader.TryReadVarint64(out value);
            }
        }

        /// <remarks>
        /// A code unit rides the same plain varint the unsigned 32-bit shape uses, and a member at
        /// its default is omitted exactly like zero -- which is why this lives beside the integer
        /// scalars rather than with the wrapped base-class-library messages. It opts out of packing
        /// through <see cref="IWProtoNeverPacked"/> because the oracle writes every repeated char
        /// under its own field key.
        /// </remarks>
        private sealed class CharFormatter : IWProtoScalarFormatter<char>, IWProtoNeverPacked
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in char value)
            {
                return value == '\0';
            }

            public int MeasureValue(in char value)
            {
                return WProtoSizes.Varint32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in char value)
            {
                return writer.TryWriteVarint32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out char value)
            {
                return reader.TryReadChar(out value);
            }
        }

        private sealed class Int16Formatter : IWProtoScalarFormatter<short>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in short value)
            {
                return value == 0;
            }

            public int MeasureValue(in short value)
            {
                return WProtoSizes.Int32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in short value)
            {
                return writer.TryWriteInt32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out short value)
            {
                return reader.TryReadInt16(out value);
            }
        }

        private sealed class UInt16Formatter : IWProtoScalarFormatter<ushort>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in ushort value)
            {
                return value == 0;
            }

            public int MeasureValue(in ushort value)
            {
                return WProtoSizes.Varint32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in ushort value)
            {
                return writer.TryWriteVarint32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out ushort value)
            {
                return reader.TryReadUInt16(out value);
            }
        }

        private sealed class SByteFormatter : IWProtoScalarFormatter<sbyte>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in sbyte value)
            {
                return value == 0;
            }

            public int MeasureValue(in sbyte value)
            {
                return WProtoSizes.Int32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in sbyte value)
            {
                return writer.TryWriteInt32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out sbyte value)
            {
                return reader.TryReadSByte(out value);
            }
        }

        private sealed class ByteFormatter : IWProtoScalarFormatter<byte>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in byte value)
            {
                return value == 0;
            }

            public int MeasureValue(in byte value)
            {
                return WProtoSizes.Varint32Size(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in byte value)
            {
                return writer.TryWriteVarint32(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out byte value)
            {
                return reader.TryReadByte(out value);
            }
        }

        private sealed class BooleanFormatter : IWProtoScalarFormatter<bool>
        {
            public int WireType => WProtoWireType.Varint;

            public bool IsDefault(in bool value)
            {
                return !value;
            }

            public int MeasureValue(in bool value)
            {
                return 1;
            }

            public bool WriteValue(ref WProtoWriter writer, in bool value)
            {
                return writer.TryWriteBool(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out bool value)
            {
                return reader.TryReadBool(out value);
            }
        }

        private sealed class SingleFormatter : IWProtoScalarFormatter<float>
        {
            public int WireType => WProtoWireType.Fixed32;

            public bool IsDefault(in float value)
            {
                return value == 0f;
            }

            public int MeasureValue(in float value)
            {
                return 4;
            }

            public bool WriteValue(ref WProtoWriter writer, in float value)
            {
                return writer.TryWriteSingle(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out float value)
            {
                return reader.TryReadSingle(out value);
            }
        }

        private sealed class DoubleFormatter : IWProtoScalarFormatter<double>
        {
            public int WireType => WProtoWireType.Fixed64;

            public bool IsDefault(in double value)
            {
                return value == 0d;
            }

            public int MeasureValue(in double value)
            {
                return 8;
            }

            public bool WriteValue(ref WProtoWriter writer, in double value)
            {
                return writer.TryWriteDouble(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out double value)
            {
                return reader.TryReadDouble(out value);
            }
        }

        private sealed class StringFormatter : IWProtoScalarFormatter<string>
        {
            public int WireType => WProtoWireType.LengthDelimited;

            // Empty strings need a tag and zero length; only null is absent.
            public bool IsDefault(in string value)
            {
                return value == null;
            }

            public int MeasureValue(in string value)
            {
                return WProtoSizes.StringSize(value);
            }

            public bool WriteValue(ref WProtoWriter writer, in string value)
            {
                return writer.TryWriteString(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out string value)
            {
                return reader.TryReadString(out value);
            }
        }

        private sealed class BytesFormatter : IWProtoScalarFormatter<byte[]>
        {
            public int WireType => WProtoWireType.LengthDelimited;

            public bool IsDefault(in byte[] value)
            {
                return value == null;
            }

            public int MeasureValue(in byte[] value)
            {
                return WProtoSizes.LengthDelimitedSize(value.Length);
            }

            public bool WriteValue(ref WProtoWriter writer, in byte[] value)
            {
                return writer.TryWriteBytes(value);
            }

            public bool TryReadValue(ref WProtoReader reader, out byte[] value)
            {
                return reader.TryReadByteArray(out value);
            }
        }
    }
}
