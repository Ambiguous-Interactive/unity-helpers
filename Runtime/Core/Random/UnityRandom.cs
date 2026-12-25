// MIT License - Copyright (c) 2023 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Mirrors UnityEngine.Random (Unity Technologies, documented as Xorshift 128,
// https://docs.unity3d.com/ScriptReference/Random.html). The engine implementation is proprietary
// and the public C# reference only declares native extern bindings, so no upstream source is
// available to pin. See scripts/reference-upstreams.json (status: published).

namespace WallstopStudios.UnityHelpers.Core.Random
{
#if UNITY_5_3_OR_NEWER
    using System;
    using System.Runtime.Serialization;
    using System.Text;
    using System.Text.Json.Serialization;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    /// <summary>
    /// An adapter over <c>UnityEngine.Random</c> exposing the <see cref="IRandom"/> interface.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Uses Unity's global random state. If constructed with a seed, it initializes the global state via
    /// <c>UnityEngine.Random.InitState</c>. Without a seed, it reads from whatever global state Unity maintains.
    /// </para>
    /// <para>Pros:</para>
    /// <list type="bullet">
    /// <item><description>Parity with Unity's <c>Random</c> for projects relying on its behavior.</description></item>
    /// <item><description>Easy substitution of Unity's RNG with the unified <see cref="IRandom"/> interface.</description></item>
    /// </list>
    /// <para>Cons:</para>
    /// <list type="bullet">
    /// <item><description>Global shared state; can be modified by other code calling <c>UnityEngine.Random</c>.</description></item>
    /// <item><description>Not thread-safe and generally slower than high-performance PRNGs.</description></item>
    /// <item><description>Determinism depends on controlling Unity's global state elsewhere in your project.</description></item>
    /// <item><description><b>Restoring a snapshot moves the engine.</b> The position this adapter reports
    /// is <c>UnityEngine.Random</c>'s, so restoring it writes <c>UnityEngine.Random.state</c> back --
    /// exactly as <c>new UnityRandom(seed)</c> already calls <c>InitState</c>. Anything else drawing from
    /// <c>UnityEngine.Random</c> is moved with it.</description></item>
    /// </list>
    /// <para>When to use:</para>
    /// <list type="bullet">
    /// <item><description>When you must preserve Unity.Random behavior or interact with code that depends on it.</description></item>
    /// </list>
    /// <para>When not to use:</para>
    /// <list type="bullet">
    /// <item><description>General-purpose gameplay randomness—prefer <see cref="PRNG.Instance"/> or a concrete PRNG like PCG.</description></item>
    /// </list>
    /// </remarks>
    /// <example>
    /// <code>
    /// using WallstopStudios.UnityHelpers.Core.Random;
    ///
    /// // Explicitly seed Unity's global RNG
    /// var unityRng = new UnityRandom(seed: 2024);
    /// int roll = unityRng.Next(1, 7);
    ///
    /// // Note: calling UnityEngine.Random elsewhere will affect this sequence.
    /// </code>
    /// </example>
    /// <remarks>
    /// <para>
    /// <b>Snapshots resume.</b> <see cref="InternalState"/> carries the engine's live position, and a
    /// generator rebuilt from that snapshot writes it back, so a save file reproduces the sequence the
    /// way every other generator here does. The engine position retains the same compact JSON format
    /// as earlier releases. Snapshots and copies also preserve the Gaussian, bit, and byte
    /// reservoirs. Legacy snapshots retain their seed metadata and available engine position, but
    /// cannot recover a Gaussian partner that the old snapshot discarded.
    /// </para>
    /// </remarks>
    [RandomGeneratorMetadata(
        RandomQuality.Fair,
        "Mirrors UnityEngine.Random, documented by Unity as Xorshift 128; suitable for legacy compatibility but not high-stakes simulation.",
        "UnityEngine.Random",
        "https://docs.unity3d.com/ScriptReference/Random.html",
        period: "2^128-1 (Unity documents Xorshift 128)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract]
#endif
    [WProtoContract]
    [WProtoSubtype(typeof(AbstractRandom), 105)]
    public sealed partial class UnityRandom : AbstractRandom
    {
        private const ulong UnseededSnapshot = 1;
        private const ulong SeededSnapshot = 2;

        public static readonly UnityRandom Instance = new();

        /// <summary>
        /// Captures the shared engine position and this object's cached samples.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState
        {
            get
            {
                unchecked
                {
                    return new RandomState(
                        (ulong)(_seed ?? 0),
                        state2: _seed.HasValue ? SeededSnapshot : UnseededSnapshot,
                        gaussian: _cachedGaussian,
                        payload: EncodeEngineState(CaptureEngineState()),
                        bitBuffer: _bitBuffer,
                        bitCount: _bitCount,
                        byteBuffer: _byteBuffer,
                        byteCount: _byteCount
                    );
                }
            }
        }

        // Capture engine state at serialization time because other callers can advance the shared generator.
        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [WProtoMember(7)]
        internal string _engineState;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        private readonly int? _seed;

        public UnityRandom()
            : this(null) { }

        public UnityRandom(int? seed)
        {
            if (seed != null)
            {
                _seed = seed.Value;
                UnityEngine.Random.InitState(seed.Value);
            }
        }

        [JsonConstructor]
        public UnityRandom(RandomState internalState)
        {
            unchecked
            {
                bool legacySnapshot = internalState.State2 == 0;
                bool hasSeed = legacySnapshot
                    ? internalState.Gaussian.HasValue
                    : internalState.State2 == SeededSnapshot;
                _seed = hasSeed ? (int)internalState.State1 : null;
                _engineState = DecodeEngineState(internalState);
                RestoreCommonState(internalState);
                if (legacySnapshot)
                {
                    // Legacy snapshots used the Gaussian slot only as a seed-presence marker.
                    _cachedGaussian = null;
                }
                ApplyEngineState();
            }
        }

        private static string CaptureEngineState()
        {
            return StateConverter.Serialize(UnityEngine.Random.state);
        }

        private static byte[] EncodeEngineState(string engineState)
        {
            return string.IsNullOrEmpty(engineState) ? null : Encoding.UTF8.GetBytes(engineState);
        }

        private static string DecodeEngineState(RandomState internalState)
        {
            byte[] payload = internalState._payload;
            // The JSON state validator rejects decoded text that this encoder could not have produced.
            return payload == null || payload.Length == 0 ? null : Encoding.UTF8.GetString(payload);
        }

        public override uint NextUint()
        {
            return unchecked((uint)UnityEngine.Random.Range(int.MinValue, int.MaxValue));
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
            // Clone the complete state without advancing the shared engine stream.
            return new UnityRandom(InternalState);
        }

        /// <inheritdoc />
        protected override void OnBeforeSerialization()
        {
            _engineState = CaptureEngineState();
        }

        /// <inheritdoc />
        protected override void OnAfterDeserialization()
        {
            // Protobuf bypasses constructors, so apply its restored engine position here.
            ApplyEngineState();
        }

        internal override void ValidateDataContractState()
        {
            if (!StateConverter.TryDeserialize(_engineState, out _))
            {
                throw new SerializationException(
                    "UnityRandom requires a complete engine state from a supported Unity version."
                );
            }
        }

        private void ApplyEngineState()
        {
            if (StateConverter.TryDeserialize(_engineState, out UnityEngine.Random.State state))
            {
                UnityEngine.Random.state = state;
            }
        }
    }
#endif
}
