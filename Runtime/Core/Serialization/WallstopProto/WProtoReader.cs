// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    /// <summary>
    /// Reads protobuf wire-format primitives out of a <see cref="ReadOnlySpan{T}"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A read that cannot be satisfied from the payload reports failure rather than throwing, and latches
    /// <see cref="Malformed"/>. Once latched every later read is refused, so a caller that checks
    /// only at the end cannot mistake garbage recovered mid-message for data.
    /// <see cref="Position"/> is <b>not</b> rewound on failure -- a rejected length or field key may
    /// already have consumed its varint -- so once <see cref="Malformed"/> is set, treat the
    /// position as meaningless rather than as a resume point.
    /// </para>
    /// <para>
    /// A throwing formatter instead latches the reader, clears the output and rethrows the original exception.
    /// </para>
    /// <para>
    /// Payloads arrive from disk and from the network, so the reader treats every length, tag and
    /// varint as hostile: overlong varints, key and length values above the 32 bits those fields
    /// can mean, zero field numbers, undefined wire types, out-of-range lengths, and groups that
    /// are unterminated or closed by a terminator naming a different field are all rejected rather
    /// than clamped.
    /// </para>
    /// </remarks>
    public ref struct WProtoReader
    {
        /// <summary>
        /// The deepest nesting a payload may request, counting sub-messages and groups together.
        /// </summary>
        /// <remarks>
        /// A formatter reads a sub-message by handing the nested reader to another formatter, so
        /// nesting depth is stack depth, and a stack overflow cannot be caught -- it takes the
        /// process down. Two hundred bytes of hostile input can ask for two thousand levels. The
        /// bound is shared with group skipping because both are the same question. Protobuf's
        /// reference implementations bound recursion at 100; 64 is deliberately below that and far
        /// above any schema that describes real data.
        /// </remarks>
        public const int MaxNestingDepth = 64;

        /// <summary>
        /// How many enclosing sub-messages this reader sits inside; 0 for a top-level message.
        /// </summary>
        public int Depth => _depth;

        /// <summary>Bytes consumed so far.</summary>
        public int Position => _position;

        /// <summary>Bytes not yet consumed.</summary>
        public int Remaining => _buffer.Length - _position;

        /// <summary>Indicates whether every byte has been consumed.</summary>
        public bool End => _buffer.Length <= _position;

        /// <summary>
        /// Indicates whether any read has failed. Once set, it stays set and refuses later reads.
        /// </summary>
        public bool Malformed => _malformed;

        internal WProtoByteBudget MessageMergeCopyBudget => _messageMergeCopyBudget;

        private WProtoReadLimits Limits => _limits ?? WProtoReadLimits.Default;

        private readonly ReadOnlySpan<byte> _buffer;
        private readonly int _depth;
        private readonly WProtoReadLimits _limits;
        private readonly ReadBudget _packedBudget;
        private readonly ReadBudget _totalFieldBudget;
        private readonly ReadBudget _collectionElementBudget;
        private readonly ReadBudget _contractConstructionBudget;
        private readonly WProtoByteBudget _messageMergeCopyBudget;
        private readonly WProtoByteBudget _decodedPayloadBudget;
        private bool _countPackedElements;
        private int _fieldCount;
        private int _position;
        private bool _malformed;

        /// <summary>
        /// Initializes a reader over <paramref name="buffer"/>.
        /// </summary>
        /// <param name="buffer">The encoded bytes; an empty span reads as an empty message.</param>
        public WProtoReader(ReadOnlySpan<byte> buffer)
            : this(buffer, 0, WProtoReadLimits.Default) { }

        /// <summary>Initializes a reader with limits checked before consuming fields or creating nested readers.</summary>
        /// <param name="buffer">The encoded bytes.</param>
        /// <param name="limits">Immutable limits; null uses the default limits.</param>
        /// <remarks>A region exceeding the byte limit starts malformed, with no bytes consumed.</remarks>
        public WProtoReader(ReadOnlySpan<byte> buffer, WProtoReadLimits limits)
            : this(
                buffer,
                0,
                limits ?? WProtoReadLimits.Default,
                CreatePackedBudget(limits),
                CreateTotalFieldBudget(limits),
                CreateMessageMergeCopyBudget(limits),
                CreateDecodedPayloadBudget(limits),
                CreateCollectionElementBudget(limits),
                CreateContractConstructionBudget(limits)
            ) { }

        /// <summary>
        /// Initializes a reader over a sub-message payload already carved out of <paramref name="parent"/>.
        /// </summary>
        /// <param name="buffer">The sub-message payload.</param>
        /// <param name="parent">The reader the payload was read from.</param>
        /// <remarks>
        /// <para>
        /// <see cref="TryReadMessage(out WProtoReader)"/> is the normal way to descend and needs
        /// none of this. This exists for the formatter that has already read a payload as bytes --
        /// because it inspected it, or buffered it, or decided between shapes -- and now needs a
        /// reader over it. Constructing one with the single-argument constructor instead would
        /// restart the depth count at zero at every level, which removes
        /// <see cref="MaxNestingDepth"/> entirely for the whole subtree beneath it.
        /// </para>
        /// <para>
        /// The parent is taken rather than a depth so the count cannot be understated: the only way
        /// to name a depth is to hold a reader that is already at the one below it. A parent
        /// already at the bound, or one that has failed, yields a reader that refuses every read.
        /// </para>
        /// </remarks>
        public WProtoReader(ReadOnlySpan<byte> buffer, in WProtoReader parent)
        {
            _limits = parent._limits ?? WProtoReadLimits.Default;
            _packedBudget = parent._packedBudget;
            _totalFieldBudget = parent._totalFieldBudget;
            _messageMergeCopyBudget = parent._messageMergeCopyBudget;
            _decodedPayloadBudget = parent._decodedPayloadBudget;
            _collectionElementBudget = parent._collectionElementBudget;
            _contractConstructionBudget = parent._contractConstructionBudget;
            _countPackedElements = false;
            bool exhausted = parent._malformed || _limits.MaximumNestingDepth <= parent._depth;
            _buffer = exhausted ? default : buffer;
            _depth = exhausted ? _limits.MaximumNestingDepth : parent._depth + 1;
            _position = 0;
            _fieldCount = 0;
            _malformed = exhausted || _limits.MaximumMessageBytes < buffer.Length;
        }

        private WProtoReader(
            ReadOnlySpan<byte> buffer,
            int depth,
            WProtoReadLimits limits,
            ReadBudget packedBudget = null,
            ReadBudget totalFieldBudget = null,
            WProtoByteBudget messageMergeCopyBudget = null,
            WProtoByteBudget decodedPayloadBudget = null,
            ReadBudget collectionElementBudget = null,
            ReadBudget contractConstructionBudget = null
        )
        {
            _buffer = buffer;
            _depth = depth;
            _limits = limits;
            _packedBudget = packedBudget;
            _totalFieldBudget = totalFieldBudget;
            _messageMergeCopyBudget = messageMergeCopyBudget;
            _decodedPayloadBudget = decodedPayloadBudget;
            _collectionElementBudget = collectionElementBudget;
            _contractConstructionBudget = contractConstructionBudget;
            _countPackedElements = false;
            _position = 0;
            _fieldCount = 0;
            _malformed = limits.MaximumMessageBytes < buffer.Length;
        }

        internal static bool ReadCompleted(
            bool formatterSucceeded,
            in WProtoReader reader,
            in WProtoReader expected
        )
        {
            return formatterSucceeded
                && !expected.Malformed
                && ReferenceEquals(reader.Limits, expected.Limits)
                && ReferenceEquals(reader._packedBudget, expected._packedBudget)
                && ReferenceEquals(reader._totalFieldBudget, expected._totalFieldBudget)
                && ReferenceEquals(reader._messageMergeCopyBudget, expected._messageMergeCopyBudget)
                && ReferenceEquals(reader._decodedPayloadBudget, expected._decodedPayloadBudget)
                && ReferenceEquals(
                    reader._collectionElementBudget,
                    expected._collectionElementBudget
                )
                && ReferenceEquals(
                    reader._contractConstructionBudget,
                    expected._contractConstructionBudget
                )
                && !reader.Malformed
                && reader.End
                && reader.Depth == expected.Depth
                && reader.Position == expected.Remaining
                && reader._buffer.Length == expected._buffer.Length
                /*
                    AreSame only compares the identity of the two buffer starts and yields a
                    bool; it cannot read, write or reinterpret either buffer, which is why the
                    syntax policy permits it by name. The question is whether the formatter
                    consumed the snapshot's own buffer rather than a replacement reader's, and
                    no Unsafe-free span comparison preserves that answer for empty buffers of
                    different origin.
                */
                && Unsafe.AreSame(
                    ref MemoryMarshal.GetReference(reader._buffer),
                    ref MemoryMarshal.GetReference(expected._buffer)
                );
        }

        private static ReadBudget CreateCollectionElementBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumCollectionElementCount < int.MaxValue
                ? new ReadBudget(limits.MaximumCollectionElementCount)
                : null;
        }

        private static ReadBudget CreateContractConstructionBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumContractConstructionCount < int.MaxValue
                ? new ReadBudget(limits.MaximumContractConstructionCount)
                : null;
        }

        private static ReadBudget CreatePackedBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumPackedElementCount < int.MaxValue
                ? new ReadBudget(limits.MaximumPackedElementCount)
                : null;
        }

        private static ReadBudget CreateTotalFieldBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumTotalFieldCount < int.MaxValue
                ? new ReadBudget(limits.MaximumTotalFieldCount)
                : null;
        }

        private static WProtoByteBudget CreateMessageMergeCopyBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumMessageMergeCopyBytes < long.MaxValue
                ? new WProtoByteBudget(limits.MaximumMessageMergeCopyBytes)
                : null;
        }

        private static WProtoByteBudget CreateDecodedPayloadBudget(WProtoReadLimits limits)
        {
            return limits != null && limits.MaximumDecodedPayloadBytes < long.MaxValue
                ? new WProtoByteBudget(limits.MaximumDecodedPayloadBytes)
                : null;
        }

        /// <summary>
        /// Reads the next field key.
        /// </summary>
        /// <param name="fieldNumber">Receives the field number, or 0 on failure.</param>
        /// <param name="wireType">Receives the wire type, or -1 on failure.</param>
        /// <returns><c>true</c> when a valid key was read; <c>false</c> at end of input or on a malformed key.</returns>
        /// <remarks>
        /// Reaching either field count refuses the next tag before consuming it. Total counts
        /// include tags replayed through reader copies because they bound parsing work.
        /// A clean end of input returns <c>false</c> without latching <see cref="Malformed"/>, so
        /// <c>while (reader.TryReadTag(...))</c> terminates normally on a well-formed message.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadTag(out int fieldNumber, out int wireType)
        {
            if (_malformed || End)
            {
                fieldNumber = 0;
                wireType = -1;
                return false;
            }

            if (
                Limits.MaximumFieldCount <= _fieldCount
                || (_totalFieldBudget != null && !_totalFieldBudget.TryCharge(1))
            )
            {
                _malformed = true;
                fieldNumber = 0;
                wireType = -1;
                return false;
            }

            // Reject keys above 32 bits without rejecting redundant padding accepted by protobuf readers.
            if (!TryReadVarint32Strict(out uint key))
            {
                fieldNumber = 0;
                wireType = -1;
                return false;
            }

            int number = (int)(key >> 3);
            int type = (int)(key & 0x7u);
            if (number <= 0 || !WProtoWireType.IsDefined(type))
            {
                _malformed = true;
                fieldNumber = 0;
                wireType = -1;
                return false;
            }

            ++_fieldCount;
            fieldNumber = number;
            wireType = type;
            return true;
        }

        /// <summary>
        /// Reads an unsigned varint, truncated to 32 bits.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        /// <remarks>
        /// A negative <c>int32</c> is written sign-extended across ten bytes, so a 32-bit field can
        /// legitimately carry a ten-byte varint. The upper bits are discarded rather than rejected.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadVarint32(out uint value)
        {
            if (!TryReadVarint64(out ulong wide))
            {
                value = 0;
                return false;
            }

            value = (uint)wide;
            return true;
        }

        /// <summary>
        /// Reads an unsigned varint that must fit in 32 bits.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value that fits 32 bits was read.</returns>
        /// <remarks>
        /// This is the form for structural numbers -- field keys and lengths -- where a wider
        /// encoding carries no extra meaning and only creates a second spelling of the same value.
        /// Field <i>values</i> use <see cref="TryReadVarint32"/>, which truncates, because a
        /// negative <c>int32</c> is legitimately written sign-extended across ten bytes.
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadVarint32Strict(out uint value)
        {
            if (!TryReadVarint64(out ulong wide))
            {
                value = 0;
                return false;
            }

            if (uint.MaxValue < wide)
            {
                _malformed = true;
                value = 0;
                return false;
            }

            value = (uint)wide;
            return true;
        }

        /// <summary>
        /// Reads an unsigned varint.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        /// <remarks>Packed reads charge one element before consuming bytes, regardless of encoded width.</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public bool TryReadVarint64(out ulong value)
        {
            if (_malformed || !TryChargePackedElement())
            {
                value = 0;
                return false;
            }

            int index = _position;
            int bufferLength = _buffer.Length;
            if ((uint)index < (uint)bufferLength)
            {
                byte first = _buffer[index];
                if (first < 0x80)
                {
                    _position = index + 1;
                    value = first;
                    return true;
                }

                if (index + 1 < bufferLength)
                {
                    byte second = _buffer[index + 1];
                    if (second < 0x80)
                    {
                        _position = index + 2;
                        value = (uint)(first & 0x7F) | ((uint)second << 7);
                        return true;
                    }

                    if (index + 2 < bufferLength)
                    {
                        byte third = _buffer[index + 2];
                        uint prefix = (uint)(first & 0x7F) | ((uint)(second & 0x7F) << 7);
                        if (third < 0x80)
                        {
                            _position = index + 3;
                            value = prefix | ((uint)third << 14);
                            return true;
                        }

                        return TryReadLongVarint(
                            prefix | ((uint)(third & 0x7F) << 14),
                            index + 3,
                            bufferLength,
                            out value
                        );
                    }
                }
            }

            _malformed = true;
            value = 0;
            return false;
        }

        /// <summary>
        /// Reads a protobuf <c>int32</c>.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadInt32(out int value)
        {
            bool read = TryReadVarint32(out uint raw);
            value = unchecked((int)raw);
            return read;
        }

        /// <summary>
        /// Reads a protobuf <c>int64</c>.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadInt64(out long value)
        {
            bool read = TryReadVarint64(out ulong raw);
            value = unchecked((long)raw);
            return read;
        }

        /// <summary>
        /// Reads a protobuf <c>sint32</c> (ZigZag varint).
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadZigZag32(out int value)
        {
            bool read = TryReadVarint32(out uint raw);
            value = read ? WProtoZigZag.Decode32(raw) : 0;
            return read;
        }

        /// <summary>
        /// Reads a protobuf <c>sint64</c> (ZigZag varint).
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadZigZag64(out long value)
        {
            bool read = TryReadVarint64(out ulong raw);
            value = read ? WProtoZigZag.Decode64(raw) : 0;
            return read;
        }

        /// <summary>
        /// Reads a boolean varint.
        /// </summary>
        /// <param name="value">Receives the value, or <c>false</c> on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        /// <remarks>Any non-zero varint reads as <c>true</c>, matching every protobuf implementation.</remarks>
        public bool TryReadBool(out bool value)
        {
            bool read = TryReadVarint64(out ulong raw);
            value = read && raw != 0;
            return read;
        }

        /// <summary>
        /// Reads four little-endian bytes.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadFixed32(out uint value)
        {
            if (!TryChargePackedElement() || !TryConsume(sizeof(uint), out int start))
            {
                value = 0;
                return false;
            }

            value =
                _buffer[start]
                | ((uint)_buffer[start + 1] << 8)
                | ((uint)_buffer[start + 2] << 16)
                | ((uint)_buffer[start + 3] << 24);
            return true;
        }

        /// <summary>
        /// Reads eight little-endian bytes.
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadFixed64(out ulong value)
        {
            if (!TryChargePackedElement() || !TryConsume(sizeof(ulong), out int start))
            {
                value = 0;
                return false;
            }

            ulong result = 0;
            for (int offset = 0; offset < sizeof(ulong); ++offset)
            {
                result |= (ulong)_buffer[start + offset] << (offset * 8);
            }

            value = result;
            return true;
        }

        /// <summary>Reads a signed 8-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadSByte(out sbyte value)
        {
            if (
                !TryReadInt32(out int decoded)
                || decoded < sbyte.MinValue
                || sbyte.MaxValue < decoded
            )
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (sbyte)decoded;
            return true;
        }

        /// <summary>Reads an unsigned 8-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadByte(out byte value)
        {
            if (!TryReadVarint32(out uint decoded) || byte.MaxValue < decoded)
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (byte)decoded;
            return true;
        }

        /// <summary>Reads a signed 16-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadInt16(out short value)
        {
            if (
                !TryReadInt32(out int decoded)
                || decoded < short.MinValue
                || short.MaxValue < decoded
            )
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (short)decoded;
            return true;
        }

        /// <summary>Reads an unsigned 16-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadUInt16(out ushort value)
        {
            if (!TryReadVarint32(out uint decoded) || ushort.MaxValue < decoded)
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (ushort)decoded;
            return true;
        }

        /// <summary>Reads a UTF-16 code unit, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadChar(out char value)
        {
            if (!TryReadVarint32(out uint decoded) || char.MaxValue < decoded)
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (char)decoded;
            return true;
        }

        /// <summary>Reads a ZigZag-encoded signed 8-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadZigZagSByte(out sbyte value)
        {
            if (
                !TryReadZigZag32(out int decoded)
                || decoded < sbyte.MinValue
                || sbyte.MaxValue < decoded
            )
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (sbyte)decoded;
            return true;
        }

        /// <summary>Reads a ZigZag-encoded signed 16-bit integer, refusing values outside its range.</summary>
        /// <param name="value">Receives the value, or the type's default on failure.</param>
        /// <returns>Whether the decoded value fits its destination type.</returns>
        /// <remarks>Overflow consumes the encoded value and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadZigZagInt16(out short value)
        {
            if (
                !TryReadZigZag32(out int decoded)
                || decoded < short.MinValue
                || short.MaxValue < decoded
            )
            {
                _malformed = true;
                value = default;
                return false;
            }

            value = (short)decoded;
            return true;
        }

        /// <summary>
        /// Reads a protobuf <c>float</c> (fixed32).
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadSingle(out float value)
        {
            bool read = TryReadFixed32(out uint raw);
            value = read ? BitConverter.Int32BitsToSingle(unchecked((int)raw)) : 0f;
            return read;
        }

        /// <summary>
        /// Reads a protobuf <c>double</c> (fixed64).
        /// </summary>
        /// <param name="value">Receives the value, or 0 on failure.</param>
        /// <returns><c>true</c> when a value was read.</returns>
        public bool TryReadDouble(out double value)
        {
            bool read = TryReadFixed64(out ulong raw);
            value = read ? BitConverter.Int64BitsToDouble(unchecked((long)raw)) : 0d;
            return read;
        }

        /// <summary>
        /// Reads a length-delimited payload without copying it.
        /// </summary>
        /// <param name="value">Receives a view over the payload, or an empty span on failure.</param>
        /// <returns><c>true</c> when the payload was read.</returns>
        public bool TryReadBytes(out ReadOnlySpan<byte> value)
        {
            if (!TryReadLength(out int length))
            {
                value = default;
                return false;
            }

            if (!TryConsume(length, out int start))
            {
                value = default;
                return false;
            }

            value = _buffer.Slice(start, length);
            return true;
        }

        /// <summary>Copies a length-delimited field after charging the shared decoded-payload allowance.</summary>
        /// <param name="value">Receives the copied bytes, an empty array for an empty field, or null on failure.</param>
        /// <returns>Whether the complete field was copied within the configured limits.</returns>
        /// <remarks>A refusal has consumed the encoded field and latches <see cref="Malformed"/>.</remarks>
        public bool TryReadByteArray(out byte[] value)
        {
            if (
                !TryReadBytes(out ReadOnlySpan<byte> payload)
                || !TryChargeDecodedPayloadBytes(payload.Length)
            )
            {
                value = null;
                return false;
            }
            value = payload.ToArray();
            return true;
        }

        /// <summary>
        /// Reads every byte this reader has left, without copying it.
        /// </summary>
        /// <param name="value">Receives a view over the remaining bytes, or an empty span on failure.</param>
        /// <returns><c>true</c> when bytes remain on a valid reader; <c>false</c> for an empty region
        /// or after the reader became malformed.</returns>
        /// <remarks>
        /// The one formatter whose sub-message content is not a field sequence but the raw text
        /// itself. A length-delimited region reader scoped by <see cref="TryReadMessage"/> normally
        /// walks tags; this consumes its whole window instead and is deliberately an explicit ask,
        /// so nothing else can mistake an unterminated message for one.
        /// </remarks>
        public bool TryReadRemaining(out ReadOnlySpan<byte> value)
        {
            int remaining = Remaining;
            if (_malformed || remaining <= 0)
            {
                value = default;
                return false;
            }

            ReadOnlySpan<byte> claimed = _buffer.Slice(_position);
            _position = _buffer.Length;
            value = claimed;
            return true;
        }

        /// <summary>
        /// Reads a length-delimited UTF-8 string.
        /// </summary>
        /// <param name="value">Receives the decoded string, or <c>null</c> on failure.</param>
        /// <returns><c>true</c> when the string was read.</returns>
        /// <remarks>
        /// A zero-length field decodes to <see cref="string.Empty"/>, never to <c>null</c>. The
        /// bytes must be valid UTF-8, matching what proto3 requires of every string field: a
        /// payload that is not latches <see cref="Malformed"/> and answers <c>false</c> rather than
        /// decoding to replacement characters that no honest writer could have produced.
        /// </remarks>
        public bool TryReadString(out string value)
        {
            if (!TryReadBytes(out ReadOnlySpan<byte> payload))
            {
                value = null;
                return false;
            }

            if (payload.Length == 0)
            {
                value = string.Empty;
                return true;
            }

            if (!TryChargeDecodedPayloadBytes(payload.Length))
            {
                value = null;
                return false;
            }

            try
            {
                value = WProtoText.StrictUtf8.GetString(payload);
                return true;
            }
            catch (ArgumentException)
            {
                _malformed = true;
                value = null;
                return false;
            }
        }

        /// <summary>
        /// Reads a length-delimited sub-message as its own reader.
        /// </summary>
        /// <param name="nested">Receives a reader scoped to the sub-message payload.</param>
        /// <returns><c>true</c> when the sub-message was read.</returns>
        /// <remarks>
        /// The returned reader cannot run past the sub-message, so a nested field that lies about
        /// its own length is contained rather than allowed to consume the parent's fields. It also
        /// carries this reader's depth plus one, and a request past
        /// <see cref="MaxNestingDepth"/> is refused as malformed rather than turned into another
        /// stack frame -- see that constant for why the alternative cannot be caught.
        /// </remarks>
        public bool TryReadMessage(out WProtoReader nested)
        {
            if (Limits.MaximumNestingDepth <= _depth)
            {
                _malformed = true;
                nested = new WProtoReader(
                    default,
                    _depth,
                    Limits,
                    _packedBudget,
                    _totalFieldBudget,
                    _messageMergeCopyBudget,
                    _decodedPayloadBudget,
                    _collectionElementBudget,
                    _contractConstructionBudget
                )
                {
                    _malformed = true,
                };
                return false;
            }

            if (!TryReadBytes(out ReadOnlySpan<byte> payload))
            {
                nested = new WProtoReader(
                    default,
                    _depth + 1,
                    Limits,
                    _packedBudget,
                    _totalFieldBudget,
                    _messageMergeCopyBudget,
                    _decodedPayloadBudget,
                    _collectionElementBudget,
                    _contractConstructionBudget
                )
                {
                    _malformed = true,
                };
                return false;
            }

            nested = new WProtoReader(
                payload,
                _depth + 1,
                Limits,
                _packedBudget,
                _totalFieldBudget,
                _messageMergeCopyBudget,
                _decodedPayloadBudget,
                _collectionElementBudget,
                _contractConstructionBudget
            );
            return true;
        }

        /// <summary>
        /// Reads a packed repeated field's payload as its own reader.
        /// </summary>
        /// <param name="packed">Receives a reader scoped to the packed run.</param>
        /// <returns><c>true</c> when the run was read.</returns>
        /// <remarks>
        /// <para>
        /// A packed run holds primitives back to back with no field keys, so unlike
        /// <see cref="TryReadMessage(out WProtoReader)"/> this does <b>not</b> spend a nesting level.
        /// It cannot: the returned reader is only ever asked for varints and fixed-width values,
        /// never for a tag, so no amount of input can make it recurse. Charging it a level would
        /// refuse a packed array at the bottom of an otherwise legal message where protobuf-net
        /// accepts one.
        /// </para>
        /// <para>
        /// Every reader this package generates accepts the packed form for a member it writes
        /// unpacked, because protobuf-net does: a payload written by a contract that set
        /// <c>IsPacked</c> decodes into one that did not, and the two forms may be interleaved
        /// within a single message. Measured against 3.2.56 rather than assumed.
        /// </para>
        /// </remarks>
        public bool TryReadPackedRun(out WProtoReader packed)
        {
            if (!TryReadBytes(out ReadOnlySpan<byte> payload))
            {
                packed = new WProtoReader(
                    default,
                    _depth,
                    Limits,
                    _packedBudget,
                    _totalFieldBudget,
                    _messageMergeCopyBudget,
                    _decodedPayloadBudget,
                    _collectionElementBudget,
                    _contractConstructionBudget
                )
                {
                    _malformed = true,
                };
                return false;
            }

            packed = new WProtoReader(
                payload,
                _depth,
                Limits,
                _packedBudget,
                _totalFieldBudget,
                _messageMergeCopyBudget,
                _decodedPayloadBudget,
                _collectionElementBudget,
                _contractConstructionBudget
            )
            {
                _countPackedElements = _packedBudget != null,
            };
            return true;
        }

        /// <summary>Opens a packed run after charging its complete element count before allocation.</summary>
        /// <param name="wireType">The packed scalar wire type.</param>
        /// <param name="packed">Receives a reader scoped to the accepted run.</param>
        /// <returns>Whether the entire run fits the remaining cumulative packed-element budget.</returns>
        /// <remarks>Decode with the supplied wire type. Copies replay already charged bytes without charging again.</remarks>
        public bool TryReadPackedRun(int wireType, out WProtoReader packed)
        {
            if (!TryReadPackedRun(out packed))
            {
                return false;
            }

            if (
                (
                    wireType != WProtoWireType.Varint
                    && wireType != WProtoWireType.Fixed32
                    && wireType != WProtoWireType.Fixed64
                )
                || (
                    _packedBudget != null
                    && !_packedBudget.TryCharge(packed.CountPackedElementsCore(wireType))
                )
            )
            {
                _malformed = true;
                packed._malformed = true;
                return false;
            }

            packed._countPackedElements = false;
            return true;
        }

        /// <summary>Charges delivered collection elements before their decoding or reservation.</summary>
        /// <param name="count">Number of element occurrences, including duplicates.</param>
        /// <returns>False and a malformed reader when the charge is negative or exceeds the allowance.</returns>
        /// <remarks>Successful charges are shared across descendants and copies and are not refunded.</remarks>
        public bool TryChargeCollectionElements(int count)
        {
            if (
                _malformed
                || count < 0
                || (_collectionElementBudget != null && !_collectionElementBudget.TryCharge(count))
            )
            {
                _malformed = true;
                return false;
            }
            return true;
        }

        /// <summary>Charges reference-contract construction attempts before invoking their constructors.</summary>
        /// <param name="count">Number of explicit construction attempts.</param>
        /// <returns>False and a malformed reader when the charge is negative or exceeds the allowance.</returns>
        /// <remarks>Descendants and copies share successful charges, which are not refunded on later failure.</remarks>
        public bool TryChargeContractConstructions(int count)
        {
            if (
                _malformed
                || count < 0
                || (
                    _contractConstructionBudget != null
                    && !_contractConstructionBudget.TryCharge(count)
                )
            )
            {
                _malformed = true;
                return false;
            }
            return true;
        }

        /// <summary>Reads a packed collection run and charges its elements before reservation.</summary>
        /// <param name="wireType">The packed scalar wire type.</param>
        /// <param name="packed">Receives the scoped packed reader.</param>
        /// <returns>False with both readers malformed when a packed or collection allowance refuses the run.</returns>
        /// <remarks>The caller must not charge these elements again during their scalar reads.</remarks>
        public bool TryReadPackedCollection(int wireType, out WProtoReader packed)
        {
            if (!TryReadPackedRun(wireType, out packed))
            {
                return false;
            }
            if (
                _collectionElementBudget != null
                && !TryChargeCollectionElements(packed.CountPackedElementsCore(wireType))
            )
            {
                packed._malformed = true;
                return false;
            }
            return true;
        }

        /// <summary>
        /// Counts the elements left in a packed run, without consuming any of them.
        /// </summary>
        /// <param name="wireType">The wire type of one element.</param>
        /// <returns>
        /// The number of elements remaining, or 0 when the run is empty, already failed, or holds a
        /// wire type that cannot be packed.
        /// </returns>
        /// <remarks>
        /// <para>
        /// This exists so a reader can size the collection it is about to fill exactly once instead
        /// of growing it. Growing is what a repeated member's read used to cost more than the value
        /// it produced: decoding 128 <c>int</c>s allocated 1,744 bytes to return a 560-byte graph,
        /// because every doubling of the accumulator left the previous buffer behind. Measured, and
        /// the reason this method is on the reader rather than in generated code -- the count is a
        /// property of the encoded bytes, not of the contract.
        /// </para>
        /// <para>
        /// The answer is exact rather than an upper bound, which is what makes it safe to allocate
        /// from. A fixed-width run divides; a varint run ends every element with a byte whose
        /// continuation bit is clear, so counting those counts elements. A truncated trailing varint
        /// is not counted, which under-sizes by one and costs a grow rather than corrupting
        /// anything -- the read that follows fails on the same bytes either way. Nothing here
        /// latches <see cref="Malformed"/>: this reports on bytes rather than consuming them, and a
        /// hint is not a read. For an untyped packed reader with a finite budget, the hint is capped
        /// to the remaining allowance; scalar reads refuse further elements before consumption.
        /// </para>
        /// </remarks>
        public int CountPackedElements(int wireType)
        {
            int count = CountPackedElementsCore(wireType);
            return _countPackedElements && _packedBudget.Remaining < count
                ? _packedBudget.Remaining
                : count;
        }

        /// <summary>
        /// Reads a length-delimited sub-message and decodes it with <paramref name="formatter"/>.
        /// </summary>
        /// <typeparam name="T">The sub-message type.</typeparam>
        /// <param name="formatter">The formatter for the sub-message.</param>
        /// <param name="value">Receives the decoded value, or <c>default</c> on failure.</param>
        /// <returns><c>true</c> when a complete sub-message was read.</returns>
        /// <remarks>
        /// This is what a formatter reading a nested contract should call. It is one line instead of
        /// three, and unlike reading the payload as bytes and building a reader over it, the depth
        /// bound is applied for free -- the whole hazard <see cref="MaxNestingDepth"/> exists for is
        /// a formatter that descends without carrying the count. It also latches
        /// <see cref="Malformed"/> here when the nested read fails, so the refusal reaches this
        /// reader's caller rather than dying inside a reader nobody up the stack can see.
        /// A throwing formatter also latches this reader, clears the output and rethrows the original
        /// exception, so an enclosing formatter cannot catch it and accept an incomplete message.
        /// </remarks>
        public bool TryReadMessage<T>(IWProtoFormatter<T> formatter, out T value)
        {
            if (formatter == null)
            {
                _malformed = true;
                value = default;
                return false;
            }

            if (!TryReadMessage(out WProtoReader nested))
            {
                value = default;
                return false;
            }

            if (nested.Malformed)
            {
                _malformed = true;
                value = default;
                return false;
            }

            return TryDecodeMessage(ref nested, formatter, null, default, out value);
        }

        /// <summary>
        /// Decodes a sub-message payload this reader has already carved out, with
        /// <paramref name="formatter"/>.
        /// </summary>
        /// <typeparam name="T">The sub-message type.</typeparam>
        /// <param name="payload">The sub-message bytes, without a key or length prefix.</param>
        /// <param name="formatter">The formatter for the sub-message.</param>
        /// <param name="value">Receives the decoded value, or <c>default</c> on failure.</param>
        /// <returns><c>true</c> when the payload decoded completely.</returns>
        /// <remarks>
        /// What <see cref="WProtoMessageAccumulator"/> hands back is bytes rather than a field still
        /// on the wire, so it needs this rather than
        /// <see cref="TryReadMessage{T}(IWProtoFormatter{T}, out T)"/>. Everything that overload
        /// guarantees is preserved: the nesting level is spent here rather than skipped, a request
        /// past <see cref="MaxNestingDepth"/> is refused, and a nested read that fails latches
        /// <see cref="Malformed"/> on this reader so the refusal reaches its caller.
        /// </remarks>
        public bool TryReadMessage<T>(
            ReadOnlySpan<byte> payload,
            IWProtoFormatter<T> formatter,
            out T value
        )
        {
            if (formatter == null || _malformed || Limits.MaximumNestingDepth <= _depth)
            {
                _malformed = true;
                value = default;
                return false;
            }

            WProtoReader nested = new WProtoReader(
                payload,
                _depth + 1,
                Limits,
                _packedBudget,
                _totalFieldBudget,
                _messageMergeCopyBudget,
                _decodedPayloadBudget,
                _collectionElementBudget,
                _contractConstructionBudget
            );
            if (nested.Malformed)
            {
                _malformed = true;
                value = default;
                return false;
            }

            return TryDecodeMessage(ref nested, formatter, null, default, out value);
        }

        /// <summary>
        /// Decodes a sub-message payload into <paramref name="seed"/> where
        /// <paramref name="formatter"/> can, and into a fresh value where it cannot.
        /// </summary>
        /// <typeparam name="T">The sub-message type.</typeparam>
        /// <param name="payload">The sub-message bytes, without a key or length prefix.</param>
        /// <param name="formatter">The formatter for the sub-message.</param>
        /// <param name="seed">The value the destination member already holds.</param>
        /// <param name="value">Receives the decoded value, or <c>default</c> on failure.</param>
        /// <returns><c>true</c> when the payload decoded completely.</returns>
        /// <remarks>
        /// protobuf reads a sub-message field as <c>Message::MergeFrom</c>, so a member the payload
        /// does not mention keeps the value its contract's constructor gave it. That needs the
        /// existing value, which only the caller has -- hence the extra argument rather than a
        /// second entry point on <see cref="IWProtoFormatter{T}"/>, which is public and
        /// hand-implementable. A formatter that does not implement
        /// <see cref="IWProtoMergeFormatter{T}"/> decodes fresh here, which is what every formatter
        /// did before and is still correct for a member with nothing to preserve.
        /// A throwing formatter clears the output, latches this reader and rethrows the original exception.
        /// </remarks>
        public bool TryReadMessage<T>(
            ReadOnlySpan<byte> payload,
            IWProtoFormatter<T> formatter,
            in T seed,
            out T value
        )
        {
            if (formatter == null || _malformed || Limits.MaximumNestingDepth <= _depth)
            {
                _malformed = true;
                value = default;
                return false;
            }

            WProtoReader nested = new WProtoReader(
                payload,
                _depth + 1,
                Limits,
                _packedBudget,
                _totalFieldBudget,
                _messageMergeCopyBudget,
                _decodedPayloadBudget,
                _collectionElementBudget,
                _contractConstructionBudget
            );
            if (nested.Malformed)
            {
                _malformed = true;
                value = default;
                return false;
            }

            return TryDecodeMessage(
                ref nested,
                formatter,
                formatter as IWProtoMergeFormatter<T>,
                seed,
                out value
            );
        }

        /// <summary>
        /// Reads a length prefix.
        /// </summary>
        /// <param name="length">Receives the length, or 0 on failure.</param>
        /// <returns><c>true</c> when a length fits the remaining input and the configured length-delimited limit.</returns>
        public bool TryReadLength(out int length)
        {
            // Reject lengths above 32 bits before truncation can turn them into plausible lengths.
            if (!TryReadVarint32Strict(out uint raw))
            {
                length = 0;
                return false;
            }

            if (
                int.MaxValue < raw
                || (uint)Remaining < raw
                || (uint)Limits.MaximumLengthDelimitedBytes < raw
            )
            {
                _malformed = true;
                length = 0;
                return false;
            }

            length = (int)raw;
            return true;
        }

        /// <summary>
        /// Consumes the value of a field whose number the caller does not recognize.
        /// </summary>
        /// <param name="wireType">The wire type from the field's key.</param>
        /// <returns><c>true</c> when the value was skipped.</returns>
        /// <remarks>
        /// Forward compatibility depends on this: a payload written by a newer build carries fields
        /// this build has no member for, and they have to be stepped over exactly rather than
        /// guessed at. Groups are skipped by matching their terminator, bounded so a stream of
        /// openers cannot recurse without end.
        /// </remarks>
        public bool TrySkipField(int fieldNumber, int wireType)
        {
            // Groups and sub-messages share one nesting budget to prevent multiplied stack depth.
            return TrySkipField(fieldNumber, wireType, _depth);
        }

        /// <summary>Latches a formatter failure so later reads on this reader are refused.</summary>
        /// <remarks>Call when nested decoding or semantic validation fails. Existing reader copies retain their own failure state.</remarks>
        public void MarkMalformed()
        {
            _malformed = true;
        }

        internal bool TryValidateMessage(ReadOnlySpan<byte> payload)
        {
            WProtoReader nested = new WProtoReader(payload, in this);
            while (nested.TryReadTag(out int fieldNumber, out int wireType))
            {
                if (!nested.TrySkipField(fieldNumber, wireType))
                {
                    _malformed = true;
                    return false;
                }
            }

            if (nested.Malformed || !nested.End)
            {
                _malformed = true;
                return false;
            }

            return true;
        }

        internal bool TryChargeDecodedPayloadBytes(long count)
        {
            if (
                _malformed
                || count < 0
                || (_decodedPayloadBudget != null && !_decodedPayloadBudget.TryCharge(count))
            )
            {
                _malformed = true;
                return false;
            }
            return true;
        }

        private int CountPackedElementsCore(int wireType)
        {
            if (_malformed)
            {
                return 0;
            }

            int remaining = Remaining;
            if (remaining <= 0)
            {
                return 0;
            }

            if (wireType == WProtoWireType.Fixed64)
            {
                return remaining / 8;
            }

            if (wireType == WProtoWireType.Fixed32)
            {
                return remaining / 4;
            }

            if (wireType != WProtoWireType.Varint)
            {
                return 0;
            }

            // Offset indexing measured faster than slicing this varint scan.
            int count = 0;
            int bufferLength = _buffer.Length;
            for (int index = _position; index < bufferLength; ++index)
            {
                count += 1 - (_buffer[index] >> 7);
            }

            return count;
        }

        private bool TrySkipField(int fieldNumber, int wireType, int depth)
        {
            if (_malformed)
            {
                return false;
            }

            switch (wireType)
            {
                case WProtoWireType.Varint:
                {
                    return TryReadVarint64(out _);
                }
                case WProtoWireType.Fixed64:
                {
                    return TryConsume(sizeof(ulong), out _);
                }
                case WProtoWireType.LengthDelimited:
                {
                    if (!TryReadLength(out int length))
                    {
                        return false;
                    }

                    return TryConsume(length, out _);
                }
                case WProtoWireType.Fixed32:
                {
                    return TryConsume(sizeof(uint), out _);
                }
                case WProtoWireType.StartGroup:
                {
                    return TrySkipGroup(fieldNumber, depth);
                }
                default:
                {
                    // EndGroup without a matching StartGroup, or an undefined wire type.
                    _malformed = true;
                    return false;
                }
            }
        }

        private bool TrySkipGroup(int groupFieldNumber, int depth)
        {
            if (Limits.MaximumNestingDepth <= depth)
            {
                _malformed = true;
                return false;
            }

            while (true)
            {
                if (!TryReadTag(out int innerFieldNumber, out int innerWireType))
                {
                    // End of input inside a group is an unterminated group, not a clean finish.
                    _malformed = true;
                    return false;
                }

                if (innerWireType == WProtoWireType.EndGroup)
                {
                    // The terminator must name this group; mismatches would accept crossed nesting.
                    if (innerFieldNumber != groupFieldNumber)
                    {
                        _malformed = true;
                        return false;
                    }

                    return true;
                }

                if (!TrySkipField(innerFieldNumber, innerWireType, depth + 1))
                {
                    return false;
                }
            }
        }

        private bool TryDecodeMessage<T>(
            ref WProtoReader nested,
            IWProtoFormatter<T> formatter,
            IWProtoMergeFormatter<T> merging,
            in T seed,
            out T value
        )
        {
            WProtoReader expected = nested;
            try
            {
                bool read =
                    merging != null
                        ? merging.TryReadInto(ref nested, seed, out value)
                        : formatter.TryRead(ref nested, out value);
                if (ReadCompleted(read, in nested, in expected))
                {
                    return true;
                }
            }
            catch
            {
                _malformed = true;
                value = default;
                throw;
            }
            _malformed = true;
            value = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryConsume(int count, out int start)
        {
            if (_malformed || count < 0 || _buffer.Length - _position < count)
            {
                _malformed = true;
                start = 0;
                return false;
            }

            int consumed = _position;
            _position += count;
            start = consumed;
            return true;
        }

        private bool TryReadLongVarint(ulong result, int index, int bufferLength, out ulong value)
        {
            for (int shift = 3; shift < WProtoSizes.MaxVarintBytes; ++shift)
            {
                if (bufferLength <= index)
                {
                    _malformed = true;
                    value = 0;
                    return false;
                }

                byte current = _buffer[index++];

                // Only the highest bit of a 64-bit value fits in the tenth varint byte.
                if (shift == WProtoSizes.MaxVarintBytes - 1 && 0x01 < current)
                {
                    _malformed = true;
                    value = 0;
                    return false;
                }

                result |= (ulong)(current & 0x7F) << (shift * 7);
                if ((current & 0x80) == 0)
                {
                    _position = index;
                    value = result;
                    return true;
                }
            }

            _malformed = true;
            value = 0;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private bool TryChargePackedElement()
        {
            if (!_countPackedElements)
            {
                return true;
            }

            if (_malformed || !_packedBudget.TryCharge(1))
            {
                _malformed = true;
                return false;
            }

            return true;
        }

        private sealed class ReadBudget
        {
            internal int Remaining;

            internal ReadBudget(int remaining)
            {
                Remaining = remaining;
            }

            internal bool TryCharge(int count)
            {
                if (Remaining < count)
                {
                    return false;
                }

                Remaining -= count;
                return true;
            }
        }
    }
}
