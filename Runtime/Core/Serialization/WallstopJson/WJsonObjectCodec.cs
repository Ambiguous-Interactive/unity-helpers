// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Text;
    using System.Text.Json;

    /// <summary>
    /// The base class of the codec that the generator nests in a <c>[WJsonContract]</c> type.
    /// </summary>
    /// <typeparam name="T">The contract type.</typeparam>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public abstract class WJsonObjectCodec<T> : WJsonCodec<T>
    {
        private const int NoMember = -1;

        private const int MaxAscii = 0x7F;

        private const int AsciiCaseBit = 0x20;

        private const char ReplacementCharacter = '\uFFFD';

        private byte[][] _utf8Names = Array.Empty<byte[]>();
        private string[] _names = Array.Empty<string>();
        private JsonEncodedText[] _encodedNames = Array.Empty<JsonEncodedText>();
        private bool[] _readable = Array.Empty<bool>();
        private int[] _writeOrder = Array.Empty<int>();
        private bool _ignoreCase;
        private bool _asciiNames;

        /// <summary>Marks a user exception so the caller cannot retry a failed accessor.</summary>
        protected static Exception AccessFailed(Exception error)
        {
            return WJsonCodecs.AccessFailed(error);
        }

        private static bool Participates(WJsonMember member, JsonSerializerOptions options)
        {
            return !member.Has(WJsonMemberTraits.Field)
                || member.Has(WJsonMemberTraits.Included)
                || options.IncludeFields;
        }

        private static bool IsWritten(WJsonMember member, JsonSerializerOptions options)
        {
            if (!member.Has(WJsonMemberTraits.ReadOnly) || member.Has(WJsonMemberTraits.Collection))
            {
                return true;
            }

            return member.Has(WJsonMemberTraits.Field)
                ? !options.IgnoreReadOnlyFields
                : !options.IgnoreReadOnlyProperties;
        }

        private static string JsonNameOf(WJsonMember member, JsonSerializerOptions options)
        {
            if (member.JsonName != null)
            {
                return member.JsonName;
            }

            JsonNamingPolicy policy = options.PropertyNamingPolicy;
            return policy == null ? member.Name : policy.ConvertName(member.Name);
        }

        private static bool IsAscii(ReadOnlySpan<byte> text)
        {
            foreach (byte unit in text)
            {
                if (MaxAscii < unit)
                {
                    return false;
                }
            }

            return true;
        }

        // A match is always right: bytes outside the ASCII letters have to be identical.
        private static bool EqualsIgnoreAsciiCase(ReadOnlySpan<byte> left, byte[] right)
        {
            int length = right.Length;
            for (int index = 0; index < length; ++index)
            {
                int unit = left[index];
                int other = right[index];
                if (unit == other)
                {
                    continue;
                }

                int lower = unit | AsciiCaseBit;
                if (lower != (other | AsciiCaseBit) || lower < 'a' || 'z' < lower)
                {
                    return false;
                }
            }

            return true;
        }

        private static void ReadToken(ref Utf8JsonReader reader)
        {
            if (!reader.Read())
            {
                throw WJsonCodecs.Declined();
            }
        }

        /// <inheritdoc />
        public sealed override T Read(ref Utf8JsonReader reader, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartObject)
            {
                if (reader.TokenType == JsonTokenType.Null && default(T) == null)
                {
                    return default;
                }

                throw WJsonCodecs.Declined();
            }

            T value;
            try
            {
                value = Create();
            }
            catch (Exception error)
            {
                throw AccessFailed(error);
            }
            int expected = 0;
            while (true)
            {
                ReadToken(ref reader);
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    return value;
                }

                int member = Find(ref reader, expected);
                if (member == NoMember)
                {
                    reader.Skip();
                    continue;
                }

                expected = member + 1;
                if (!_readable[member])
                {
                    reader.Skip();
                    continue;
                }

                ReadToken(ref reader);
                ReadMember(member, ref value, ref reader, options);
            }
        }

        /// <summary>Lists the members in declaration order, properties before fields.</summary>
        protected abstract WJsonMember[] DescribeMembers();

        /// <summary>Takes the codec of each member from <paramref name="context"/>.</summary>
        protected abstract void BindMembers(WJsonCodecContext context);

        /// <summary>Creates an instance with the parameterless constructor.</summary>
        protected abstract T Create();

        /// <summary>Reads one member at the reader's current token and assigns it.</summary>
        protected abstract void ReadMember(
            int member,
            ref T value,
            ref Utf8JsonReader reader,
            JsonSerializerOptions options
        );

        /// <summary>Writes the value of one member.</summary>
        protected abstract void WriteMember(
            int member,
            ref T value,
            Utf8JsonWriter writer,
            JsonSerializerOptions options
        );

        /// <inheritdoc />
        internal sealed override bool ChecksElementDepth(JsonSerializerOptions options)
        {
            return true;
        }

        /// <inheritdoc />
        internal sealed override void WriteValue(
            Utf8JsonWriter writer,
            T value,
            JsonSerializerOptions options
        )
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            writer.WriteStartObject();
            foreach (int member in _writeOrder)
            {
                writer.WritePropertyName(_encodedNames[member]);
                WriteMember(member, ref value, writer, options);
            }

            writer.WriteEndObject();
        }

        internal override void Bind(WJsonCodecContext context)
        {
            JsonSerializerOptions options = context.Options;
            WJsonMember[] members = DescribeMembers();
            int count = members.Length;
            StringComparer comparer = options.PropertyNameCaseInsensitive
                ? StringComparer.OrdinalIgnoreCase
                : StringComparer.Ordinal;
            HashSet<string> taken = new(comparer);
            List<int> written = new(count);

            _utf8Names = new byte[count][];
            _names = new string[count];
            _encodedNames = new JsonEncodedText[count];
            _readable = new bool[count];
            _ignoreCase = options.PropertyNameCaseInsensitive;
            _asciiNames = true;

            for (int index = 0; index < count; ++index)
            {
                WJsonMember member = members[index];
                if (!Participates(member, options))
                {
                    continue;
                }

                /*
                    A name that is missing or used twice is an error that System.Text.Json words itself. It also
                    decodes invalid UTF-8 to U+FFFD before it looks a name up, which a byte comparison cannot see.
                */
                string name = JsonNameOf(member, options);
                if (name == null || 0 <= name.IndexOf(ReplacementCharacter) || !taken.Add(name))
                {
                    throw WJsonCodecs.Declined();
                }

                if (member.Has(WJsonMemberTraits.Ignored))
                {
                    continue;
                }

                _names[index] = name;
                byte[] utf8Name = Encoding.UTF8.GetBytes(name);
                _utf8Names[index] = utf8Name;
                _asciiNames = _asciiNames && IsAscii(utf8Name);
                _encodedNames[index] = JsonEncodedText.Encode(name, options.Encoder);
                _readable[index] = !member.Has(WJsonMemberTraits.ReadOnly);
                if (IsWritten(member, options))
                {
                    int position = written.Count;
                    while (0 < position && member.Order < members[written[position - 1]].Order)
                    {
                        --position;
                    }

                    written.Insert(position, index);
                }
            }

            _writeOrder = written.ToArray();
            BindMembers(context);
        }

        /// <summary>
        /// Finds the member for the property name at the reader, trying the one that usually follows first.
        /// </summary>
        private int Find(ref Utf8JsonReader reader, int expected)
        {
            if (!reader.ValueIsEscaped)
            {
                ReadOnlySpan<byte> raw = reader.ValueSpan;
                int count = _utf8Names.Length;
                int found = FindUtf8(raw, expected, count);
                if (found == NoMember)
                {
                    found = FindUtf8(raw, 0, Math.Min(expected, count));
                }

                if (found != NoMember || !_ignoreCase || (_asciiNames && IsAscii(raw)))
                {
                    return found;
                }
            }

            string text;
            try
            {
                text = reader.GetString();
            }
            catch (InvalidOperationException error)
                when (error.InnerException is DecoderFallbackException)
            {
                /* System.Text.Json replaces invalid UTF-8 in property names with U+FFFD.
                   Bind rejects names containing that character, so this name cannot match. */
                return NoMember;
            }

            StringComparison comparison = _ignoreCase
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;
            int length = _names.Length;
            for (int index = 0; index < length; ++index)
            {
                if (string.Equals(_names[index], text, comparison))
                {
                    return index;
                }
            }

            return NoMember;
        }

        private int FindUtf8(ReadOnlySpan<byte> raw, int start, int end)
        {
            int length = raw.Length;
            for (int index = start; index < end; ++index)
            {
                byte[] name = _utf8Names[index];
                if (name == null || name.Length != length)
                {
                    continue;
                }

                if (_ignoreCase ? EqualsIgnoreAsciiCase(raw, name) : raw.SequenceEqual(name))
                {
                    return index;
                }
            }

            return NoMember;
        }
    }
}
