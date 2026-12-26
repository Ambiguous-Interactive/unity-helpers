// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// This implementation follows Sebastiano Vigna's 2015 fixed-increment SplitMix64 reference,
// CC0 1.0 Universal (Public Domain), https://prng.di.unimi.it/splitmix64.c. The SplitMix design
// was introduced by Guy L. Steele Jr., Doug Lea, and Christine H. Flood in 2014.
// See docs/project/third-party-notices.md.
// Reference pin by SHA-256 (unversioned upstream file):
// https://prng.di.unimi.it/splitmix64.c (CC0 1.0 Universal). See
// scripts/reference-upstreams.json.

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// A fast 64-bit SplitMix generator often used as a high-quality seeding/mixing PRNG.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SplitMix64 is widely used to quickly generate well-distributed 64-bit values and as a seed source for
    /// other generators. In this implementation, 32-bit outputs are produced from the mixed 64-bit state.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Very fast; great as a hash/mixer and for seed generation.</description></item>
    /// <item><description>Deterministic, portable, and simple.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Not cryptographically secure.</description></item>
    /// <item><description>If you require 64-bit outputs, prefer consuming the full 64-bit mixed value.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>Producing seeds for other PRNGs; quick hash-like mixing; gameplay randomness.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Security-sensitive scenarios.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// var seedSource = new SplitMix64(123UL);
    /// // Use to seed another RNG
    /// var seeded = new XoroShiroRandom(seedSource.NextUlong(), seedSource.NextUlong());
    /// int v = seeded.Next(0, 10);
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.VeryGood,
        "SplitMix64 mixer; Vigna reports passing TestU01 BigCrush.",
        "Vigna 2015",
        "https://prng.di.unimi.it/splitmix64.c",
        period: "2^64 (published)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 110)]
    public sealed partial class SplitMix64
        : AbstractRandom,
            IEquatable<SplitMix64>,
            IComparable,
            IComparable<SplitMix64>
    {
        public static SplitMix64 Instance => ThreadLocalRandom<SplitMix64>.Instance;

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState => BuildState(_state);

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        internal ulong _state;

        public SplitMix64()
            : this(Guid.NewGuid()) { }

        public SplitMix64(Guid guid)
            : this(RandomUtilities.GuidToUInt64Pair(guid).First) { }

        public SplitMix64(ulong seed)
        {
            _state = seed;
        }

        [JsonConstructor]
        public SplitMix64(RandomState internalState)
        {
            _state = internalState.State1;
            RestoreCommonState(internalState);
        }

        public override uint NextUint()
        {
            unchecked
            {
                return (uint)NextWord();
            }
        }

        /// <inheritdoc />
        public override double NextDouble()
        {
            return ComposeDouble(NextUlong());
        }

        /// <inheritdoc />
        public override ulong NextUlong()
        {
            return NextWord();
        }

        public override IRandom Copy()
        {
            return new SplitMix64(InternalState);
        }

        public bool Equals(SplitMix64 other)
        {
            return CompareTo(other) == 0;
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as SplitMix64);
        }

        public int CompareTo(object obj)
        {
            return CompareGenerator(this, obj);
        }

        public int CompareTo(SplitMix64 other)
        {
            if (other == null)
            {
                return 1;
            }

            int comparison = _state.CompareTo(other._state);
            return comparison != 0 ? comparison : CompareCachedDraws(other);
        }

        public override int GetHashCode()
        {
            int cachedDraws = GetCachedDrawsHashCode();
            return Objects.HashCode(_state, cachedDraws);
        }

        public override string ToString()
        {
            return $"{{\"State\": {_state}}}";
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong NextWord()
        {
            unchecked
            {
                _state += 0x9E3779B97F4A7C15UL;
                return RandomSeeds.Mix64(_state);
            }
        }
    }
}
