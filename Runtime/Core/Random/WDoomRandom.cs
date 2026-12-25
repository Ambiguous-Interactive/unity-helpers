// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Clean-room. An "index-into-array" random number generator, inspired by id's original DOOM
// technique. No third-party code or data is used: the table is this package's own, drawn from
// SplitMix64 at a fixed seed and built at type load.
// Original clean-room implementation for this package; no upstream. See
// scripts/reference-upstreams.json.

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using Extension;
    using Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// An index-into-array generator: a 1024-entry table of 32-bit values read one at a time by an
    /// index that wraps at 1024.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is a novelty, and a useful one: its whole state is a single table index, so a saved game
    /// restores the exact sequence, replays are trivially reproducible, and the cost of a draw is one
    /// array read. That is also its limit -- it returns each of 1024 table entries in a fixed order
    /// and repeats forever, so it is not random in any statistical sense.
    /// </para>
    /// <para>
    /// The table holds whole <see cref="uint"/> values rather than bytes, which is what makes
    /// <see cref="NextUint"/> one read instead of four: a caller sees 1024 values before the sequence
    /// repeats, not 64. The entries are this package's own, drawn from <see cref="SplitMix64"/> at a
    /// fixed seed and built once at type load, and every one of them is distinct, so a full cycle
    /// emits no value twice.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Fastest draw in the package: one wrapped increment and one array read.</description></item>
    /// <item><description>One index of state, so a save file records the whole generator.</description></item>
    /// <item><description>Exactly reproducible, which is what a replay or a deterministic test wants.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Period of 1024 draws. Every distribution it produces repeats.</description></item>
    /// <item><description>Fails any statistical test worth running; do not use it for sampling or simulation.</description></item>
    /// <item><description>Not cryptographically secure, not close.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>Deliberate retro feel, deterministic replays, teaching, or a fixed jitter table.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Anything that needs randomness rather than variety. Reach for <see cref="PcgRandom"/> or <see cref="RomuDuo"/>.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// WDoomRandom rng = new(seedIndex: 0);
    /// int damage = 5 * ((rng.Next(256) % 10) + 1); // a table-driven damage roll
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.Poor,
        "Index-into-array generator over a fixed 1024-entry table of 32-bit values. One entry serves one NextUint, so the period is exactly 1024 draws. Deterministic by design, not statistically random.",
        "Original (clean-room; this package)",
        "",
        period: "1024 draws (measured: 10 state bits live)"
    )]
    [Serializable]
    [DataContract]
    // Skip seeding during deserialization so an omitted default index does not invent a new stream.
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 117)]
    public sealed partial class WDoomRandom
        : AbstractRandom,
            IEquatable<WDoomRandom>,
            IComparable,
            IComparable<WDoomRandom>
    {
        private const int TableSize = 1024;
        private const ulong TableSeed = 0x1D00_0000_1D00_0000UL;

        public static WDoomRandom Instance => ThreadLocalRandom<WDoomRandom>.Instance;

        /// <summary>
        /// The 1024 table entries, in the order the generator walks them.
        /// </summary>
        public static ReadOnlySpan<uint> LookupTable => Table;

        private static readonly uint[] Table = BuildTable();

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState => BuildState((ulong)_index);

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        internal int _index;

        public WDoomRandom()
            : this(Guid.NewGuid()) { }

        public WDoomRandom(Guid guid)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(guid);
            _index = (int)((a ^ b) % TableSize);
        }

        public WDoomRandom(int seedIndex)
        {
            _index = seedIndex.PositiveMod(TableSize);
        }

        [JsonConstructor]
        public WDoomRandom(RandomState internalState)
        {
            _index = (int)(internalState.State1 % TableSize);
            RestoreCommonState(internalState);
        }

        // Reject duplicate table values so a complete cycle emits each value only once.
        private static uint[] BuildTable()
        {
            uint[] table = new uint[TableSize];
            HashSet<uint> seen = new(TableSize);
            SplitMix64 source = new(TableSeed);
            for (int i = 0; i < TableSize; ++i)
            {
                uint value = source.NextUint();
                while (!seen.Add(value))
                {
                    value = source.NextUint();
                }

                table[i] = value;
            }

            return table;
        }

        public override uint NextUint()
        {
            // WrappedIncrement preserves correctness if the table length stops being a power of two.
            _index = _index.WrappedIncrement(TableSize);
            return Table[_index];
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
            return new WDoomRandom(InternalState);
        }

        public override bool Equals(object obj)
        {
            return Equals(obj as WDoomRandom);
        }

        public bool Equals(WDoomRandom other)
        {
            return CompareTo(other) == 0;
        }

        public override int GetHashCode()
        {
            int cachedDraws = GetCachedDrawsHashCode();
            return Objects.HashCode(_index, cachedDraws);
        }

        public override string ToString()
        {
            return this.ToJson();
        }

        public int CompareTo(object obj)
        {
            return CompareGenerator(this, obj);
        }

        public int CompareTo(WDoomRandom other)
        {
            if (other == null)
            {
                return 1;
            }

            int comparison = _index.CompareTo(other._index);
            return comparison != 0 ? comparison : CompareCachedDraws(other);
        }
    }
}
