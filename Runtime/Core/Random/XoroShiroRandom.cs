// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is xoroshiro128+, by David Blackman and Sebastiano Vigna,
// CC0 1.0 Universal (Public Domain), https://prng.di.unimi.it/xoroshiro128plus.c. This is an
// adaptation of that work; the design is the original authors'.
// See docs/project/third-party-notices.md.
// Reference pin by SHA-256 (unversioned upstream file):
// https://prng.di.unimi.it/xoroshiro128plus.c (CC0 1.0 Universal).

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Runtime.CompilerServices;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using Extension;
    using Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// A fast 128-bit state Xoroshiro-based PRNG with good quality and tiny footprint.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Xoroshiro family generators (here in a 64/64 configuration) offer an excellent balance between speed and quality
    /// for real-time applications. This implementation maintains two 64-bit state variables and returns 32-bit outputs.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Very fast; suitable for gameplay and procedural generation.</description></item>
    /// <item><description>Good statistical properties for non-crypto use; long period (~2^128−1).</description></item>
    /// <item><description>Deterministic and reproducible across platforms.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Not cryptographically secure.</description></item>
    /// <item><description>The 64-bit word this generator computes has weak low bits, so a 64-bit draw costs two
    /// state advances rather than one. Prefer <see cref="Xoshiro256StarStar"/> for
    /// <see cref="AbstractRandom.NextUlong()"/>- or <see cref="AbstractRandom.NextDouble()"/>-heavy work.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>General-purpose game randomness, procedural placement, shuffles, noise seeding.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Security or adversarial contexts.</description></item>
    /// </list>
    /// <para>
    /// Threading: Prefer <c>ThreadLocalRandom&lt;XoroShiroRandom&gt;.Instance</c> to avoid sharing state across threads.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// IRandom rng = new XoroShiroRandom(Guid.NewGuid());
    /// float t = rng.NextFloat();
    /// Color c = rng.NextColor(); // via RandomExtensions
    ///
    /// // Save/restore for deterministic replays
    /// var state = rng.InternalState;
    /// var replay = new XoroShiroRandom(state);
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.Good,
        "xoroshiro128+, returning the high 32 bits -- the half its authors recommend. The discarded low half is linear (bit 0 has linear complexity exactly 128); no output bit of the returned half is. A 64-bit draw costs two state advances, because a + scrambler has no strong 64-bit word to return.",
        "Blackman & Vigna 2018",
        "https://prng.di.unimi.it/xoroshiro128plus.c",
        period: "2^128-1 (published)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 104)]
    public sealed partial class XoroShiroRandom
        : AbstractRandom,
            IEquatable<XoroShiroRandom>,
            IComparable,
            IComparable<XoroShiroRandom>
    {
        public static XoroShiroRandom Instance => ThreadLocalRandom<XoroShiroRandom>.Instance;

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState => BuildState(_s0, _s1);

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        internal ulong _s0;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [WProtoMember(7)]
        internal ulong _s1;

        public XoroShiroRandom()
            : this(Guid.NewGuid()) { }

        public XoroShiroRandom(Guid guid)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(guid);
            _s0 = a;
            _s1 = b;
            EnsureNonZeroState();
        }

        public XoroShiroRandom(ulong seed1, ulong seed2)
        {
            _s0 = seed1;
            _s1 = seed2;
            EnsureNonZeroState();
        }

        [JsonConstructor]
        public XoroShiroRandom(RandomState internalState)
        {
            _s0 = internalState.State1;
            _s1 = internalState.State2;
            RestoreCommonState(internalState);
            EnsureNonZeroState();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong Rotl(ulong x, int k)
        {
            return (x << k) | (x >> (64 - k));
        }

        public override uint NextUint()
        {
            unchecked
            {
                ulong s0 = _s0;
                ulong s1 = _s1;
                ulong result = s0 + s1;

                s1 ^= s0;
                _s0 = Rotl(s0, 24) ^ s1 ^ (s1 << 16);
                _s1 = Rotl(s1, 37);

                // Use the high half because xoroshiro128+ low bits carry a linear recurrence.
                return (uint)(result >> 32);
            }
        }

        /// <inheritdoc />
        public override ulong NextUlong()
        {
            return ComposeUlong(NextUint(), NextUint());
        }

        /// <inheritdoc />
        public override double NextDouble()
        {
            return ComposeDouble(NextUlong());
        }

        public override IRandom Copy()
        {
            return new XoroShiroRandom(InternalState);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as XoroShiroRandom);
        }

        public bool Equals(XoroShiroRandom other)
        {
            return CompareTo(other) == 0;
        }

        public override int GetHashCode()
        {
            int cachedDraws = GetCachedDrawsHashCode();
            return Objects.HashCode(_s0, _s1, cachedDraws);
        }

        public override string ToString()
        {
            return this.ToJson();
        }

        public int CompareTo(object obj)
        {
            return CompareGenerator(this, obj);
        }

        public int CompareTo(XoroShiroRandom other)
        {
            if (other == null)
            {
                return 1;
            }

            int comparison = _s0.CompareTo(other._s0);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = _s1.CompareTo(other._s1);
            return comparison != 0 ? comparison : CompareCachedDraws(other);
        }

        protected override void OnAfterDeserialization()
        {
            EnsureNonZeroState();
        }

        private void EnsureNonZeroState()
        {
            if ((_s0 | _s1) == 0)
            {
                _s0 = 0x9E3779B97F4A7C15UL;
                _s1 = 0xD1B54A32D192ED03UL;
            }
        }
    }
}
