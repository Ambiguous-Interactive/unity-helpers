// MIT License - Copyright (c) 2024 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Wraps the runtime-provided System.Random (Microsoft, MIT License in the .NET runtime,
// https://github.com/dotnet/runtime). System.Random is a runtime-owned API whose seeded and
// unseeded implementations differ between Mono and modern .NET, so no single upstream file pins
// its behavior. See scripts/reference-upstreams.json (status: published, not pinned).

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Buffers.Binary;
    using System.Collections.Generic;
    using System.Reflection;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>
    /// A thin wrapper around <c>System.Random</c> that exposes the <see cref="IRandom"/> API and supports state capture.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Uses a real <c>System.Random</c> internally and advances it to reflect the captured <see cref="RandomState"/>.
    /// This makes it easy to interop with code that expects <c>System.Random</c> semantics while using the unified
    /// <see cref="IRandom"/> interface.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Compatibility with <c>System.Random</c> behavior.</description></item>
    /// <item><description>Unified API; determinism via state capture.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Slower than modern PRNGs; not cryptographically secure.</description></item>
    /// <item><description>Internal advance required after deserialization to sync to generation count.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>Bridging code that uses <c>System.Random</c> to the <see cref="IRandom"/> ecosystem.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>Performance-critical or quality-sensitive randomness—prefer PCG or IllusionFlow.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// var compat = new DotNetRandom(Guid.NewGuid());
    /// // Use IRandom methods while maintaining System.Random semantics
    /// byte b = compat.NextByte();
    /// float f = compat.NextFloat();
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.Poor,
        "Wraps System.Random, which on Mono and for seeded .NET Core is Knuth's subtractive lagged-Fibonacci generator (mod 2^31-1), not an LCG. The sequence is runtime-dependent, so do not rely on it for cross-platform determinism.",
        "System.Random considered harmful",
        "https://nullprogram.com/blog/2017/09/21/",
        period: "runtime-dependent (System.Random); not fixed"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 100)]
    public sealed partial class DotNetRandom : AbstractRandom
    {
        private const BindingFlags RandomFieldFlags =
            BindingFlags.Instance | BindingFlags.NonPublic;
        private const ulong MaximumDeserializationReplayCount = 1_000_000UL;
        private const int SnapshotSeedArrayLength = 56;

        public static DotNetRandom Instance => ThreadLocalRandom<DotNetRandom>.Instance;

        private static readonly FieldInfo SeedArrayField = typeof(Random).GetField(
            "SeedArray",
            RandomFieldFlags
        ) ?? typeof(Random).GetField("_seedArray", RandomFieldFlags);

        private static readonly FieldInfo InextField = typeof(Random).GetField(
            "inext",
            RandomFieldFlags
        ) ?? typeof(Random).GetField("_inext", RandomFieldFlags);

        private static readonly FieldInfo InextpField = typeof(Random).GetField(
            "inextp",
            RandomFieldFlags
        ) ?? typeof(Random).GetField("_inextp", RandomFieldFlags);

        private static readonly Func<Random, int[]> SeedArrayGetter = TryCreateGetter<int[]>(
            SeedArrayField
        );

        private static readonly FieldSetter<Random, int[]> SeedArraySetter = TryCreateSetter<int[]>(
            SeedArrayField
        );

        private static readonly Func<Random, int> InextGetter = TryCreateGetter<int>(InextField);

        private static readonly FieldSetter<Random, int> InextSetter = TryCreateSetter<int>(
            InextField
        );

        private static readonly Func<Random, int> InextpGetter = TryCreateGetter<int>(InextpField);

        private static readonly FieldSetter<Random, int> InextpSetter = TryCreateSetter<int>(
            InextpField
        );

        private static readonly bool SnapshotSupported =
            SeedArrayField != null && InextField != null && InextpField != null;

        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState =>
            BuildState(
                unchecked((ulong)_seed),
                state2: _numberGenerated,
                payload: CaptureSerializedState()
            );

#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(8)]
#endif
        [WProtoMember(8)]
        [JsonInclude]
        internal byte[] SerializedState
        {
            get => CaptureSerializedState();
            set => _pendingStatePayload = value;
        }

        [DataMember(Name = nameof(SerializedState), IsRequired = true)]
        [JsonIgnore]
        private byte[] DataContractState
        {
            get
            {
                byte[] snapshot = CaptureSerializedState();
                if (snapshot == null)
                {
                    EnsureReplayIsBounded();
                }
                return snapshot;
            }
            set => _pendingStatePayload = value;
        }

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        private ulong _numberGenerated;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [WProtoMember(7)]
        private int _seed;

#if !WALLSTOP_PROTO_ONLY
        [ProtoIgnore]
#endif
        [WProtoIgnore]
        [JsonIgnore]
        private byte[] _pendingStatePayload;

        private Random _random;

        public DotNetRandom()
            : this(Guid.NewGuid()) { }

        public DotNetRandom(Guid guid)
        {
            _seed = RandomUtilities.GuidToInt32(guid);
            _random = new Random(_seed);
            _pendingStatePayload = null;
        }

        [JsonConstructor]
        public DotNetRandom(RandomState internalState)
            : this(internalState, deferInitialization: false) { }

        // A legacy Fast JSON save supplies its only snapshot through a post-construction setter.
        internal DotNetRandom(RandomState internalState, bool deferInitialization)
        {
            _seed = unchecked((int)internalState.State1);
            _numberGenerated = internalState.State2;
            _pendingStatePayload = CopyPayload(internalState.PayloadBytes);
            RestoreCommonState(internalState);
            if (!deferInitialization)
            {
                EnsureRandomInitialized();
            }
        }

        private static byte[] CopyPayload(IReadOnlyList<byte> payload)
        {
            if (payload == null || payload.Count == 0)
            {
                return null;
            }

            byte[] buffer = new byte[payload.Count];
            for (int i = 0; i < payload.Count; ++i)
            {
                buffer[i] = payload[i];
            }
            return buffer;
        }

        private static bool TryCaptureSnapshot(Random random, out RandomSnapshot snapshot)
        {
            if (!SnapshotSupported || random == null)
            {
                snapshot = default;
                return false;
            }

            try
            {
                int[] seedArray =
                    SeedArrayGetter != null
                        ? SeedArrayGetter(random)
                        : (int[])SeedArrayField.GetValue(random);
                if (seedArray == null)
                {
                    snapshot = default;
                    return false;
                }

                int[] seedClone = new int[seedArray.Length];
                Array.Copy(seedArray, seedClone, seedClone.Length);

                int inext =
                    InextGetter != null ? InextGetter(random) : (int)InextField.GetValue(random);
                int inextp =
                    InextpGetter != null ? InextpGetter(random) : (int)InextpField.GetValue(random);
                snapshot = new RandomSnapshot(inext, inextp, seedClone);
                return true;
            }
            catch
            {
                snapshot = default;
                return false;
            }
        }

        private static Func<Random, T> TryCreateGetter<T>(FieldInfo field)
        {
            if (field == null)
            {
                return null;
            }

            try
            {
                return ReflectionHelpers.GetFieldGetter<Random, T>(field);
            }
            catch
            {
                return null;
            }
        }

        private static FieldSetter<Random, T> TryCreateSetter<T>(FieldInfo field)
        {
            if (field == null)
            {
                return null;
            }

            try
            {
                return ReflectionHelpers.GetFieldSetter<Random, T>(field);
            }
            catch
            {
                return null;
            }
        }

        private static bool TryApplySnapshot(Random random, RandomSnapshot snapshot)
        {
            if (
                !SnapshotSupported
                || random == null
                || !IsValidSnapshotShape(snapshot.SeedArray, snapshot.Inext, snapshot.Inextp)
            )
            {
                return false;
            }

            try
            {
                int[] seedClone = new int[snapshot.SeedArray.Length];
                Array.Copy(snapshot.SeedArray, seedClone, seedClone.Length);

                bool seedApplied = false;
                if (SeedArraySetter != null)
                {
                    Random instance = random;
                    SeedArraySetter(ref instance, seedClone);
                    seedApplied = true;
                }
                else
                {
                    SeedArrayField.SetValue(random, seedClone);
                    seedApplied = true;
                }

                if (!seedApplied)
                {
                    return false;
                }

                if (InextSetter != null)
                {
                    Random instance = random;
                    InextSetter(ref instance, snapshot.Inext);
                }
                else
                {
                    InextField.SetValue(random, snapshot.Inext);
                }

                if (InextpSetter != null)
                {
                    Random instance = random;
                    InextpSetter(ref instance, snapshot.Inextp);
                }
                else
                {
                    InextpField.SetValue(random, snapshot.Inextp);
                }

                return true;
            }
            catch
            {
                return false;
            }
        }

        private static byte[] SerializeSnapshot(RandomSnapshot snapshot)
        {
            if (!IsValidSnapshotShape(snapshot.SeedArray, snapshot.Inext, snapshot.Inextp))
            {
                return null;
            }

            const int length = SnapshotSeedArrayLength;
            byte[] buffer = new byte[12 + length * sizeof(int)];
            Span<byte> span = buffer.AsSpan();
            BinaryPrimitives.WriteInt32LittleEndian(span, length);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(4), snapshot.Inext);
            BinaryPrimitives.WriteInt32LittleEndian(span.Slice(8), snapshot.Inextp);

            Span<byte> seedSpan = span.Slice(12);
            for (int i = 0; i < length; ++i)
            {
                BinaryPrimitives.WriteInt32LittleEndian(
                    seedSpan.Slice(i * sizeof(int)),
                    snapshot.SeedArray[i]
                );
            }

            return buffer;
        }

        private static bool TryDeserializeSnapshot(
            IReadOnlyList<byte> payload,
            out RandomSnapshot snapshot
        )
        {
            if (payload == null || payload.Count < 12)
            {
                snapshot = default;
                return false;
            }

            Span<byte> header = stackalloc byte[12];
            for (int i = 0; i < 12; ++i)
            {
                header[i] = payload[i];
            }

            int length = BinaryPrimitives.ReadInt32LittleEndian(header);
            int inext = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(4));
            int inextp = BinaryPrimitives.ReadInt32LittleEndian(header.Slice(8));
            if (
                length != SnapshotSeedArrayLength
                || inext < 0
                || SnapshotSeedArrayLength <= inext
                || inextp < 0
                || SnapshotSeedArrayLength <= inextp
            )
            {
                snapshot = default;
                return false;
            }

            const int expectedBytes = 12 + SnapshotSeedArrayLength * sizeof(int);
            if (payload.Count != expectedBytes)
            {
                snapshot = default;
                return false;
            }

            int[] seedArray = new int[length];
            Span<byte> temp = stackalloc byte[sizeof(int)];
            for (int i = 0; i < length; ++i)
            {
                int offset = 12 + i * sizeof(int);
                for (int j = 0; j < sizeof(int); ++j)
                {
                    temp[j] = payload[offset + j];
                }
                seedArray[i] = BinaryPrimitives.ReadInt32LittleEndian(temp);
            }

            snapshot = new RandomSnapshot(inext, inextp, seedArray);
            return true;
        }

        private static bool IsValidSnapshotShape(int[] seedArray, int inext, int inextp)
        {
            return seedArray != null
                && seedArray.Length == SnapshotSeedArrayLength
                && 0 <= inext
                && inext < SnapshotSeedArrayLength
                && 0 <= inextp
                && inextp < SnapshotSeedArrayLength;
        }

        public override uint NextUint()
        {
            ++_numberGenerated;
            return unchecked((uint)_random.Next(int.MinValue, int.MaxValue));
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
            return new DotNetRandom(InternalState);
        }

        protected override void OnAfterDeserialization()
        {
            EnsureRandomInitialized();
        }

        internal void FinishJsonRestore()
        {
            /*
                An explicit InternalState already initialized the generator. Discard any duplicate
                snapshot so it cannot replace that state or keep the caller's byte array alive.
            */
            EnsureRandomInitialized();
            _pendingStatePayload = null;
        }

        private void EnsureRandomInitialized()
        {
            if (_random != null)
            {
                return;
            }

            _random = new Random(_seed);

            if (_pendingStatePayload != null)
            {
                if (
                    TryDeserializeSnapshot(_pendingStatePayload, out RandomSnapshot snapshot)
                    && TryApplySnapshot(_random, snapshot)
                )
                {
                    _pendingStatePayload = null;
                    return;
                }

                _pendingStatePayload = null;
            }

            EnsureReplayIsBounded();
            for (ulong i = 0; i < _numberGenerated; ++i)
            {
                _ = _random.Next(int.MinValue, int.MaxValue);
            }
        }

        private void EnsureReplayIsBounded()
        {
            // Bound replay for older snapshots so an untrusted counter cannot cause unlimited work.
            if (MaximumDeserializationReplayCount < _numberGenerated)
            {
                throw new SerializationException(
                    $"A DotNetRandom without a usable state snapshot cannot replay more than "
                        + $"{MaximumDeserializationReplayCount:N0} draws during deserialization."
                );
            }
        }

        private byte[] CaptureSerializedState()
        {
            EnsureRandomInitialized();
            if (!TryCaptureSnapshot(_random, out RandomSnapshot snapshot))
            {
                return null;
            }

            return SerializeSnapshot(snapshot);
        }

        private readonly struct RandomSnapshot
        {
            public int Inext { get; }

            public int Inextp { get; }

            public int[] SeedArray { get; }

            public RandomSnapshot(int inext, int inextp, int[] seedArray)
            {
                Inext = inext;
                Inextp = inextp;
                SeedArray = seedArray;
            }
        }
    }
}
