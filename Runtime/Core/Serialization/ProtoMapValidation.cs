// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>Checks UTF-8 in a known protobuf map before a reader can replace damaged text.</summary>
    /// <remarks>
    /// Select a top-level map by its field number in the saved schema. Only length-delimited
    /// entries with standard key and value tags are supported. A null array always fails.
    /// Omitted keys and values keep their protobuf defaults. Repeated keys and a real U+FFFD
    /// are valid.
    /// Check and read the same unmodified bytes. A successful check does not verify the schema,
    /// nested messages, other fields or file integrity.
    /// </remarks>
    public static class ProtoMapValidation
    {
        private const int KeyField = 1;
        private const int ValueField = 2;
        private const int FirstReservedField = 19000;
        private const int LastReservedField = 19999;

        /// <summary>Checks the keys of a string-keyed map and skips its values.</summary>
        /// <param name="payload">The exact bytes of the root message.</param>
        /// <param name="fieldNumber">The map tag, excluding reserved numbers 19000 through 19999.</param>
        /// <param name="allowMissingMap">Accept an absent field when an empty map is valid.</param>
        /// <returns>True if the framing, map presence and selected keys pass the check.</returns>
        public static bool HasValidStringKeys(
            byte[] payload,
            int fieldNumber,
            bool allowMissingMap = false
        )
        {
            return Validate(payload, fieldNumber, allowMissingMap, checkValues: false);
        }

        /// <summary>Checks both keys and values of a map from strings to strings.</summary>
        /// <param name="payload">The exact bytes of the root message.</param>
        /// <param name="fieldNumber">The map tag, excluding reserved numbers 19000 through 19999.</param>
        /// <param name="allowMissingMap">Accept an absent field when an empty map is valid.</param>
        /// <returns>True if the framing, map presence and selected text pass the check.</returns>
        public static bool HasValidStringKeysAndValues(
            byte[] payload,
            int fieldNumber,
            bool allowMissingMap = false
        )
        {
            return Validate(payload, fieldNumber, allowMissingMap, checkValues: true);
        }

        private static bool Validate(
            byte[] payload,
            int fieldNumber,
            bool allowMissingMap,
            bool checkValues
        )
        {
            if (
                payload == null
                || fieldNumber <= 0
                || WProtoWireType.MaxFieldNumber < fieldNumber
                || (FirstReservedField <= fieldNumber && fieldNumber <= LastReservedField)
            )
            {
                return false;
            }

            WProtoReader reader = new(payload);
            bool found = false;
            while (reader.TryReadTag(out int field, out int wire))
            {
                if (field == fieldNumber)
                {
                    if (
                        wire != WProtoWireType.LengthDelimited
                        || !reader.TryReadMessage(out WProtoReader entry)
                        || !ValidateEntry(ref entry, checkValues)
                    )
                    {
                        return false;
                    }

                    found = true;
                }
                else if (!reader.TrySkipField(field, wire))
                {
                    return false;
                }
            }

            return !reader.Malformed && reader.End && (found || allowMissingMap);
        }

        private static bool ValidateEntry(ref WProtoReader entry, bool checkValues)
        {
            while (entry.TryReadTag(out int field, out int wire))
            {
                if (field == KeyField || (checkValues && field == ValueField))
                {
                    if (
                        wire != WProtoWireType.LengthDelimited
                        || !entry.TryReadBytes(out ReadOnlySpan<byte> text)
                    )
                    {
                        return false;
                    }

                    if (text.IsEmpty)
                    {
                        continue;
                    }

                    try
                    {
                        WProtoText.StrictUtf8.GetCharCount(text);
                    }
                    catch (ArgumentException)
                    {
                        return false;
                    }
                }
                else if (!entry.TrySkipField(field, wire))
                {
                    return false;
                }
            }

            return !entry.Malformed && entry.End;
        }
    }
}
