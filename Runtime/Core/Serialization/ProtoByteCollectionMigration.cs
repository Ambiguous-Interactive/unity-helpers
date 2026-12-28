// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>Recovers byte collections without changing the registered protobuf writers.</summary>
    /// <remarks>
    /// Identify the original writer from save metadata. Raw and packed values can have identical
    /// encodings and different contents. Check any trusted count and checksum before rewriting.
    /// An empty payload cannot distinguish a null root from a zero-capacity buffer and is refused.
    /// </remarks>
    public static class ProtoByteCollectionMigration
    {
        // Naming either closed collection type here would register its generated writer at startup.
        /// <summary>Reads a saved byte cyclic buffer in oldest-to-newest order.</summary>
        /// <param name="payload">The exact written portion of the root message.</param>
        /// <param name="source">The encoding used to write the save.</param>
        /// <param name="items">An independent array on success, otherwise null.</param>
        /// <param name="capacity">The logical buffer capacity on success, otherwise zero.</param>
        /// <param name="expectedCount">An optional independent count to check against delivered values.</param>
        /// <param name="limits">Optional read limits. Each item costs one element and one decoded byte.</param>
        /// <returns>Whether the message matches the specified layout and limits.</returns>
        public static bool TryReadCyclicBuffer(
            ReadOnlySpan<byte> payload,
            ProtoByteCollectionEncoding source,
            out byte[] items,
            out int capacity,
            int? expectedCount = null,
            WProtoReadLimits limits = null
        )
        {
            return TryRead(payload, source, true, expectedCount, limits, out items, out capacity);
        }

        /// <summary>Reads a saved byte deque in front-to-back order.</summary>
        /// <param name="payload">The exact written portion of the root message.</param>
        /// <param name="source">The encoding used to write the save.</param>
        /// <param name="items">An independent array on success, otherwise null.</param>
        /// <param name="capacity">The capacity after <see cref="SerializationCapacityLimits.Clamp"/>, otherwise zero.</param>
        /// <param name="expectedCount">An optional independent count to check against delivered values.</param>
        /// <param name="limits">Optional read limits. Each item costs one element and one decoded byte.</param>
        /// <returns>Whether the message matches the specified layout and limits.</returns>
        public static bool TryReadDeque(
            ReadOnlySpan<byte> payload,
            ProtoByteCollectionEncoding source,
            out byte[] items,
            out int capacity,
            int? expectedCount = null,
            WProtoReadLimits limits = null
        )
        {
            return TryRead(payload, source, false, expectedCount, limits, out items, out capacity);
        }

        private static bool TryRead(
            ReadOnlySpan<byte> payload,
            ProtoByteCollectionEncoding source,
            bool cyclic,
            int? expectedCount,
            WProtoReadLimits limits,
            out byte[] items,
            out int capacity
        )
        {
            if (payload.IsEmpty || expectedCount < 0 || payload.Length < expectedCount)
            {
                items = null;
                capacity = 0;
                return false;
            }

            WProtoReader reader = new(payload, limits);
            DecodedCollection decoded;
            switch (source)
            {
                case ProtoByteCollectionEncoding.RawBytes:
                case ProtoByteCollectionEncoding.PackedVarints:
                    decoded = ReadWrapper(ref reader, source, expectedCount);
                    break;
                case ProtoByteCollectionEncoding.IndividualVarints:
                    decoded = ReadIndividual(ref reader, cyclic, expectedCount);
                    break;
                default:
                    decoded = default;
                    break;
            }

            // A valid empty collection returns an empty array. Never publish a partial read.
            if (decoded.Items == null)
            {
                items = null;
                capacity = 0;
                return false;
            }

            int length = decoded.Items.Length;
            int resultCapacity = cyclic
                ? Math.Max(decoded.Capacity, length)
                : SerializationCapacityLimits.Clamp(decoded.Capacity, length);
            items = decoded.Items;
            capacity = resultCapacity;
            return true;
        }

        private static DecodedCollection ReadWrapper(
            ref WProtoReader reader,
            ProtoByteCollectionEncoding source,
            int? expectedCount
        )
        {
            const int ItemsField = 1;
            const int CapacityField = 2;
            if (!reader.TryReadTag(out int field, out int wire))
            {
                return default;
            }

            ReadOnlySpan<byte> raw = default;
            WProtoReader packed = default;
            if (field == ItemsField && wire == WProtoWireType.LengthDelimited)
            {
                if (source == ProtoByteCollectionEncoding.RawBytes)
                {
                    if (
                        !reader.TryReadBytes(out raw)
                        || !reader.TryChargeCollectionElements(raw.Length)
                    )
                    {
                        return default;
                    }
                }
                else if (!reader.TryReadPackedCollection(WProtoWireType.Varint, out packed))
                {
                    return default;
                }

                if (!reader.TryReadTag(out field, out wire))
                {
                    return default;
                }
            }

            if (
                field != CapacityField
                || wire != WProtoWireType.Varint
                || !reader.TryReadVarint32Strict(out uint stated)
                || stated == 0
                || int.MaxValue < stated
                || !reader.End
            )
            {
                return default;
            }

            int count =
                source == ProtoByteCollectionEncoding.RawBytes
                    ? raw.Length
                    : packed.CountPackedElements(WProtoWireType.Varint);
            if (
                (expectedCount.HasValue && expectedCount.Value != count)
                || !reader.TryChargeDecodedPayloadBytes(count)
            )
            {
                return default;
            }

            if (source == ProtoByteCollectionEncoding.RawBytes)
            {
                byte[] bytes = raw.ToArray();
                return new DecodedCollection(bytes, (int)stated);
            }

            byte[] items = count == 0 ? Array.Empty<byte>() : new byte[count];
            for (int index = 0; index < count; ++index)
            {
                if (!packed.TryReadVarint32Strict(out uint item) || byte.MaxValue < item)
                {
                    return default;
                }
                items[index] = (byte)item;
            }
            return packed.End ? new DecodedCollection(items, (int)stated) : default;
        }

        private static DecodedCollection ReadIndividual(
            ref WProtoReader reader,
            bool cyclic,
            int? expectedCount
        )
        {
            // Both writers emitted logical order. Head, tail and write position only validate the layout.
            int itemsField = cyclic ? 3 : 1;
            int capacityField = cyclic ? 1 : 5;
            int countField = cyclic ? 2 : 4;
            int positionField = cyclic ? 4 : 2;
            const int DequeTailField = 3;
            int previousField = 0;
            int position = 0;
            int tail = 0;
            int count = 0;
            int capacity = 0;
            WProtoArrayBuilder<byte> values = default;
            while (reader.TryReadTag(out int field, out int wire))
            {
                if (
                    wire != WProtoWireType.Varint
                    || field < previousField
                    || (field == previousField && field != itemsField)
                    || !reader.TryReadVarint32Strict(out uint value)
                    || int.MaxValue < value
                )
                {
                    return default;
                }

                previousField = field;
                if (field == itemsField)
                {
                    if (
                        byte.MaxValue < value
                        || (cyclic && count <= values.Count)
                        || expectedCount <= values.Count
                        || !reader.TryChargeCollectionElements(1)
                        || !reader.TryChargeDecodedPayloadBytes(1)
                    )
                    {
                        return default;
                    }
                    values.Add((byte)value);
                }
                else if (field == capacityField)
                {
                    capacity = (int)value;
                }
                else if (field == countField)
                {
                    count = (int)value;
                }
                else if (field == positionField)
                {
                    position = (int)value;
                }
                else if (!cyclic && field == DequeTailField)
                {
                    tail = (int)value;
                }
                else
                {
                    return default;
                }
            }

            if (
                reader.Malformed
                || count != values.Count
                || (expectedCount.HasValue && expectedCount.Value != count)
                || capacity < count
                || (cyclic && count == 0 && position != 0)
                || capacity <= position
                || capacity <= tail
                || (!cyclic && ((long)position + count) % capacity != tail)
            )
            {
                return default;
            }

            byte[] items = values.ToArray();
            return new DecodedCollection(items, capacity);
        }

        // A tuple here would register a new protobuf writer for unrelated byte-array and integer pairs.
        private readonly struct DecodedCollection
        {
            public byte[] Items { get; }
            public int Capacity { get; }

            public DecodedCollection(byte[] items, int capacity)
            {
                Items = items;
                Capacity = capacity;
            }
        }
    }
}
