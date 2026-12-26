// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Linq;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// Rewrites JSON into forms that a reader has to accept, ignore or reject.
    /// </summary>
    internal static class JsonPayloadNoise
    {
        private static readonly string[] Strays =
        {
            "null",
            "true",
            "false",
            "0",
            "-0",
            "1.0",
            "12",
            "\"12\"",
            "\" 12\"",
            "\"NaN\"",
            "\"-Infinity\"",
            "NaN",
            "1e400",
            "1E2",
            "99999999999999999999999999999999",
            "01",
            "\"\"",
            "\"abc\"",
            "\"Calm\"",
            "\"calm\"",
            "\"Read, Write\"",
            "\"\\u0043alm\"",
            "\"\\uD800\"",
            "\"\\x\"",
            "[]",
            "[null]",
            "[1,2]",
            "[[1],[2]]",
            "{}",
            "{\"x\":1}",
            "[[[[[[[[1]]]]]]]]",
            "{\"a\":{\"a\":{\"a\":{\"a\":{\"a\":{}}}}}}",
        };

        private static readonly string[] StrayNames =
        {
            "zz",
            "$id",
            "$ref",
            "$type",
            "$values",
            "",
            "\\u007A",
            "\\uD800",
            "\\q",
            "é",
            "level",
            "name",
        };

        /// <summary>Writes <paramref name="element"/> again, with changes on about one value in <paramref name="rarity"/>.</summary>
        internal static string Rewrite(JsonElement element, Random random, int rarity)
        {
            StringBuilder builder = new StringBuilder();
            Write(element, builder, random, rarity);
            if (random.Next(rarity * 8) == 0)
            {
                builder.Append(random.Next(2) == 0 ? "{}" : " // end\n");
            }

            return builder.ToString();
        }

        /// <summary>Damages the bytes themselves.</summary>
        internal static byte[] Corrupt(byte[] payload, Random random)
        {
            List<byte> bytes = payload.ToList();
            int edits = 1 + random.Next(3);
            for (int edit = 0; edit < edits && 0 < bytes.Count; ++edit)
            {
                int at = random.Next(bytes.Count);
                switch (random.Next(5))
                {
                    case 0:
                        bytes.RemoveRange(at, bytes.Count - at);
                        break;
                    case 1:
                        bytes[at] = (byte)random.Next(256);
                        break;
                    case 2:
                        bytes.RemoveAt(at);
                        break;
                    case 3:
                        bytes.Insert(at, (byte)"{}[]\",:\\0-n \u007f"[random.Next(13)]);
                        break;
                    default:
                        int length = Math.Min(random.Next(12), bytes.Count - at);
                        bytes.InsertRange(random.Next(bytes.Count), bytes.GetRange(at, length));
                        break;
                }
            }

            return bytes.ToArray();
        }

        private static void Write(
            JsonElement element,
            StringBuilder builder,
            Random random,
            int rarity
        )
        {
            Space(builder, random, rarity);
            if (random.Next(rarity * 2) == 0)
            {
                builder.Append(Strays[random.Next(Strays.Length)]);
                return;
            }

            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    WriteObject(element, builder, random, rarity);
                    break;
                case JsonValueKind.Array:
                    List<JsonElement> elements = new List<JsonElement>();
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        elements.Add(item);
                    }

                    builder.Append('[');
                    for (int index = 0; index < elements.Count; ++index)
                    {
                        builder.Append(index == 0 ? string.Empty : ",");
                        Write(elements[index], builder, random, rarity);
                    }

                    Trail(builder, random, rarity, elements.Count);
                    builder.Append(']');
                    break;
                case JsonValueKind.Number when random.Next(rarity) == 0:
                    builder.Append('"').Append(element.GetRawText()).Append('"');
                    break;
                default:
                    builder.Append(element.GetRawText());
                    break;
            }

            Space(builder, random, rarity);
        }

        private static void WriteObject(
            JsonElement element,
            StringBuilder builder,
            Random random,
            int rarity
        )
        {
            List<JsonProperty> properties = new List<JsonProperty>();
            foreach (JsonProperty property in element.EnumerateObject())
            {
                properties.Add(property);
            }

            if (random.Next(rarity) == 0)
            {
                properties = properties.OrderBy(_ => random.Next()).ToList();
            }

            builder.Append('{');
            int count = 0;
            foreach (JsonProperty property in properties)
            {
                if (random.Next(rarity * 2) == 0)
                {
                    continue;
                }

                int copies = random.Next(rarity * 2) == 0 ? 2 : 1;
                for (int copy = 0; copy < copies; ++copy)
                {
                    if (random.Next(rarity * 2) == 0)
                    {
                        builder.Append(count++ == 0 ? string.Empty : ",");
                        builder
                            .Append('"')
                            .Append(StrayNames[random.Next(StrayNames.Length)])
                            .Append("\":")
                            .Append(Strays[random.Next(Strays.Length)]);
                    }

                    builder.Append(count++ == 0 ? string.Empty : ",");
                    Space(builder, random, rarity);
                    builder
                        .Append('"')
                        .Append(Disguise(property.Name, random, rarity))
                        .Append("\":");
                    Write(property.Value, builder, random, rarity);
                }
            }

            Trail(builder, random, rarity, count);
            builder.Append('}');
        }

        /// <summary>Spells a name with other casing or with escapes.</summary>
        private static string Disguise(string name, Random random, int rarity)
        {
            string spelled =
                random.Next(rarity) != 0 ? name
                : random.Next(2) == 0 ? name.ToUpperInvariant()
                : name.ToLowerInvariant();
            bool escape = random.Next(rarity) == 0;
            StringBuilder builder = new StringBuilder();
            foreach (char character in spelled)
            {
                bool special = character == '"' || character == '\\' || character < ' ';
                if (special || (escape && random.Next(2) == 0))
                {
                    builder
                        .Append("\\u")
                        .Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                }
                else
                {
                    builder.Append(character);
                }
            }

            return builder.ToString();
        }

        private static void Space(StringBuilder builder, Random random, int rarity)
        {
            if (random.Next(rarity * 2) == 0)
            {
                builder.Append(random.Next(4) == 0 ? "/* note */" : " \n\t");
            }
        }

        private static void Trail(StringBuilder builder, Random random, int rarity, int count)
        {
            if (0 < count && random.Next(rarity * 4) == 0)
            {
                builder.Append(',');
            }
        }
    }
}
