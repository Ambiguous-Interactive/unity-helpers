// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Reflection;
    using System.Text;

    /// <summary>
    /// Fills object graphs with edge values and describes them down to the last bit.
    /// </summary>
    internal static class JsonGraph
    {
        private const BindingFlags Instance =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static readonly string[] Texts =
        {
            null,
            "",
            "plain",
            "quote \" slash \\ / <tag> & ' + `",
            "tab\t nul\0 newline\n",
            "é ü 漢字 😀",
            "\uD800 lone",
            "\u2028\u2029\uFFFD",
            "NaN",
            "12",
        };

        private static readonly double[] Doubles =
        {
            0,
            -0.0,
            1,
            -1.5,
            0.1,
            1e300,
            -1e-300,
            double.MaxValue,
            double.Epsilon,
            double.NaN,
            double.PositiveInfinity,
            double.NegativeInfinity,
            1234567.875,
        };

        private static readonly long[] Longs =
        {
            0,
            1,
            -1,
            127,
            128,
            255,
            -129,
            32767,
            65535,
            int.MaxValue,
            int.MinValue,
            uint.MaxValue,
            long.MaxValue,
            long.MinValue,
        };

        /// <summary>Creates a value of <paramref name="type"/> and sets each of its fields.</summary>
        internal static object Create(Type type, Random random)
        {
            Type nullable = Nullable.GetUnderlyingType(type);
            if (nullable != null)
            {
                return random.Next(3) == 0 ? null : Create(nullable, random);
            }

            if (type.IsEnum)
            {
                Array values = Enum.GetValues(type);
                return values.Length == 0 || random.Next(4) == 0
                    ? Enum.ToObject(type, unchecked((ulong)Longs[random.Next(Longs.Length)]))
                    : values.GetValue(random.Next(values.Length));
            }

            long number = Longs[random.Next(Longs.Length)];
            switch (Type.GetTypeCode(type))
            {
                case TypeCode.Boolean:
                    return random.Next(2) == 0;
                case TypeCode.Byte:
                    return unchecked((byte)number);
                case TypeCode.SByte:
                    return unchecked((sbyte)number);
                case TypeCode.Int16:
                    return unchecked((short)number);
                case TypeCode.UInt16:
                    return unchecked((ushort)number);
                case TypeCode.Int32:
                    return unchecked((int)number);
                case TypeCode.UInt32:
                    return unchecked((uint)number);
                case TypeCode.Int64:
                    return number;
                case TypeCode.UInt64:
                    return unchecked((ulong)number);
                case TypeCode.Char:
                    return unchecked((char)number);
                case TypeCode.Single:
                    return (float)Doubles[random.Next(Doubles.Length)];
                case TypeCode.Double:
                    return Doubles[random.Next(Doubles.Length)];
                case TypeCode.Decimal:
                    return random.Next(2) == 0 ? number / 1000m : new decimal(number);
                case TypeCode.String:
                    return Texts[random.Next(Texts.Length)];
                case TypeCode.DateTime:
                    return new DateTime(
                        (long)(random.NextDouble() * DateTime.MaxValue.Ticks),
                        (DateTimeKind)random.Next(3)
                    );
            }

            if (type == typeof(Guid))
            {
                byte[] bytes = new byte[16];
                random.NextBytes(bytes);
                return new Guid(bytes);
            }

            if (type == typeof(TimeSpan))
            {
                return new TimeSpan(number);
            }

            if (type == typeof(DateTimeOffset))
            {
                return new DateTimeOffset(
                    new DateTime((long)(random.NextDouble() * 3e18) + 1000000000000L),
                    TimeSpan.FromMinutes(random.Next(-800, 800))
                );
            }

            if (type.IsArray)
            {
                if (random.Next(4) == 0)
                {
                    return null;
                }

                Array array = Array.CreateInstance(type.GetElementType(), random.Next(4));
                for (int index = 0; index < array.Length; ++index)
                {
                    array.SetValue(Create(type.GetElementType(), random), index);
                }

                return array;
            }

            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
            {
                if (random.Next(4) == 0)
                {
                    return null;
                }

                IList list = (IList)Activator.CreateInstance(type);
                int count = random.Next(4);
                for (int index = 0; index < count; ++index)
                {
                    list.Add(Create(type.GetGenericArguments()[0], random));
                }

                return list;
            }

            if (type == typeof(object) || (!type.IsValueType && random.Next(6) == 0))
            {
                return null;
            }

            return Fill(Activator.CreateInstance(type), random);
        }

        /// <summary>Sets each instance field of <paramref name="value"/>.</summary>
        internal static object Fill(object value, Random random)
        {
            foreach (FieldInfo field in value.GetType().GetFields(Instance))
            {
                field.SetValue(value, Create(field.FieldType, random));
            }

            return value;
        }

        /// <summary>Describes a graph so that equal text means equal state.</summary>
        internal static string Describe(object value)
        {
            StringBuilder builder = new StringBuilder();
            Describe(value, builder);
            return builder.ToString();
        }

        private static void Describe(object value, StringBuilder builder)
        {
            switch (value)
            {
                case null:
                    builder.Append("null");
                    return;
                case string text:
                    builder.Append('"').Append(text).Append('"');
                    return;
                case float number:
                    builder
                        .Append("f")
                        .Append(BitConverter.ToInt32(BitConverter.GetBytes(number), 0));
                    return;
                case double number:
                    builder.Append("d").Append(BitConverter.DoubleToInt64Bits(number));
                    return;
                case decimal number:
                    builder.Append("m").Append(string.Join(",", decimal.GetBits(number)));
                    return;
                case DateTime time:
                    builder.Append("t").Append(time.Ticks).Append(time.Kind);
                    return;
                case DateTimeOffset time:
                    builder.Append("o").Append(time.Ticks).Append('+').Append(time.Offset.Ticks);
                    return;
                case IEnumerable elements:
                    builder.Append(value.GetType().Name).Append('[');
                    foreach (object element in elements)
                    {
                        Describe(element, builder);
                        builder.Append(',');
                    }

                    builder.Append(']');
                    return;
            }

            Type type = value.GetType();
            if (type.IsPrimitive || type.IsEnum || type == typeof(Guid) || type == typeof(TimeSpan))
            {
                builder.Append(
                    type.IsEnum
                        ? Convert
                            .ToDecimal(value, CultureInfo.InvariantCulture)
                            .ToString(CultureInfo.InvariantCulture)
                        : Convert.ToString(value, CultureInfo.InvariantCulture)
                );
                return;
            }

            builder.Append(type.Name).Append('{');
            foreach (FieldInfo field in type.GetFields(Instance))
            {
                builder.Append(field.Name).Append('=');
                Describe(field.GetValue(value), builder);
                builder.Append(';');
            }

            builder.Append('}');
        }
    }
}
