// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// romuDuo from the ROMU family by Mark A. Overton (Apache License 2.0,
// https://romu-random.org/code.c). Through 3.5.1 the update rule here was y = ROTL(y, 27) + x,
// which is neither published romuDuo nor romuDuoJr, so upstream test results did not transfer; it
// now implements published romuDuo exactly. A given seed therefore produces a different sequence
// than it did in 3.5.1. See docs/project/third-party-notices.md.
// Upstream status: published; canonical https://romu-random.org/code.c carries the Apache License
// 2.0 notice and matches published romuDuo, but its host certificate does not match the hostname
// and no official mirror exists, so no file hash is pinned. Published update constants are
// implemented as documented above. See scripts/reference-upstreams.json.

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
    /// A member of the ROMU family (RomuDuo) emphasizing high speed and good statistical quality on modern CPUs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// RomuDuo maintains two 64-bit state variables and uses rotations and multiplies to evolve the state. It is
    /// competitive with Xoroshiro-style generators in speed while exhibiting strong distribution for general use.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Very fast; excellent for real-time usage.</description></item>
    /// <item><description>Good statistical behavior for non-crypto applications.</description></item>
    /// <item><description>Deterministic and reproducible across platforms.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Not cryptographically secure.</description></item>
    /// <item><description>Relatively newer family; choose proven options if organizational policy requires long-term validation.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>Gameplay RNG, procedural content generation, fast Monte Carlo sampling.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Security/adversarial contexts.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// var rng = new RomuDuo(Guid.NewGuid());
    /// var point = rng.NextVector3InSphere(5f); // via RandomExtensions
    /// double normal = rng.NextGaussian(0.0, 1.0);
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.Good,
        "Published romuDuo: the ROMU multiplier with the ROTL(y,36) + ROTL(y,15) - x update. NextUint returns the low 32 bits of the 64-bit word.",
        "Overton 2020",
        "https://romu-random.org/code.c",
        period: "no guaranteed period (Romu is non-linear); 128/128 state bits live (measured)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 109)]
    public sealed partial class RomuDuo
        : AbstractRandom,
            IEquatable<RomuDuo>,
            IComparable,
            IComparable<RomuDuo>
    {
        public static RomuDuo Instance => ThreadLocalRandom<RomuDuo>.Instance;

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState => BuildState(_x, _y);

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        internal ulong _x;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [WProtoMember(7)]
        internal ulong _y;

        public RomuDuo()
            : this(Guid.NewGuid()) { }

        public RomuDuo(Guid guid)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(guid);
            _x = a;
            _y = b;
            EnsureNonZeroState();
        }

        public RomuDuo(ulong seedX, ulong seedY)
        {
            _x = seedX;
            _y = seedY;
            EnsureNonZeroState();
        }

        [JsonConstructor]
        public RomuDuo(RandomState internalState)
        {
            _x = internalState.State1;
            _y = internalState.State2;
            RestoreCommonState(internalState);
            EnsureNonZeroState();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static ulong Rol64(ulong x, int k)
        {
            return (x << k) | (x >> (64 - k));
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
            return new RomuDuo(InternalState);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as RomuDuo);
        }

        public bool Equals(RomuDuo other)
        {
            return CompareTo(other) == 0;
        }

        public override int GetHashCode()
        {
            int cachedDraws = GetCachedDrawsHashCode();
            return Objects.HashCode(_x, _y, cachedDraws);
        }

        public override string ToString()
        {
            return this.ToJson();
        }

        public int CompareTo(object obj)
        {
            return CompareGenerator(this, obj);
        }

        public int CompareTo(RomuDuo other)
        {
            if (other == null)
            {
                return 1;
            }

            int comparison = _x.CompareTo(other._x);
            if (comparison != 0)
            {
                return comparison;
            }

            comparison = _y.CompareTo(other._y);
            return comparison != 0 ? comparison : CompareCachedDraws(other);
        }

        protected override void OnAfterDeserialization()
        {
            EnsureNonZeroState();
        }

        private void EnsureNonZeroState()
        {
            if ((_x | _y) == 0)
            {
                _x = 0xD3833E804F4C574BUL;
                _y = 0x94D049BB133111EBUL;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong NextWord()
        {
            unchecked
            {
                ulong xp = _x;
                _x = 15241094284759029579UL * _y;
                _y = Rol64(_y, 36) + Rol64(_y, 15) - xp;
                return xp;
            }
        }
    }
}
