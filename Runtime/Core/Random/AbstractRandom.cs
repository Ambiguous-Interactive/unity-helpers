// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using DataStructure;
    using DataStructure.Adapters;
    using Extension;
    using Helper;
    using Utils;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

#if UNITY_5_3_OR_NEWER
    using UnityEngine;
#endif

#if !SINGLE_THREADED
    using System.Collections.Concurrent;
#endif

    /// <summary>
    /// Common abstract base for all <see cref="IRandom"/> implementations with protobuf support.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Generators that support value comparison include cached bits, bytes and Gaussian samples.
    /// Sorted collections order comparable generators by type before comparing their state.
    /// Drawing changes this state. Keep a generator unchanged while it is a set member or dictionary key.
    /// </para>
    /// <para>
    /// On managed runtimes with reflection, <see cref="DataContractSerializer"/> preserves the
    /// concrete generator and its cached draws. Older empty XML elements contain no replay state
    /// and throw <see cref="SerializationException"/> on read.
    /// </para>
    /// <para>
    /// Polymorphic serialization needs each subtype to carry a stable field number. WallstopProto
    /// takes that number from <see cref="WProtoSubtypeAttribute"/> on the generator itself, so a new
    /// PRNG does not edit this file. protobuf-net has no subtype-side equivalent, so its
    /// [ProtoInclude] list below still lives here until the protobuf-net fallback is retired.
    /// </para>
    /// <para>
    /// Adding a new PRNG: implement <see cref="IRandom"/>, derive from <see cref="AbstractRandom"/>,
    /// and put [WProtoSubtype(typeof(AbstractRandom))] on your type. You do not pick the number --
    /// Tools &gt; Wallstop Studios &gt; Unity Helpers &gt; Assign WallstopProto Subtype Tags writes it into
    /// the assembly's committed manifest, takes the smallest free one, and retires it if the type is
    /// removed, so adding and removing generators never disturbs a published number. Writing the
    /// number yourself is still supported; the build fails with WPROTO039 if two claim one number.
    /// Never renumber a tag once published: a payload resolves the generator by that number alone.
    /// </para>
    /// <example>
    /// <code>
    /// // 1) Implement your generator, declaring its own place in the hierarchy
    /// [ProtoContract]
    /// [WProtoContract]
    /// [WProtoSubtype(typeof(AbstractRandom))]
    /// public sealed partial class MyCustomRandom : AbstractRandom { /* state + [WProtoMember]s... */ }
    ///
    /// // 2) Run Assign WallstopProto Subtype Tags and commit the manifest it writes
    ///
    /// // 3) Add the matching [ProtoInclude(&lt;that number&gt;, typeof(MyCustomRandom))] below,
    /// //    for protobuf-net only
    ///
    /// // 4) Use AbstractRandom as your declared type for seamless polymorphism
    /// [WProtoContract]
    /// partial class RNGHolder { [WProtoMember(1)] public AbstractRandom rng; }
    /// </code>
    /// </example>
    /// <para>
    /// Interfaces: protobuf-net cannot infer a concrete type when deserializing to an interface such as
    /// <see cref="IRandom"/>. You can still serialize an IRandom value (we use the runtime type), but for
    /// deserialization you must either:
    /// </para>
    /// <list type="bullet">
    /// <item><description>Declare the field/property as AbstractRandom (recommended), or</description></item>
    /// <item><description>Call Serializer.RegisterProtobufRoot&lt;IRandom, SomeConcreteRandom&gt;() at startup and
    /// then use Serializer.ProtoDeserialize&lt;IRandom&gt;.</description></item>
    /// </list>
    /// </remarks>
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    // protobuf-net requires subtype declarations on the base; keep their tags aligned with WProtoSubtype.
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(100, typeof(DotNetRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(101, typeof(PcgRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(102, typeof(XorShiftRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(103, typeof(WyRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(104, typeof(XoroShiroRandom))]
#endif
#if UNITY_5_3_OR_NEWER
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(105, typeof(UnityRandom))]
#endif
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(106, typeof(SystemRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(107, typeof(LinearCongruentialGenerator))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(108, typeof(SquirrelRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(109, typeof(RomuDuo))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(110, typeof(SplitMix64))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(111, typeof(IllusionFlow))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(112, typeof(FlurryBurstRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(113, typeof(PhotonSpinRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(114, typeof(StormDropRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(115, typeof(BlastCircuitRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(116, typeof(WaveSplatRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(117, typeof(WDoomRandom))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(118, typeof(Xoshiro128StarStar))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(119, typeof(Xoshiro256StarStar))]
#endif
#if !WALLSTOP_PROTO_ONLY
    [ProtoInclude(120, typeof(Sfc64Random))]
    [ProtoInclude(121, typeof(Philox4x32))]
#endif
    public abstract partial class AbstractRandom : IRandom
    {
        protected const float MagicFloat = 5.960465E-008F;
        private const ulong LongBias = 1UL << 63;
        private const int MaxRejectionAttempts32 = 1 << 16;
        private const int MaxRejectionAttempts64 = 1 << 20;
        private const int MaxGaussianAttempts = 1 << 20;
        private const int GuidByteCount = 16;
        private const int MaxDoubleBitAttempts = 1 << 20;

        /// <summary>The complete state needed to resume the sequence.</summary>
        /// <remarks>
        /// Fast JSON skips read-only properties. Put <c>[JsonIgnore(Condition = JsonIgnoreCondition.Never)]</c>
        /// on the override in your own generator so that fast JSON saves its state.
        /// </remarks>
        public abstract RandomState InternalState { get; }

        // Mono can round a decimal Gaussian to a neighboring double when reading XML.
        [DataMember(IsRequired = true)]
        [JsonIgnore]
        private long? CachedGaussianBits
        {
            get =>
                _cachedGaussian.HasValue
                    ? BitConverter.DoubleToInt64Bits(_cachedGaussian.Value)
                    : null;
            set =>
                _cachedGaussian = value.HasValue
                    ? BitConverter.Int64BitsToDouble(value.Value)
                    : null;
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(1)]
#endif
        [WProtoMember(1)]
        protected double? _cachedGaussian;

        // Serialize bit and byte reservoirs to preserve exact stream continuation.
        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(2)]
#endif
        [WProtoMember(2)]
        protected uint _bitBuffer;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(3)]
#endif
        [WProtoMember(3)]
        protected int _bitCount;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(4)]
#endif
        [WProtoMember(4)]
        protected uint _byteBuffer;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(5)]
#endif
        [WProtoMember(5)]
        protected int _byteCount;

        // SkipConstructor bypasses buffer initialization; the root callback must repair it.
        private byte[] _guidBytes;

        protected AbstractRandom()
        {
            _guidBytes = new byte[GuidByteCount];
        }

        /// <summary>Copies pending bits, bytes and Gaussian samples into an independent generator.</summary>
        /// <param name="source">The generator whose pending draws to copy.</param>
        /// <remarks>The derived constructor must also copy its own state and mutable buffers.</remarks>
        /// <exception cref="ArgumentNullException">The source is null.</exception>
        protected AbstractRandom(AbstractRandom source)
            : this()
        {
            if (source == null)
            {
                throw new ArgumentNullException(nameof(source));
            }

            _cachedGaussian = source._cachedGaussian;
            _bitBuffer = source._bitBuffer;
            _bitCount = source._bitCount;
            _byteBuffer = source._byteBuffer;
            _byteCount = source._byteCount;
        }

        public static void SetUuidV4Bits(byte[] bytes)
        {
            if (bytes == null || bytes.Length < GuidByteCount)
            {
                throw new ArgumentException(
                    "UUID buffer must contain at least 16 bytes.",
                    nameof(bytes)
                );
            }

            // Version bits live in byte 7 (second byte of the time_hi_and_version field).
            byte versionByte = bytes[7];
            versionByte &= 0x0F;
            versionByte |= 0x40;
            bytes[7] = versionByte;

            // Variant bits live in byte 8 (clock_seq_hi_and_reserved).
            byte variantByte = bytes[8];
            variantByte &= 0x3F;
            variantByte |= 0x80;
            bytes[8] = variantByte;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected internal static uint RotateLeft(uint value, int count)
        {
            return (value << count) | (value >> (32 - count));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected internal static uint Mix32(ref ulong state)
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                return (uint)RandomSeeds.Mix64(state);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong ComposeUlong(uint upper, uint lower)
        {
            return ((ulong)upper << 32) | lower;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static double ComposeDouble(ulong sample)
        {
            const double scale = 1.0 / 9007199254740992.0;
            return (sample >> 11) * scale;
        }

        internal static int CompareGenerator<T>(T generator, object obj)
            where T : AbstractRandom, IComparable<T>
        {
            if (obj is T other)
            {
                return generator.CompareTo(other);
            }

            return GeneratorOrder(generator).CompareTo(GeneratorOrder(obj));
        }

        // Keep null and unsupported types below every comparable generator.
        private static int GeneratorOrder(object generator)
        {
            return generator switch
            {
                FlurryBurstRandom => 1,
                PcgRandom => 2,
                PhotonSpinRandom => 3,
                RomuDuo => 4,
                Sfc64Random => 5,
                SplitMix64 => 6,
                StormDropRandom => 7,
                WDoomRandom => 8,
                XoroShiroRandom => 9,
                Xoshiro128StarStar => 10,
                Xoshiro256StarStar => 11,
                _ => 0,
            };
        }

        private static uint ToOrderedFloat(float value)
        {
            uint bits = unchecked((uint)BitConverter.SingleToInt32Bits(value));
            const uint signBit = 1u << 31;
            return (bits & signBit) != 0 ? ~bits : bits | signBit;
        }

        private static void EnsureEnumHasAvailableValues<T>(
            ReadOnlySpan<T> enumValues,
            ReadOnlySpan<T> exclusions
        )
            where T : unmanaged, Enum
        {
            if (enumValues.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Enum {typeof(T).Name} does not define any values."
                );
            }

            if (exclusions.IsEmpty)
            {
                return;
            }

            int enumCount = enumValues.Length;
            const int StackThreshold = 8;

            if (exclusions.Length <= StackThreshold)
            {
                Span<T> unique = stackalloc T[StackThreshold];
                int uniqueCount = 0;

                foreach (T exclusion in exclusions)
                {
                    if (!SpanContains(enumValues, exclusion))
                    {
                        continue;
                    }

                    bool seen = false;
                    for (int i = 0; i < uniqueCount; ++i)
                    {
                        if (EqualityComparer<T>.Default.Equals(unique[i], exclusion))
                        {
                            seen = true;
                            break;
                        }
                    }

                    if (seen)
                    {
                        continue;
                    }

                    unique[uniqueCount++] = exclusion;
                    if (enumCount <= uniqueCount)
                    {
                        ThrowAllEnumValuesExcluded<T>(enumCount);
                    }
                }

                return;
            }

            using PooledResource<HashSet<T>> pooledSet = Buffers<T>.HashSet.Get(out HashSet<T> set);
            foreach (T exclusion in exclusions)
            {
                if (!SpanContains(enumValues, exclusion))
                {
                    continue;
                }

                set.Add(exclusion);
                if (enumCount <= set.Count)
                {
                    ThrowAllEnumValuesExcluded<T>(enumCount);
                }
            }
        }

        private static void EnsureEnumHasAvailableValues<T>(
            ReadOnlySpan<T> enumValues,
            HashSet<T> exclusions
        )
            where T : struct, Enum
        {
            if (enumValues.Length == 0)
            {
                exclusions.Clear();
                throw new InvalidOperationException(
                    $"Enum {typeof(T).Name} does not define any values."
                );
            }

            if (exclusions.Count == 0)
            {
                return;
            }

            int excludedCount = 0;
            foreach (T value in enumValues)
            {
                if (exclusions.Contains(value))
                {
                    ++excludedCount;
                }
            }

            if (enumValues.Length <= excludedCount)
            {
                exclusions.Clear();
                ThrowAllEnumValuesExcluded<T>(enumValues.Length);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool SpanContains<T>(ReadOnlySpan<T> span, T value)
        {
            foreach (T element in span)
            {
                if (EqualityComparer<T>.Default.Equals(element, value))
                {
                    return true;
                }
            }

            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PopulateAllowedValues<T>(
            ReadOnlySpan<T> enumValues,
            ReadOnlySpan<T> exclusions,
            Span<T> destination
        )
            where T : unmanaged, Enum
        {
            int count = 0;
            foreach (T value in enumValues)
            {
                if (!SpanContains(exclusions, value))
                {
                    destination[count++] = value;
                }
            }

            return count;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static int PopulateAllowedValues<T>(
            ReadOnlySpan<T> enumValues,
            HashSet<T> exclusions,
            Span<T> destination
        )
            where T : unmanaged, Enum
        {
            int count = 0;
            foreach (T value in enumValues)
            {
                if (!exclusions.Contains(value))
                {
                    destination[count++] = value;
                }
            }

            return count;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ThrowAllEnumValuesExcluded<T>(int enumCount)
            where T : struct, Enum
        {
            throw new InvalidOperationException(
                $"Cannot select a value from enum {typeof(T).Name} because all {enumCount} defined values are excluded."
            );
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong BiasLong(long value)
        {
            return unchecked((ulong)value + LongBias);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static long UnbiasLong(ulong value)
        {
            return unchecked((long)(value - LongBias));
        }

        /// <summary>
        /// The high 64 bits of the 128-bit product, by schoolbook decomposition.
        /// </summary>
        /// <param name="x">First factor.</param>
        /// <param name="y">Second factor.</param>
        /// <returns>The product's high half.</returns>
        /// <remarks>
        /// A BMI2 wide-multiply branch lived here behind <c>NET7_0_OR_GREATER</c>, which no Unity player
        /// defines, so it never ran
        /// (<see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/637">#637</see>).
        /// </remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong MulHi64(ulong x, ulong y)
        {
            ulong x0 = (uint)x;
            ulong x1 = x >> 32;
            ulong y0 = (uint)y;
            ulong y1 = y >> 32;

            ulong p11 = x1 * y1;
            ulong p01 = x0 * y1;
            ulong p10 = x1 * y0;
            ulong p00 = x0 * y0;

            ulong middle = p10 + (p00 >> 32) + (uint)p01;
            ulong hi = p11 + (middle >> 32) + (p01 >> 32);
            return hi;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong ToOrderedDouble(double value)
        {
            if (double.IsNaN(value))
            {
                throw new ArgumentException(
                    "NaN is not a valid bound for random sampling.",
                    nameof(value)
                );
            }

            ulong bits = unchecked((ulong)BitConverter.DoubleToInt64Bits(value));
            const ulong signBit = 1UL << 63;
            return (bits & signBit) != 0 ? ~bits : bits | signBit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static double FromOrderedDouble(ulong value)
        {
            const ulong signBit = 1UL << 63;
            ulong bits = (value & signBit) != 0 ? value & ~signBit : ~value;
            return BitConverter.Int64BitsToDouble(unchecked((long)bits));
        }

        /// <summary>Samples a non-negative integer below int.MaxValue.</summary>
        /// <remarks>Exhausted rejection returns zero.</remarks>
        public virtual int Next()
        {
            unchecked
            {
                // Masking includes int.MaxValue, which the signed API excludes; reject that one value.
                int attempts = 0;
                while (true)
                {
                    int value = (int)NextUint() & int.MaxValue;
                    if (value < int.MaxValue)
                    {
                        return value;
                    }

                    if (MaxRejectionAttempts32 < ++attempts)
                    {
                        return 0;
                    }
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Next(int max)
        {
            if (max <= 0)
            {
                throw new ArgumentException($"Max {max} cannot be less-than or equal-to 0");
            }

            return unchecked((int)NextUint(unchecked((uint)max)));
        }

        public int Next(int min, int max)
        {
            if (max <= min)
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to max {max}"
                );
            }

            uint range = (uint)(max - min);
            if (range == 0)
            {
                return unchecked((int)NextUint());
            }

            return unchecked((int)(min + NextUint(range)));
        }

        public abstract uint NextUint();

        /// <summary>Samples an unsigned integer below the exclusive upper bound.</summary>
        /// <remarks>Exhausted rejection returns a bounded fallback; use the Try overload to detect failure.</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public uint NextUint(uint max)
        {
            if (max == 0)
            {
                throw new ArgumentException("Max cannot be zero");
            }

            return SampleUintBelow(max, out _);
        }

        /// <summary>Samples an unsigned integer in the half-open range.</summary>
        /// <remarks>Exhausted rejection returns a bounded fallback; use the Try overload to detect failure.</remarks>
        public uint NextUint(uint min, uint max)
        {
            if (max <= min)
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to max {max}"
                );
            }

            return min + NextUint(max - min);
        }

        /// <summary>
        /// Samples <c>[0, max)</c> and reports whether the result is unbiased.
        /// </summary>
        /// <param name="max">Exclusive upper bound.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns>
        /// <c>false</c> for a zero bound, and <c>false</c> rather than a biased answer when the
        /// source rejected every draw the internal cap allows.
        /// </returns>
        public bool TryNextUint(uint max, out uint value)
        {
            if (max == 0)
            {
                value = default;
                return false;
            }

            uint sample = SampleUintBelow(max, out bool unbiased);
            if (!unbiased)
            {
                value = default;
                return false;
            }

            value = sample;
            return true;
        }

        /// <summary>
        /// Samples <c>[min, max)</c> and reports whether the result is unbiased.
        /// </summary>
        /// <param name="min">Inclusive lower bound.</param>
        /// <param name="max">Exclusive upper bound.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns><c>false</c> for an empty range or an exhausted source.</returns>
        public bool TryNextUint(uint min, uint max, out uint value)
        {
            if (max <= min)
            {
                value = default;
                return false;
            }

            if (TryNextUint(max - min, out uint offset))
            {
                value = min + offset;
                return true;
            }

            value = default;
            return false;
        }

        public short NextShort()
        {
            return NextShort(short.MaxValue);
        }

        public short NextShort(short max)
        {
            return NextShort(0, max);
        }

        public short NextShort(short min, short max)
        {
            return unchecked((short)Next(min, max));
        }

        public byte NextByte()
        {
            if (_byteCount == 0)
            {
                _byteBuffer = NextUint();
                _byteCount = 4;
            }
            byte b = (byte)_byteBuffer;
            _byteBuffer >>= 8;
            _byteCount--;
            return b;
        }

        public byte NextByte(byte max)
        {
            return NextByte(0, max);
        }

        public byte NextByte(byte min, byte max)
        {
            return unchecked((byte)Next(min, max));
        }

        /// <summary>Samples a non-negative integer below long.MaxValue.</summary>
        /// <remarks>Exhausted rejection returns zero.</remarks>
        public long NextLong()
        {
            unchecked
            {
                // Use the generator override for one 64-bit draw, then reject the excluded signed maximum.
                int attempts = 0;
                while (true)
                {
                    long value = (long)(NextUlong() & 0x7FFFFFFFFFFFFFFF);
                    if (value < long.MaxValue)
                    {
                        return value;
                    }

                    if (MaxRejectionAttempts64 < ++attempts)
                    {
                        return 0;
                    }
                }
            }
        }

        public long NextLong(long max)
        {
            if (max <= 0)
            {
                throw new ArgumentException($"Max {max} cannot be less-than or equal-to 0");
            }

            return unchecked((long)NextUlong(unchecked((ulong)max)));
        }

        public long NextLong(long min, long max)
        {
            if (max <= min)
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to Max {max}"
                );
            }

            ulong biasedMin = BiasLong(min);
            ulong biasedMax = BiasLong(max);
            ulong range = biasedMax - biasedMin;

            ulong sample = NextUlong(range);
            ulong biasedResult = biasedMin + sample;
            return UnbiasLong(biasedResult);
        }

        public virtual ulong NextUlong()
        {
            uint upper = NextUint();
            uint lower = NextUint();
            return ((ulong)upper << 32) | lower;
        }

        /// <summary>Samples an unsigned long below the exclusive upper bound.</summary>
        /// <remarks>Exhausted rejection returns a bounded fallback; use the Try overload to detect failure.</remarks>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public ulong NextUlong(ulong max)
        {
            if (max == 0)
            {
                throw new ArgumentException("Max cannot be zero");
            }

            return SampleUlongBelow(max, out _);
        }

        /// <summary>Samples an unsigned long in the half-open range.</summary>
        /// <remarks>Exhausted rejection returns a bounded fallback; use the Try overload to detect failure.</remarks>
        public ulong NextUlong(ulong min, ulong max)
        {
            if (max <= min)
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to max {max}"
                );
            }

            return NextUlong(max - min) + min;
        }

        /// <summary>
        /// Samples <c>[0, max)</c> and reports whether the result is unbiased.
        /// </summary>
        /// <param name="max">Exclusive upper bound.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns>
        /// <c>false</c> for a zero bound, and <c>false</c> rather than a biased answer when the
        /// source rejected every draw the internal cap allows.
        /// </returns>
        public bool TryNextUlong(ulong max, out ulong value)
        {
            if (max == 0)
            {
                value = default;
                return false;
            }

            ulong sample = SampleUlongBelow(max, out bool unbiased);
            if (!unbiased)
            {
                value = default;
                return false;
            }

            value = sample;
            return true;
        }

        /// <summary>
        /// Samples <c>[min, max)</c> and reports whether the result is unbiased.
        /// </summary>
        /// <param name="min">Inclusive lower bound.</param>
        /// <param name="max">Exclusive upper bound.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns><c>false</c> for an empty range or an exhausted source.</returns>
        public bool TryNextUlong(ulong min, ulong max, out ulong value)
        {
            if (max <= min)
            {
                value = default;
                return false;
            }

            if (TryNextUlong(max - min, out ulong offset))
            {
                value = min + offset;
                return true;
            }

            value = default;
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual bool NextBool()
        {
            if (_bitCount == 0)
            {
                _bitBuffer = NextUint();
                _bitCount = 32;
            }
            bool bit = (_bitBuffer & 1u) == 0;
            _bitBuffer >>= 1;
            _bitCount--;
            return bit;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual void NextBytes(byte[] buffer)
        {
            if (buffer == null)
            {
                throw new ArgumentNullException(nameof(buffer));
            }
            NextBytes(buffer.AsSpan());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual void NextBytes(Span<byte> buffer)
        {
            int i = 0;
            int len = buffer.Length;

            for (; i <= len - 16; i += 16)
            {
                uint r0 = NextUint();
                uint r1 = NextUint();
                uint r2 = NextUint();
                uint r3 = NextUint();

                buffer[i + 0] = (byte)r0;
                buffer[i + 1] = (byte)(r0 >> 8);
                buffer[i + 2] = (byte)(r0 >> 16);
                buffer[i + 3] = (byte)(r0 >> 24);

                buffer[i + 4] = (byte)r1;
                buffer[i + 5] = (byte)(r1 >> 8);
                buffer[i + 6] = (byte)(r1 >> 16);
                buffer[i + 7] = (byte)(r1 >> 24);

                buffer[i + 8] = (byte)r2;
                buffer[i + 9] = (byte)(r2 >> 8);
                buffer[i + 10] = (byte)(r2 >> 16);
                buffer[i + 11] = (byte)(r2 >> 24);

                buffer[i + 12] = (byte)r3;
                buffer[i + 13] = (byte)(r3 >> 8);
                buffer[i + 14] = (byte)(r3 >> 16);
                buffer[i + 15] = (byte)(r3 >> 24);
            }

            for (; i <= len - 4; i += 4)
            {
                uint r = NextUint();
                buffer[i + 0] = (byte)r;
                buffer[i + 1] = (byte)(r >> 8);
                buffer[i + 2] = (byte)(r >> 16);
                buffer[i + 3] = (byte)(r >> 24);
            }

            if (i < len)
            {
                uint r = NextUint();
                int j = 0;
                for (; i < len; ++i, ++j)
                {
                    buffer[i] = (byte)(r >> (j * 8));
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual double NextDouble()
        {
            // 53 random bits from a 64-bit sample
            const double scale = 1.0 / 9007199254740992.0;
            ulong combined = NextUlong() >> 11;
            return combined * scale;
        }

        /// <summary>
        /// Draws from a nonempty range, rejecting NaN bounds before drawing.
        /// </summary>
        /// <remarks>
        /// A positive-infinity bound samples finite bit patterns. Exhausted rejection returns zero.
        /// </remarks>
        public double NextDouble(double max)
        {
            if (!(0d < max))
            {
                throw new ArgumentException($"Max {max} cannot be less-than or equal-to 0");
            }

            return double.IsPositiveInfinity(max)
                ? NextDoubleWithInfiniteRange(0d, max)
                : WallMath.BoundedDouble(max, NextDouble() * max);
        }

        /// <summary>
        /// Draws from a nonempty range, rejecting NaN bounds before drawing.
        /// </summary>
        /// <remarks>
        /// When negative infinity is the only representable value below the upper bound, returns it without drawing.
        /// Infinite ranges ending at either sign of zero exclude both zero encodings.
        /// Exhausted rejection returns the lowest finite value in range.
        /// </remarks>
        public double NextDouble(double min, double max)
        {
            if (!(min < max))
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to max {max}"
                );
            }

            double range = max - min;
            if (double.IsInfinity(range))
            {
                return NextDoubleWithInfiniteRange(min, max);
            }

            // A scale or offset can round a draw below one onto the excluded endpoint.
            return WallMath.BoundedDouble(max, min + NextDouble() * range);
        }

        /// <summary>
        /// Samples <c>[min, max)</c> and reports whether the result is a genuine draw.
        /// </summary>
        /// <param name="min">Inclusive lower bound; must be finite or negative infinity.</param>
        /// <param name="max">Exclusive upper bound; must be finite or positive infinity. Either sign of zero excludes both zero encodings.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns>
        /// <c>false</c> for a NaN bound, an empty range, a rounded result outside the half-open range,
        /// no finite candidate, or exhausted rejection, including inside its bounded integer sampler.
        /// </returns>
        public bool TryNextDouble(double min, double max, out double value)
        {
            if (double.IsNaN(min) || double.IsNaN(max) || max <= min)
            {
                value = default;
                return false;
            }

            double range = max - min;
            if (double.IsInfinity(range))
            {
                if (!TrySampleDoubleWithInfiniteRange(min, max, out double wide))
                {
                    value = default;
                    return false;
                }

                value = wide;
                return true;
            }

            double candidate = min + NextDouble() * range;
            if (!(min <= candidate && candidate < max))
            {
                value = default;
                return false;
            }

            value = candidate;
            return true;
        }

        /// <summary>Samples a normal deviate with the requested mean and standard deviation.</summary>
        /// <remarks>Exhausted rejection returns the mean without caching a partner; TryNextGaussian reports failure.</remarks>
        public double NextGaussian(double mean = 0, double stdDev = 1)
        {
            return mean + NextGaussianInternal() * stdDev;
        }

        /// <summary>
        /// Samples a normal deviate and reports whether the result is a genuine draw.
        /// </summary>
        /// <param name="mean">Distribution mean; must be finite.</param>
        /// <param name="stdDev">Distribution standard deviation; must be finite and non-negative.</param>
        /// <param name="value">The sample, or <c>default</c> when this returns <c>false</c>.</param>
        /// <returns>
        /// <c>false</c> for invalid parameters, a non-finite transformed result, or exhausted
        /// rejection; a failed request never reports an approximately-normal substitute as success.
        /// </returns>
        public bool TryNextGaussian(double mean, double stdDev, out double value)
        {
            bool finiteParameters =
                !double.IsNaN(mean)
                && !double.IsInfinity(mean)
                && !double.IsNaN(stdDev)
                && !double.IsInfinity(stdDev)
                && 0 <= stdDev;
            if (!finiteParameters)
            {
                value = default;
                return false;
            }

            if (!TrySampleGaussian(out double deviate))
            {
                value = default;
                return false;
            }

            double candidate = mean + deviate * stdDev;
            if (double.IsNaN(candidate) || double.IsInfinity(candidate))
            {
                value = default;
                return false;
            }

            value = candidate;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public virtual float NextFloat()
        {
            return (NextUint() >> 8) * (1f / (1 << 24));
        }

        /// <summary>
        /// Draws from a nonempty range, rejecting NaN bounds before drawing.
        /// </summary>
        /// <remarks>A positive-infinity bound samples finite float bit patterns through the bounded integer sampler.</remarks>
        public float NextFloat(float max)
        {
            if (!(0f < max))
            {
                throw new ArgumentException($"{max} cannot be less-than or equal-to 0");
            }

            return float.IsPositiveInfinity(max)
                ? NextFloatWithInfiniteBound(0f, max)
                : WallMath.BoundedFloat(max, NextFloat() * max);
        }

        /// <summary>
        /// Draws from a nonempty range, rejecting NaN bounds before drawing.
        /// </summary>
        /// <remarks>
        /// Infinite bounds sample finite float bit patterns through the bounded integer sampler.
        /// When negative infinity is the only representable value in the range, returns it without drawing.
        /// Infinite ranges ending at either sign of zero exclude both zero encodings.
        /// </remarks>
        public float NextFloat(float min, float max)
        {
            if (!(min < max))
            {
                throw new ArgumentException(
                    $"Min {min} cannot be larger-than or equal-to max {max}"
                );
            }

            if (float.IsInfinity(min) || float.IsInfinity(max))
            {
                return NextFloatWithInfiniteBound(min, max);
            }

            float range = max - min;
            // Round only the final answer back into range, including after narrowing a wide draw.
            float value = float.IsInfinity(range)
                ? (float)NextDouble(min, max)
                : min + NextFloat() * range;
            return WallMath.BoundedFloat(max, value);
        }

        public T NextOf<T>(IEnumerable<T> enumerable)
        {
            if (enumerable is null)
            {
                throw new ArgumentNullException(nameof(enumerable));
            }

            return enumerable switch
            {
                IReadOnlyList<T> list => NextOf(list),
                IReadOnlyCollection<T> collection => NextOf(collection),
                _ => NextFromEnumerable(enumerable),
            };
        }

        public T NextOf<T>(IReadOnlyCollection<T> collection)
        {
            if (collection is not { Count: > 0 })
            {
                throw new ArgumentException("Collection cannot be empty");
            }

            if (collection is IReadOnlyList<T> list)
            {
                return RandomOf(list);
            }
            int index = Next(collection.Count);

            switch (collection)
            {
                case HashSet<T> hashSet:
                {
                    int i = 0;
                    foreach (T element in hashSet)
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }
                    throw new ArgumentException(nameof(collection));
                }
                case SortedSet<T> sortedSet:
                {
                    int i = 0;
                    foreach (T element in sortedSet)
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }

                    throw new ArgumentException(nameof(collection));
                }
                case LinkedList<T> linkedList:
                {
                    int i = 0;
                    foreach (T element in linkedList)
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }

                    throw new ArgumentException(nameof(collection));
                }
                case Queue<T> queue:
                {
                    int i = 0;
                    foreach (T element in queue)
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }

                    throw new ArgumentException(nameof(collection));
                }
                case Stack<T> stack:
                {
                    int i = 0;
                    foreach (T element in stack)
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }

                    throw new ArgumentException(nameof(collection));
                }
                default:
                {
                    int i = 0;
                    foreach (T element in collection.AsValueEnumerableRequired())
                    {
                        if (index == i++)
                        {
                            return element;
                        }
                    }
                    throw new ArgumentException(nameof(collection));
                }
            }
        }

        public T NextOf<T>(IReadOnlyList<T> list)
        {
            if (list is not { Count: > 0 })
            {
                throw new ArgumentException("Collection cannot be empty", nameof(list));
            }

            // For very small lists, direct element rejection avoids repeated bounded-sampling work.
            return RandomOf(list);
        }

        public T NextOfParams<T>(params T[] elements)
        {
            if (elements.Length == 0)
            {
                throw new ArgumentException(nameof(elements));
            }

            return RandomOf(elements);
        }

        public T NextEnum<T>()
            where T : unmanaged, Enum
        {
            ReadOnlySpan<T> enumValues = EnumValues<T>.Values;
            if (enumValues.Length == 0)
            {
                throw new InvalidOperationException(
                    $"Enum {typeof(T).Name} does not define any values."
                );
            }

            return RandomOf(enumValues);
        }

        public T NextEnumExcept<T>(T exception1)
            where T : unmanaged, Enum
        {
            Span<T> exclusions = stackalloc T[1];
            exclusions[0] = exception1;
            return NextEnumExceptInternal<T>(exclusions);
        }

        public T NextEnumExcept<T>(T exception1, T exception2)
            where T : unmanaged, Enum
        {
            Span<T> exclusions = stackalloc T[2];
            exclusions[0] = exception1;
            exclusions[1] = exception2;
            return NextEnumExceptInternal<T>(exclusions);
        }

        public T NextEnumExcept<T>(T exception1, T exception2, T exception3)
            where T : unmanaged, Enum
        {
            Span<T> exclusions = stackalloc T[3];
            exclusions[0] = exception1;
            exclusions[1] = exception2;
            exclusions[2] = exception3;
            return NextEnumExceptInternal<T>(exclusions);
        }

        public T NextEnumExcept<T>(T exception1, T exception2, T exception3, T exception4)
            where T : unmanaged, Enum
        {
            Span<T> exclusions = stackalloc T[4];
            exclusions[0] = exception1;
            exclusions[1] = exception2;
            exclusions[2] = exception3;
            exclusions[3] = exception4;
            return NextEnumExceptInternal<T>(exclusions);
        }

        public T NextEnumExcept<T>(
            T exception1,
            T exception2,
            T exception3,
            T exception4,
            params T[] exceptions
        )
            where T : unmanaged, Enum
        {
            ReadOnlySpan<T> enumValues = EnumValues<T>.Values;

            using PooledResource<HashSet<T>> bufferResource = Buffers<T>.HashSet.Get(
                out HashSet<T> set
            );
            set.Add(exception1);
            set.Add(exception2);
            set.Add(exception3);
            set.Add(exception4);
            foreach (T exception in exceptions)
            {
                set.Add(exception);
            }

            EnsureEnumHasAvailableValues(enumValues, set);

            return SelectEnumValue(enumValues, set);
        }

        public Guid NextGuid()
        {
            return new Guid(GenerateGuidBytes());
        }

        public WGuid NextWGuid()
        {
            return new WGuid(GenerateGuidBytes());
        }

#if UNITY_5_3_OR_NEWER
        /// <summary>
        /// Fills a noise map using positive finite parameters and a finite base offset.
        /// </summary>
        public float[,] NextNoiseMap(
            float[,] noiseMap,
            PerlinNoise noise = null,
            float scale = 2.5f,
            int octaves = 8,
            float persistence = 0.5f,
            float lacunarity = 2f,
            Vector2 baseOffset = default,
            float octaveOffsetRange = 100000f,
            bool normalize = true
        )
        {
            if (noiseMap is null)
            {
                throw new ArgumentNullException(nameof(noiseMap));
            }

            if (!(0f < scale && scale <= float.MaxValue))
            {
                throw new ArgumentException(nameof(scale));
            }

            if (octaves < 1)
            {
                throw new ArgumentException(nameof(octaves));
            }

            if (!(0f < persistence && persistence <= float.MaxValue))
            {
                throw new ArgumentException(nameof(persistence));
            }

            if (!(0f < lacunarity && lacunarity <= float.MaxValue))
            {
                throw new ArgumentException(nameof(lacunarity));
            }

            if (!(0f < octaveOffsetRange && octaveOffsetRange <= float.MaxValue))
            {
                throw new ArgumentException(nameof(octaveOffsetRange));
            }

            if (!WallMath.IsFinite(baseOffset))
            {
                throw new ArgumentException(nameof(baseOffset));
            }

            noise ??= PerlinNoise.Instance;

            int width = noiseMap.GetLength(0);
            int height = noiseMap.GetLength(1);
            using PooledArray<Vector2> octaveOffsetBuffer = SystemArrayPool<Vector2>.Get(
                octaves,
                out Vector2[] octaveOffsets
            );
            for (int i = 0; i < octaves; ++i)
            {
                float offsetX = NextFloat(-octaveOffsetRange, octaveOffsetRange);
                float offsetY = NextFloat(-octaveOffsetRange, octaveOffsetRange);
                octaveOffsets[i] = new Vector2(offsetX, offsetY);
            }

            float maxNoiseHeight = float.MinValue;
            float minNoiseHeight = float.MaxValue;

            float halfWidth = width / 2f;
            float halfHeight = height / 2f;

            for (int x = 0; x < width; ++x)
            {
                for (int y = 0; y < height; ++y)
                {
                    float amplitude = 1;
                    float frequency = 1;
                    float noiseHeight = 0;
                    for (int i = 0; i < octaves; ++i)
                    {
                        float sampleX =
                            (x - halfWidth) / scale * frequency + octaveOffsets[i].x + baseOffset.x;
                        float sampleY =
                            (y - halfHeight) / scale * frequency
                            + octaveOffsets[i].y
                            + baseOffset.y;

                        float perlinValue = noise.Noise(sampleX, sampleY) * 2 - 1;
                        noiseHeight += perlinValue * amplitude;
                        amplitude *= persistence;
                        frequency *= lacunarity;
                    }

                    if (maxNoiseHeight < noiseHeight)
                    {
                        maxNoiseHeight = noiseHeight;
                    }
                    else if (noiseHeight < minNoiseHeight)
                    {
                        minNoiseHeight = noiseHeight;
                    }

                    noiseMap[x, y] = noiseHeight;
                }
            }

            if (normalize)
            {
                for (int x = 0; x < width; ++x)
                {
                    for (int y = 0; y < height; ++y)
                    {
                        noiseMap[x, y] = Mathf.InverseLerp(
                            minNoiseHeight,
                            maxNoiseHeight,
                            noiseMap[x, y]
                        );
                    }
                }
            }
            return noiseMap;
        }
#endif

        public abstract IRandom Copy();

        /// <summary>
        /// Runs once on the instance a payload was read into, whichever generator it turned out to
        /// be.
        /// </summary>
        /// <remarks>
        /// Declared here rather than on the subtype that needs it, and this is the only placement
        /// every reader agrees on. A reader invokes the callbacks of the type that owns the wire
        /// shape, which is this one: protobuf-net 3.2.56 runs the root's and none of a subtype's,
        /// 2.4.9 runs every level outermost-first, and WallstopProto runs every level
        /// innermost-first. A hook declared on <c>DotNetRandom</c> therefore ran under two readers
        /// out of three -- see WPROTO034, which now says so at the declaration.
        /// </remarks>
        protected virtual void OnAfterDeserialization() { }

        /// <summary>
        /// Runs on the instance being written, whichever generator it turned out to be.
        /// </summary>
        /// <remarks>
        /// The mirror of <see cref="OnAfterDeserialization"/>, and declared here for the same
        /// reason: the root owns the wire shape, so a hook on a subtype runs under some readers and
        /// writers and not others (WPROTO034). A generator whose state is not entirely in its own
        /// fields -- <c>UnityRandom</c>, whose position belongs to the engine -- uses this to
        /// put that state into a member before the member is read.
        /// </remarks>
        protected virtual void OnBeforeSerialization() { }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected RandomState BuildState(
            ulong state1,
            ulong state2 = 0,
            IReadOnlyList<byte> payload = null,
            uint? auxiliaryUintA = null,
            uint? auxiliaryUintB = null
        )
        {
            byte[] payloadCopy = null;
            if (payload != null)
            {
                if (payload is byte[] payloadArray)
                {
                    int length = payloadArray.Length;
                    payloadCopy = new byte[length];
                    Buffer.BlockCopy(payloadArray, 0, payloadCopy, 0, length);
                }
                else
                {
                    int count = payload.Count;
                    payloadCopy = new byte[count];
                    for (int i = 0; i < count; ++i)
                    {
                        payloadCopy[i] = payload[i];
                    }
                }
            }

            return CreateSnapshot(state1, state2, payloadCopy);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        protected void RestoreCommonState(RandomState state)
        {
            _cachedGaussian = state.Gaussian;
            _bitBuffer = state.BitBuffer;
            _bitCount = state.BitCount;
            _byteBuffer = state.ByteBuffer;
            _byteCount = state.ByteCount;
            RepairCommonState();
        }

        protected double NextDoubleWithInfiniteRange(double min, double max)
        {
            if (ToOrderedDouble(max) <= ToOrderedDouble(min))
            {
                throw new ArgumentException(
                    $"Invalid range [{min}, {max}) for infinite-range sampling."
                );
            }

            if (double.IsNegativeInfinity(min) && ToOrderedDouble(max) - ToOrderedDouble(min) == 1)
            {
                return min;
            }
            if (!TrySampleDoubleWithInfiniteRange(min, max, out double value))
            {
                return double.IsNegativeInfinity(min) ? double.MinValue : min;
            }
            return value;
        }

        protected double NextDoubleFullRange()
        {
            const ulong exponentMask = 0x7FF0000000000000;
            ulong randomBits;
            int attempts = 0;
            do
            {
                randomBits = NextUlong();
                if (
                    MaxDoubleBitAttempts < ++attempts
                    && (randomBits & exponentMask) == exponentMask
                )
                {
                    randomBits &= 0xBFFFFFFFFFFFFFFFUL;
                    break;
                }
            } while ((randomBits & exponentMask) == exponentMask);

            return BitConverter.Int64BitsToDouble(unchecked((long)randomBits));
        }

        protected T RandomOf<T>(IReadOnlyList<T> values)
        {
            int count = values.Count;
            return count switch
            {
                0 => default,
                1 => values[0],
                2 => NextBool() ? values[0] : values[1],
                _ => values[Next(count)],
            };
        }

        internal int CompareCachedDraws(AbstractRandom other)
        {
            int comparison = _bitCount.CompareTo(other._bitCount);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = _bitBuffer.CompareTo(other._bitBuffer);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = _byteCount.CompareTo(other._byteCount);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = _byteBuffer.CompareTo(other._byteBuffer);
            return comparison != 0
                ? comparison
                : Nullable.Compare(_cachedGaussian, other._cachedGaussian);
        }

        internal int GetCachedDrawsHashCode()
        {
            bool hasGaussian = _cachedGaussian.HasValue;
            double value = _cachedGaussian.GetValueOrDefault();
            double gaussian = RandomState.GaussianHashContribution(hasGaussian, value);
            return Objects.HashCode(
                _bitCount,
                _bitBuffer,
                _byteCount,
                _byteBuffer,
                hasGaussian,
                gaussian
            );
        }

        internal RandomState BuildStateFromSpan(
            ulong state1,
            ulong state2,
            ReadOnlySpan<byte> payload
        )
        {
            return CreateSnapshot(state1, state2, payload.ToArray());
        }

        /*
            A required XML element can still be nil. Reject lost state before any repair
            or engine write, while retaining the established protobuf fallback behavior.
        */
        internal virtual void ValidateDataContractState() { }

        private RandomState CreateSnapshot(ulong state1, ulong state2, byte[] payload)
        {
            return new RandomState(
                state1,
                state2,
                _cachedGaussian,
                payload: payload,
                bitBuffer: _bitBuffer,
                bitCount: _bitCount,
                byteBuffer: _byteBuffer,
                byteCount: _byteCount
            );
        }

        private T RandomOf<T>(ReadOnlySpan<T> values)
        {
            return values.Length switch
            {
                0 => default,
                1 => values[0],
                2 => NextBool() ? values[0] : values[1],
                _ => values[Next(values.Length)],
            };
        }

        [OnSerializing]
        private void OnDataContractSerializing(StreamingContext context)
        {
            OnProtoSerialize();
            ValidateDataContractState();
        }

        [OnDeserialized]
        private void OnDataContractDeserialized(StreamingContext context)
        {
            ValidateDataContractState();
            OnProtoDeserialize();
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoAfterDeserialization]
#endif
        [WProtoAfterDeserialization]
        private void OnProtoDeserialize()
        {
            RepairCommonState();
            OnAfterDeserialization();
        }

#if !WALLSTOP_PROTO_ONLY
        [ProtoBeforeSerialization]
#endif
        [WProtoBeforeSerialization]
        private void OnProtoSerialize()
        {
            OnBeforeSerialization();
        }

        private void RepairCommonState()
        {
            if (_guidBytes == null)
            {
                _guidBytes = new byte[GuidByteCount];
            }

            if (_bitCount < 0 || 32 < _bitCount)
            {
                _bitBuffer = 0;
                _bitCount = 0;
            }

            if (_byteCount < 0 || 4 < _byteCount)
            {
                _byteBuffer = 0;
                _byteCount = 0;
            }
        }

        /// <summary>
        /// Lemire multiply-shift rejection over <c>[0, max)</c>, shared by
        /// <see cref="NextUint(uint)"/> and <see cref="TryNextUint(uint, out uint)"/> so the
        /// arithmetic exists once.
        /// </summary>
        /// <param name="max">Exclusive upper bound; must not be zero.</param>
        /// <param name="unbiased">Whether rejection sampling accepted the returned value.</param>
        /// <returns>The sample, or the last bounded multiply-high result on exhaustion.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private uint SampleUintBelow(uint max, out bool unbiased)
        {
            if ((max & (max - 1)) == 0)
            {
                unbiased = true;
                return NextUint() & (max - 1);
            }

            // Lemire's method (32-bit): take high 32 bits of r*max
            uint r = NextUint();
            ulong m = (ulong)r * max;
            uint lo = (uint)m;
            if (lo < max)
            {
                uint t = unchecked((0u - max) % max);
                int attempts = 0;
                while (lo < t)
                {
                    if (MaxRejectionAttempts32 < ++attempts)
                    {
                        unbiased = false;
                        return (uint)(m >> 32);
                    }
                    r = NextUint();
                    m = (ulong)r * max;
                    lo = (uint)m;
                }
            }

            unbiased = true;
            return (uint)(m >> 32);
        }

        /// <summary>
        /// Lemire multiply-shift rejection over <c>[0, max)</c>, shared by
        /// <see cref="NextUlong(ulong)"/> and <see cref="TryNextUlong(ulong, out ulong)"/> so the
        /// arithmetic exists once.
        /// </summary>
        /// <param name="max">Exclusive upper bound; must not be zero.</param>
        /// <param name="unbiased">Whether rejection sampling accepted the returned value.</param>
        /// <returns>The sample, or the last bounded multiply-high result on exhaustion.</returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong SampleUlongBelow(ulong max, out bool unbiased)
        {
            if ((max & (max - 1)) == 0)
            {
                unbiased = true;
                return NextUlong() & (max - 1);
            }

            /*
                Lemire's method with rejection: use high 64 bits of the 128-bit product,
                retrying when the low bits fall within the threshold region to avoid bias.
            */
            ulong sample = NextUlong();
            ulong productLow = unchecked(sample * max);
            if (productLow < max)
            {
                // A low half above max already exceeds the threshold, so it needs no division.
                ulong threshold = unchecked(0UL - max) % max;
                int attempts = 0;
                while (productLow < threshold)
                {
                    if (MaxRejectionAttempts64 < ++attempts)
                    {
                        unbiased = false;
                        return MulHi64(sample, max);
                    }

                    sample = NextUlong();
                    productLow = unchecked(sample * max);
                }
            }

            unbiased = true;
            return MulHi64(sample, max);
        }

        /// <summary>
        /// Samples an ordered-bit-pattern range whose width overflows a <see cref="double"/>
        /// subtraction, and reports whether the result came from the rejection loop.
        /// </summary>
        /// <param name="min">Inclusive lower bound.</param>
        /// <param name="max">Exclusive upper bound.</param>
        /// <param name="value">The exact sample, or default on failure.</param>
        /// <returns>Whether both rejection layers produced an exact draw.</returns>
        private bool TrySampleDoubleWithInfiniteRange(double min, double max, out double value)
        {
            const ulong orderedNegativeZero = long.MaxValue;
            ulong orderedMin = ToOrderedDouble(min);
            ulong orderedMax = max == 0d ? orderedNegativeZero : ToOrderedDouble(max);

            if (orderedMax <= orderedMin)
            {
                value = default;
                return false;
            }

            ulong range = orderedMax - orderedMin;
            if (double.IsNegativeInfinity(min) && range == 1)
            {
                value = min;
                return false;
            }

            int attempts = 0;
            while (true)
            {
                ulong offset = SampleUlongBelow(range, out bool unbiased);
                if (!unbiased)
                {
                    value = default;
                    return false;
                }
                ulong sample = orderedMin + offset;
                double candidate = FromOrderedDouble(sample);

                if (!double.IsNaN(candidate) && !double.IsInfinity(candidate))
                {
                    value = candidate;
                    return true;
                }
                if (MaxRejectionAttempts64 < ++attempts)
                {
                    value = default;
                    return false;
                }
            }
        }

        private double NextGaussianInternal()
        {
            if (!TrySampleGaussian(out double value))
            {
                return 0d;
            }
            return value;
        }

        /// <summary>
        /// Marsaglia polar sampling of the standard normal, reporting whether the result came from
        /// the rejection loop.
        /// </summary>
        /// <param name="value">The exact deviate, or default on failure.</param>
        /// <returns>Whether polar rejection sampling produced the deviate.</returns>
        private bool TrySampleGaussian(out double value)
        {
            if (_cachedGaussian != null)
            {
                double cached = _cachedGaussian.Value;
                _cachedGaussian = null;
                value = cached;
                return true;
            }

            // https://stackoverflow.com/q/7183229/1917135
            double x;
            double y;
            double square;
            int attempts = 0;
            do
            {
                x = 2 * NextDouble() - 1;
                y = 2 * NextDouble() - 1;
                square = x * x + y * y;
                if (MaxGaussianAttempts < ++attempts)
                {
                    value = default;
                    return false;
                }
            } while (square is 0 or > 1);

            double fac = Math.Sqrt(-2 * DeterministicMath.Log(square) / square);
            _cachedGaussian = x * fac;
            value = y * fac;
            return true;
        }

        private float NextFloatWithInfiniteBound(float min, float max)
        {
            const uint orderedNegativeZero = int.MaxValue;
            uint minimum = ToOrderedFloat(float.IsNegativeInfinity(min) ? float.MinValue : min);
            uint maximum = max == 0f ? orderedNegativeZero : ToOrderedFloat(max);
            if (minimum == maximum)
            {
                return min;
            }

            uint ordered = minimum + NextUint(maximum - minimum);
            const uint signBit = 1u << 31;
            uint bits = (ordered & signBit) != 0 ? ordered & ~signBit : ~ordered;
            return BitConverter.Int32BitsToSingle(unchecked((int)bits));
        }

        private T NextFromEnumerable<T>(IEnumerable<T> enumerable)
        {
            using ValueEnumerator<T> enumerator = enumerable
                .AsValueEnumerableRequired()
                .GetEnumerator();
            if (!enumerator.MoveNext())
            {
                throw new ArgumentException("Collection cannot be empty", nameof(enumerable));
            }

            T selection = enumerator.Current;
            ulong seen = 1;

            while (enumerator.MoveNext())
            {
                ++seen;
                if (NextUlong(seen) == 0)
                {
                    selection = enumerator.Current;
                }
            }

            return selection;
        }

        private T NextEnumExceptInternal<T>(ReadOnlySpan<T> exclusions)
            where T : unmanaged, Enum
        {
            ReadOnlySpan<T> enumValues = EnumValues<T>.Values;
            EnsureEnumHasAvailableValues(enumValues, exclusions);
            return SelectEnumValue(enumValues, exclusions);
        }

        private T SelectEnumValue<T>(ReadOnlySpan<T> enumValues, ReadOnlySpan<T> exclusions)
            where T : unmanaged, Enum
        {
            if (exclusions.IsEmpty)
            {
                return RandomOf(enumValues);
            }

            const int StackThreshold = 128;
            int enumCount = enumValues.Length;
            Span<T> buffer = enumCount <= StackThreshold ? stackalloc T[enumCount] : default;

            if (!buffer.IsEmpty)
            {
                int count = PopulateAllowedValues(enumValues, exclusions, buffer);
                if (count == 0)
                {
                    ThrowAllEnumValuesExcluded<T>(enumCount);
                }

                return count == 1 ? buffer[0] : buffer[Next(count)];
            }

            using PooledArray<T> pooled = SystemArrayPool<T>.Get(enumCount, out T[] temp);
            Span<T> tempSpan = temp.AsSpan(0, enumCount);
            int index = PopulateAllowedValues(enumValues, exclusions, tempSpan);
            if (index == 0)
            {
                ThrowAllEnumValuesExcluded<T>(enumCount);
            }

            return index == 1 ? temp[0] : temp[Next(index)];
        }

        private T SelectEnumValue<T>(ReadOnlySpan<T> enumValues, HashSet<T> exclusions)
            where T : unmanaged, Enum
        {
            if (exclusions == null || exclusions.Count == 0)
            {
                return RandomOf(enumValues);
            }

            const int StackThreshold = 128;
            int enumCount = enumValues.Length;
            Span<T> buffer = enumCount <= StackThreshold ? stackalloc T[enumCount] : default;

            if (!buffer.IsEmpty)
            {
                int count = PopulateAllowedValues(enumValues, exclusions, buffer);
                if (count == 0)
                {
                    ThrowAllEnumValuesExcluded<T>(enumCount);
                }

                return count == 1 ? buffer[0] : buffer[Next(count)];
            }

            using PooledArray<T> pooled = SystemArrayPool<T>.Get(enumCount, out T[] temp);
            Span<T> tempSpan = temp.AsSpan(0, enumCount);
            int index = PopulateAllowedValues(enumValues, exclusions, tempSpan);
            if (index == 0)
            {
                ThrowAllEnumValuesExcluded<T>(enumCount);
            }

            return index == 1 ? temp[0] : temp[Next(index)];
        }

        private byte[] GenerateGuidBytes()
        {
            byte[] guidBytes = _guidBytes;
            NextBytes(guidBytes);
            SetUuidV4Bits(guidBytes);
            return guidBytes;
        }
    }
}
