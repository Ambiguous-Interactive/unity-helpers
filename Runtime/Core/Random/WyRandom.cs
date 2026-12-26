// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is wyhash/wyrand, by Wang Yi, The Unlicense (Public Domain),
// https://github.com/wangyi-fudan/wyhash, by way of the .NET port cocowalla/wyhash-dotnet
// (Apache License 2.0), https://github.com/cocowalla/wyhash-dotnet. This is an adaptation of that work; the
// design is the original author's. See docs/project/third-party-notices.md.
// Reference pin: https://github.com/cocowalla/wyhash-dotnet at commit
// 3698f21da3a117cccfd323177138b15ae1a32dc7 (WyRng.cs, Apache License 2.0).

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Diagnostics.CodeAnalysis;
    using System.Runtime.CompilerServices;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// A deterministic generator based on the wyhash v1 .NET port of wyrand.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Reference implementation: https://github.com/cocowalla/wyhash-dotnet/blob/master/src/WyHash/WyRng.cs,
    /// pinned for upstream drift detection at commit <c>3698f21da3a117cccfd323177138b15ae1a32dc7</c>.
    /// Wang Yi's wyhash 4.3 wyrand uses different constants and produces a different seeded stream.
    /// </para>
    /// <para>
    /// Designed around 64-bit multiply-and-mix steps, this generator is fast and suitable for general-purpose
    /// randomness and hashing-like use cases. It is not a cryptographic hash nor a CSPRNG.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Fast and simple; good distribution for typical gameplay uses.</description></item>
    /// <item><description>Deterministic across platforms.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Not cryptographically secure.</description></item>
    /// <item><description>Less widely standardized than PCG/Xoroshiro.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>General gameplay RNG, weight selection, shuffles, seed generation.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Security-sensitive contexts.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// var rng = new WyRandom(Guid.NewGuid());
    /// uint u = rng.NextUint();
    /// var color = rng.NextColor(); // via RandomExtensions
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.VeryGood,
        "Wyhash v1 .NET port; raw 64-bit draws match cocowalla's WyRng for the same ulong seed.",
        "cocowalla 2019 (Wang Yi's wyrand)",
        "https://github.com/cocowalla/wyhash-dotnet",
        period: "2^64 (published)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 103)]
    public sealed partial class WyRandom : AbstractRandom
    {
        private const ulong Prime0 = 0xa0761d6478bd642f;
        private const ulong Prime1 = 0xe7037ed1a0b428db;

        public static WyRandom Instance => ThreadLocalRandom<WyRandom>.Instance;

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState => BuildState(_state);

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        private ulong _state;

        public WyRandom()
            : this(Guid.NewGuid()) { }

        public WyRandom(Guid guid)
        {
            _state = RandomUtilities.GuidToUInt64Pair(guid).First;
        }

        [JsonConstructor]
        public WyRandom(RandomState internalState)
        {
            _state = internalState.State1;
            RestoreCommonState(internalState);
        }

        public WyRandom(ulong state)
        {
            _state = state;
        }

        /// <summary>
        /// Multiplies 2 unsigned 64-bit integers, returning the result in 2 ulongs representing the hi and lo bits
        /// of the resulting 128-bit integer
        ///
        /// Source: https://stackoverflow.com/a/51587262/25758, but with a faster lo calculation
        /// </summary>
        /// <remarks>
        /// <para>
        /// <seealso cref="System.Numerics.BigInteger"/> can perform multiplication on large integers, but it's
        /// comparatively slow, and an equivalent method allocates around 360B/call
        /// </para>
        /// <para>
        /// A BMI2 wide-multiply branch lived here behind <c>NETCOREAPP3_0_OR_GREATER</c>, which no Unity
        /// player defines -- so it never ran, and its pointer argument was the only reason the shipped
        /// runtime assembly needed <c>allowUnsafeCode</c>
        /// (<see href="https://github.com/Ambiguous-Interactive/unity-helpers/issues/637">#637</see>).
        /// The schoolbook product below is what every supported player has always executed.
        /// </para>
        /// </remarks>
        /// <param name="x">First 64-bit integer</param>
        /// <param name="y">Second 64-bit integer</param>
        /// <returns>Product of <paramref name="x"/> and <paramref name="y"/></returns>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        [SuppressMessage("ReSharper", "JoinDeclarationAndInitializer")]
        private static (ulong Hi, ulong Lo) Multiply64(ulong x, ulong y)
        {
            ulong hi;
            ulong lo;

            lo = x * y;

            ulong x0 = (uint)x;
            ulong x1 = x >> 32;

            ulong y0 = (uint)y;
            ulong y1 = y >> 32;

            ulong p11 = x1 * y1;
            ulong p01 = x0 * y1;
            ulong p10 = x1 * y0;
            ulong p00 = x0 * y0;

            ulong middle = p10 + (p00 >> 32) + (uint)p01;

            hi = p11 + (middle >> 32) + (p01 >> 32);

            return (hi, lo);
        }

        /// <summary>
        /// Perform a MUM (MUltiply and Mix) operation. Multiplies 2 unsigned 64-bit integers, then combines the
        /// hi and lo bits of the resulting 128-bit integer using XOR
        /// </summary>
        /// <param name="x">First 64-bit integer</param>
        /// <param name="y">Second 64-bit integer</param>
        /// <returns>Result of the MUM (MUltiply and Mix) operation</returns>
        private static ulong Mum(ulong x, ulong y)
        {
            (ulong hi, ulong lo) = Multiply64(x, y);
            return hi ^ lo;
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

        /// <summary>
        /// Copies the complete generator state, including pending draws.
        /// </summary>
        public override IRandom Copy()
        {
            return new WyRandom(InternalState);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private ulong NextWord()
        {
            unchecked
            {
                _state += Prime0;
                return Mum(_state ^ Prime1, _state);
            }
        }
    }
}
