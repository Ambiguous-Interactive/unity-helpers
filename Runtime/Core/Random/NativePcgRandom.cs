// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// The algorithm in this file is PCG (Permuted Congruential Generator), by Melissa O'Neill,
// Apache License 2.0 OR MIT License, https://www.pcg-random.org/. This is an adaptation of that work; the design is
// the original author's. See docs/project/third-party-notices.md.
// Reference pin: https://github.com/imneme/pcg-cpp at commit
// 428802d1a5634f96bcd0705fab379ff0113bcf13 (pcg_random.hpp, Apache OR MIT License).

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Text.Json.Serialization;

    /// <summary>
    /// A lightweight PCG-based struct RNG intended for low-overhead use (e.g., Burst/Jobs-friendly contexts).
    /// </summary>
    /// <remarks>
    /// <para>
    /// Pass this struct by reference to advance one sequence across calls. A value copy advances independently.
    /// It provides a subset of the <see cref="IRandom"/> API without allocating a generator object.
    /// </para>
    /// <para>
    /// Read or restore <see cref="InternalState"/> in managed code because <see cref="RandomState"/>
    /// can hold a managed array. Pass the generator itself to a Burst job.
    /// On managed runtimes, <c>DataContractSerializer</c> can also save the entire struct.
    /// This struct has no protobuf contract.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>No allocations, tiny footprint; suitable for tight inner loops.</description></item>
    /// <item><description>Deterministic with good general-purpose quality.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Value-type semantics—accidental copying can lead to diverging sequences. The buffered
    /// coin-flip bits are part of that state, so a copy taken mid-buffer replays those flips.</description></item>
    /// <item><description>Not cryptographically secure; limited convenience API.</description></item>
    /// </list>
    /// <para>
    /// For the same seed and call order, <see cref="NextUint()"/>, <see cref="NextUlong"/>,
    /// <see cref="NextFloat"/>, <see cref="NextDouble"/> and <see cref="NextBool"/> produce the
    /// same values as <see cref="PcgRandom"/>.
    /// </para>
    /// <para>
    /// A <c>default</c> value starts at state zero with an effective increment of one.
    /// Passing zero as a seed selects a different stream.
    /// </para>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>Performance-critical contexts (Burst/Jobs) where you control by-ref semantics.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>General gameplay—prefer <see cref="PRNG.Instance"/> with the richer <see cref="IRandom"/> API.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// NativePcgRandom rng = new(seed: 0x1234_5678_9ABC_DEF0L);
    /// rng.NextBool();
    /// RandomState saved = rng.InternalState;
    /// NativePcgRandom replay = new(random: saved);
    /// PcgRandom managed = new(saved);
    /// </code>
    /// </example>
    // DataContract would also enable protobuf-net without any numbered fields.
    [Serializable]
    public struct NativePcgRandom : global::System.IEquatable<NativePcgRandom>
    {
        // Tests use the actual sampling scale so a rounded constant cannot evade the precision check.
        internal const float FloatScale = 1f / (1 << 24);

        private const int BitsPerWord = 32;
        private const ulong InitialIncrement = 6554638469UL;

        /// <summary>Captures the PCG position, stream increment and unused coin flips.</summary>
        [JsonIgnore]
        public readonly RandomState InternalState
        {
            get
            {
                ulong increment = NormalizeIncrement(_increment);
                return new RandomState(
                    _state,
                    increment,
                    bitBuffer: _bitBuffer,
                    bitCount: _bitCount
                );
            }
        }

        internal readonly ulong _increment;
        private ulong _state;
        private uint _bitBuffer;
        private int _bitCount;

        /// <summary>
        /// Initializes the generator from a <see cref="Guid"/>.
        /// </summary>
        /// <param name="seed">Seed material; both halves are used.</param>
        public NativePcgRandom(Guid seed)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(seed);
            _state = a;
            _increment = NormalizeIncrement(b);
            _bitBuffer = 0;
            _bitCount = 0;
        }

        /// <summary>
        /// Starts the same stream as the signed 64-bit overload.
        /// </summary>
        /// <param name="seed">The signed 32-bit seed.</param>
        public NativePcgRandom(int seed)
            : this((long)seed) { }

        /// <summary>Starts the same stream as <see cref="PcgRandom(long)"/>.</summary>
        /// <param name="seed">The signed 64-bit seed.</param>
        public NativePcgRandom(long seed)
        {
            _increment = InitialIncrement;
            _state = unchecked((ulong)seed);
            _bitBuffer = 0;
            _bitCount = 0;
            ulong increment = NextUlong();
            _increment = NormalizeIncrement(increment);
        }

        /// <summary>Resumes the saved PCG stream, including any unused coin flips.</summary>
        /// <param name="random">A snapshot from <see cref="PcgRandom"/> or <see cref="NativePcgRandom"/>.</param>
        /// <remarks>
        /// Cached bytes, a cached Gaussian sample and any payload are discarded.
        /// An even increment becomes odd. A bit count outside [0, 32] clears the bit buffer.
        /// </remarks>
        public NativePcgRandom(RandomState random)
        {
            _state = random.State1;
            _increment = NormalizeIncrement(random.State2);
            _bitBuffer = random.BitBuffer;
            _bitCount = random.BitCount;
            if (_bitCount < 0 || BitsPerWord < _bitCount)
            {
                _bitBuffer = 0;
                _bitCount = 0;
            }
        }

        // PCG requires an odd increment for a full-period state transition.
        private static ulong NormalizeIncrement(ulong increment)
        {
            return increment | 1UL;
        }

        /// <summary>
        /// Produces the next 32-bit sample.
        /// </summary>
        /// <returns>A uniformly distributed <see cref="uint"/>.</returns>
        public uint NextUint()
        {
            unchecked
            {
                // Normalize here too because default structs bypass constructors and would remain at the zero fixed point.
                ulong increment = NormalizeIncrement(_increment);
                ulong oldState = _state;
                _state = oldState * 6364136223846793005UL + increment;
                uint xorShifted = (uint)(((oldState >> 18) ^ oldState) >> 27);
                int rot = (int)(oldState >> 59);
                return (xorShifted >> rot) | (xorShifted << (-rot & 31));
            }
        }

        /// <summary>
        /// Produces a non-negative <see cref="int"/> below <paramref name="max"/>.
        /// </summary>
        /// <param name="max">Exclusive upper bound; must be positive.</param>
        /// <returns>A value in <c>[0, max)</c>.</returns>
        public int Next(int max)
        {
            if (max <= 0)
            {
                throw new ArgumentException($"Max {max} cannot be less-than or equal-to 0");
            }

            uint bound = unchecked((uint)max);
            return unchecked((int)NextUint(bound));
        }

        /// <summary>
        /// Produces a <see cref="uint"/> below <paramref name="max"/> without modulo bias.
        /// </summary>
        /// <param name="max">Exclusive upper bound; must be non-zero.</param>
        /// <returns>A value in <c>[0, max)</c>.</returns>
        public uint NextUint(uint max)
        {
            if (max == 0)
            {
                throw new ArgumentException("Max cannot be zero");
            }

            if ((max & (max - 1)) == 0)
            {
                return NextUint() & (max - 1);
            }

            // Lemire's method (32-bit): take high 32 bits of r*max
            uint r = NextUint();
            ulong m = (ulong)r * max;
            uint lo = (uint)m;
            if (lo < max)
            {
                uint t = unchecked((0u - max) % max);
                // The full-period PCG source guarantees eventual acceptance; a rejection cap would introduce bias.
                while (lo < t)
                {
                    r = NextUint();
                    m = (ulong)r * max;
                    lo = (uint)m;
                }
            }
            return (uint)(m >> 32);
        }

        /// <summary>
        /// Produces a non-negative <see cref="long"/>.
        /// </summary>
        /// <returns>A value in <c>[0, long.MaxValue)</c>.</returns>
        /// <remarks>
        /// Masking alone yields <c>[0, long.MaxValue]</c>, which is one value wider than
        /// <see cref="AbstractRandom.NextLong()"/> produces, so that single value is rejected.
        /// </remarks>
        public long NextLong()
        {
            unchecked
            {
                while (true)
                {
                    long value = (long)(NextUlong() & 0x7FFFFFFFFFFFFFFF);
                    if (value < long.MaxValue)
                    {
                        return value;
                    }
                }
            }
        }

        /// <summary>
        /// Produces the next 64-bit sample.
        /// </summary>
        /// <returns>A uniformly distributed <see cref="ulong"/>.</returns>
        public ulong NextUlong()
        {
            uint upper = NextUint();
            uint lower = NextUint();
            return ((ulong)upper << 32) | lower;
        }

        /// <summary>
        /// Produces a fair coin flip.
        /// </summary>
        /// <returns>True or false with equal probability.</returns>
        /// <remarks>
        /// Consumes one bit of a buffered 32-bit sample, so 32 flips cost one PCG step
        /// rather than 32.
        /// </remarks>
        public bool NextBool()
        {
            if (_bitCount == 0)
            {
                _bitBuffer = NextUint();
                _bitCount = BitsPerWord;
            }
            bool bit = (_bitBuffer & 1u) == 0;
            _bitBuffer >>= 1;
            --_bitCount;
            return bit;
        }

        /// <summary>
        /// Produces a <see cref="float"/> in <c>[0, 1)</c>.
        /// </summary>
        /// <returns>A value that is never 1.</returns>
        public float NextFloat()
        {
            // Use 24 random bits for float mantissa
            return (NextUint() >> 8) * FloatScale;
        }

        /// <summary>
        /// Produces a <see cref="double"/> in <c>[0, 1)</c>.
        /// </summary>
        /// <returns>A value that is never 1.</returns>
        public double NextDouble()
        {
            // 53 random bits from a 64-bit sample
            const double scale = 1.0 / 9007199254740992.0;
            ulong combined = NextUlong() >> 11;
            return combined * scale;
        }

        /// <summary>Compares the stored fields with another value.</summary>
        public bool Equals(NativePcgRandom other)
        {
            return _increment.Equals(other._increment)
                && _state.Equals(other._state)
                && _bitBuffer.Equals(other._bitBuffer)
                && _bitCount.Equals(other._bitCount);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is NativePcgRandom other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return global::WallstopStudios.UnityHelpers.Core.Helper.Objects.HashCode(
                _increment,
                _state,
                _bitBuffer,
                _bitCount
            );
        }
    }
}
