// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using Extension;
    using Helper;
    using Utils;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>Captures a random generator's position and cached draws.</summary>
    /// <remarks>
    /// Restore with the same generator type for full replay. <see cref="PcgRandom"/> and
    /// <see cref="NativePcgRandom"/> can also share a stream position and unused coin flips.
    /// The XML data contract requires the complete replay state, including zero and null fields.
    /// </remarks>
    [Serializable]
    [DataContract]
#pragma warning disable WPROTO030 // Served by RandomStateWProtoFormatter.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
#pragma warning restore WPROTO030
    public readonly partial struct RandomState : IEquatable<RandomState>
    {
        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public ulong State1 => _state1;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public ulong State2 => _state2;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public double? Gaussian
        {
            get
            {
                if (_hasGaussian)
                {
                    return _gaussian;
                }

                return null;
            }
        }

        [JsonIgnore]
        public IReadOnlyList<byte> PayloadBytes => _payload;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        [JsonPropertyName("Payload")]
        public IReadOnlyList<byte> Payload => _payload;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public uint BitBuffer => _bitBuffer;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int BitCount => _bitCount;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public uint ByteBuffer => _byteBuffer;

        [JsonInclude]
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public int ByteCount => _byteCount;

        // Keep the XML bits exact without changing the protobuf double or the readonly snapshot.
        [DataMember(IsRequired = true)]
        [JsonIgnore]
        private long GaussianBits
        {
            get => BitConverter.DoubleToInt64Bits(_gaussian);
            init => _gaussian = BitConverter.Int64BitsToDouble(value);
        }

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(5)]
#endif
        [JsonIgnore]
        internal readonly byte[] _payload;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [JsonIgnore]
        private readonly ulong _state1;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [JsonIgnore]
        private readonly ulong _state2;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3)]
#endif
        [JsonIgnore]
        private readonly bool _hasGaussian;

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(4)]
#endif
        [JsonIgnore]
        private readonly double _gaussian;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [JsonIgnore]
        private readonly uint _bitBuffer;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [JsonIgnore]
        private readonly int _bitCount;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(8)]
#endif
        [JsonIgnore]
        private readonly uint _byteBuffer;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(9)]
#endif
        [JsonIgnore]
        private readonly int _byteCount;

        // A snapshot written back to protobuf must retain the original value of field 10.
        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(10)]
#endif
        [JsonIgnore]
        private readonly int _hashCode;

        [JsonConstructor]
        public RandomState(
            ulong state1,
            ulong state2 = 0,
            double? gaussian = null,
            IReadOnlyList<byte> payload = null,
            uint bitBuffer = 0,
            int bitCount = 0,
            uint byteBuffer = 0,
            int byteCount = 0
        )
        {
            _state1 = state1;
            _state2 = state2;
            _hasGaussian = gaussian.HasValue;
            _gaussian = gaussian ?? 0;
            if (payload is byte[] byteArray)
            {
                _payload = byteArray;
            }
            else if (payload != null)
            {
                using (Buffers<byte>.List.Get(out List<byte> buffer))
                {
                    buffer.AddRange(payload);
                    _payload = buffer.ToArray();
                }
            }
            else
            {
                _payload = null;
            }
            _bitBuffer = bitBuffer;
            _bitCount = bitCount;
            _byteBuffer = byteBuffer;
            _byteCount = byteCount;
            _hashCode = ComputeHashCode(
                _state1,
                _state2,
                _hasGaussian,
                _gaussian,
                _payload,
                _bitBuffer,
                _bitCount,
                _byteBuffer,
                _byteCount
            );
        }

        public RandomState(Guid guid)
        {
            (ulong s1, ulong s2) = RandomUtilities.GuidToUInt64Pair(guid);
            _state1 = s1;
            _state2 = s2;
            _hasGaussian = false;
            _gaussian = 0;
            _payload = null;
            _bitBuffer = 0;
            _bitCount = 0;
            _byteBuffer = 0;
            _byteCount = 0;
            _hashCode = ComputeHashCode(
                _state1,
                _state2,
                _hasGaussian,
                _gaussian,
                _payload,
                _bitBuffer,
                _bitCount,
                _byteBuffer,
                _byteCount
            );
        }

        internal static int ComputeHashCode(
            ulong state1,
            ulong state2,
            bool hasGaussian,
            double gaussian,
            byte[] payload,
            uint bitBuffer,
            int bitCount,
            uint byteBuffer,
            int byteCount
        )
        {
            return Objects.HashCode(
                state1,
                state2,
                hasGaussian,
                GaussianHashContribution(hasGaussian, gaussian),
                payload?.Length,
                bitBuffer,
                bitCount,
                byteBuffer,
                byteCount
            );
        }

        internal static double GaussianHashContribution(bool hasGaussian, double gaussian)
        {
            if (!hasGaussian)
            {
                return 0d;
            }

            if (double.IsNaN(gaussian))
            {
                return double.NaN;
            }

            /* Canonicalize signed zero to match TotalEquals. */
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            if (gaussian == 0d)
            {
                return 0d;
            }

            return gaussian;
        }

        public override bool Equals(object other)
        {
            return other is RandomState randomState && Equals(randomState);
        }

        public bool Equals(RandomState other)
        {
            bool equivalent =
                _state1 == other._state1
                && _state2 == other._state2
                && _hasGaussian == other._hasGaussian
                && (!_hasGaussian || _gaussian.TotalEquals(other._gaussian))
                && _bitBuffer == other._bitBuffer
                && _bitCount == other._bitCount
                && _byteBuffer == other._byteBuffer
                && _byteCount == other._byteCount;
            if (!equivalent)
            {
                return false;
            }

            if (_payload == null && other._payload == null)
            {
                return true;
            }

            if (_payload == null || other._payload == null)
            {
                return false;
            }

            if (_payload.Length != other._payload.Length)
            {
                return false;
            }

            return _payload.AsSpan().SequenceEqual(other._payload);
        }

        /// <summary>
        /// Returns a hash derived from the members <see cref="Equals(RandomState)"/> compares.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Computed rather than read from the stored field: that field travels on the wire, so a
        /// payload may carry any value at all, and a zero-initialized state -- <c>default</c>, an
        /// array element, an instance a deserializer allocated without a constructor -- carries zero
        /// while <see cref="Equals(RandomState)"/> reports it equal to <c>new RandomState(0)</c>.
        /// </para>
        /// <para>
        /// The gaussian reservoir contributes only when the state says it holds one, exactly as
        /// <see cref="Equals(RandomState)"/> reads it: the flag and the value are separate wire
        /// fields, so a payload may claim no reservoir while carrying a value in the slot.
        /// </para>
        /// </remarks>
        /// <returns>A hash code for this state.</returns>
        public override int GetHashCode()
        {
            return ComputeHashCode(
                _state1,
                _state2,
                _hasGaussian,
                _gaussian,
                _payload,
                _bitBuffer,
                _bitCount,
                _byteBuffer,
                _byteCount
            );
        }

        public override string ToString()
        {
            return this.ToJson();
        }
    }
}
