// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// Recognizes collection roots that versions before 3.4.0 wrote with other field numbers.
    /// </summary>
    internal static class ReleasedCollectionLayout
    {
        /// <summary>
        /// Checks for the old cyclic buffer layout: capacity 1, count 2, items 3, position 4.
        /// </summary>
        /// <remarks>
        /// The current layout is items 1, capacity 2, and always states a capacity next to items. A
        /// single field 1 number is therefore an old empty buffer, not a buffer with one item.
        /// </remarks>
        internal static bool IsCyclicBuffer(ReadOnlySpan<byte> payload)
        {
            WProtoReader reader = new WProtoReader(payload);
            if (TryReadNumberField(ref reader, out _) != 1)
            {
                return false;
            }

            int next = TryReadNumberField(ref reader, out _);
            return next == 0
                ? reader.End && !reader.Malformed
                : next == 2 && reader.TryReadTag(out int last, out _) && last == 3;
        }

        /// <summary>
        /// Checks for the old sparse set layout: sparse indexes 1, dense values 2, count 3.
        /// </summary>
        /// <remarks>
        /// The current layout is values 1, capacity 2, with one positive capacity. A repeated or zero
        /// field 2, or any field 3, comes only from an old version.
        /// </remarks>
        internal static bool IsSparseSet(ReadOnlySpan<byte> payload)
        {
            WProtoReader reader = new WProtoReader(payload);
            int field = TryReadNumberField(ref reader, out int value);
            if (field != 1)
            {
                return false;
            }

            while (field == 1)
            {
                field = TryReadNumberField(ref reader, out value);
            }

            if (field != 2)
            {
                return false;
            }

            return value == 0 || (reader.TryReadTag(out int next, out _) && next is 2 or 3);
        }

        private static int TryReadNumberField(ref WProtoReader reader, out int value)
        {
            value = 0;
            return
                reader.TryReadTag(out int field, out int wireType)
                && wireType == WProtoWireType.Varint
                && reader.TryReadInt32(out value)
                ? field
                : 0;
        }
    }
}
