// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
// Philox4x32-10, adapted from Random123 (BSD-3-Clause). Reference pin:
// https://github.com/DEShawResearch/random123/blob/9545ff6413f258be2f04c1d319d99aaef7521150/include/Random123/philox.h
/*
Copyright 2010-2011, D. E. Shaw Research.
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

* Redistributions of source code must retain the above copyright
  notice, this list of conditions, and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright
  notice, this list of conditions, and the following disclaimer in the
  documentation and/or other materials provided with the distribution.

* Neither the name of D. E. Shaw Research nor the names of its
  contributors may be used to endorse or promote products derived from
  this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
*/

namespace WallstopStudios.UnityHelpers.Core.Random
{
    using System;
    using System.Buffers.Binary;
    using System.Runtime.CompilerServices;
    using System.Runtime.Serialization;
    using System.Text.Json.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;
#if !WALLSTOP_PROTO_ONLY
    using ProtoBuf;
#endif

    /// <summary>Draws reproducible Philox4x32-10 words by address or in sequence.</summary>
    /// <remarks>
    /// Static draws share no state. Use one adapter per consumer and save
    /// <see cref="InternalState"/> to retain partially consumed bits, bytes and Gaussian samples.
    /// All keys and streams are valid, including zero. For gameplay and simulation only.
    /// </remarks>
    /// <example>
    /// <code>
    /// uint word = Philox4x32.Draw(key: 42, stream: 7, index: 123);
    /// IRandom replay = new Philox4x32(key: 42, stream: 7, index: 123);
    /// bool sameWord = replay.NextUint() == word;
    /// </code>
    /// </example>
    [RandomGeneratorMetadata(
        RandomQuality.Excellent,
        "Philox4x32-10. A 64-bit key selects a family of 64-bit streams with direct word access.",
        "Salmon, Moraes, Dror and Shaw (2011)",
        "https://www.thesalmons.org/john/random123/",
        period: "2^64 words per stream (64-bit word index)"
    )]
    [Serializable]
    [DataContract]
#if !WALLSTOP_PROTO_ONLY
    [ProtoContract(SkipConstructor = true)]
#endif
    [WProtoContract(SkipConstructor = true)]
    [WProtoSubtype(typeof(AbstractRandom), 121)]
    public sealed partial class Philox4x32 : AbstractRandom
    {
        private const int Rounds = 10;
        private const ulong Multiplier0 = 0xD2511F53UL;
        private const ulong Multiplier1 = 0xCD9E8D57UL;
        private const uint Increment0 = 0x9E3779B9U;
        private const uint Increment1 = 0xBB67AE85U;
        private const int BlockShift = 2;
        private const ulong LaneMask = (1UL << BlockShift) - 1;

        /// <summary>Gets the current thread's sequential generator.</summary>
        public static Philox4x32 Instance => ThreadLocalRandom<Philox4x32>.Instance;

        /// <summary>Gets the address of the next raw 32-bit word in this stream.</summary>
        [JsonIgnore]
        public ulong NextWordIndex => _index;

        /// <summary>
        /// Captures the next word index in <see cref="RandomState.State1"/>, the stream in
        /// <see cref="RandomState.State2"/> and the key as eight little-endian payload bytes.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
        public override RandomState InternalState
        {
            get
            {
                Span<byte> key = stackalloc byte[sizeof(ulong)];
                BinaryPrimitives.WriteUInt64LittleEndian(key, _key);
                return BuildStateFromSpan(_index, _stream, key);
            }
        }

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(6)]
#endif
        [WProtoMember(6)]
        internal ulong _key;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(7)]
#endif
        [WProtoMember(7)]
        internal ulong _stream;

        [DataMember(IsRequired = true)]
#if !WALLSTOP_PROTO_ONLY
        [ProtoMember(8)]
#endif
        [WProtoMember(8)]
        internal ulong _index;

        private (uint First, uint Second, uint Third, uint Fourth) _block;

        /// <summary>Starts a new stream using a fresh GUID.</summary>
        public Philox4x32()
            : this(Guid.NewGuid()) { }

        /// <summary>Reads the GUID bytes as a little-endian key followed by a stream.</summary>
        /// <param name="seed">All sixteen bytes in <see cref="Guid.ToByteArray()"/> order.</param>
        public Philox4x32(Guid seed)
        {
            (_key, _stream) = RandomUtilities.GuidToUInt64Pair(seed);
        }

        /// <summary>Starts at the specified 32-bit word within a stream.</summary>
        /// <param name="key">The 64-bit Philox key.</param>
        /// <param name="stream">The upper 64 bits of the block counter.</param>
        /// <param name="index">The zero-based word to return on the first raw draw.</param>
        public Philox4x32(ulong key, ulong stream, ulong index = 0)
        {
            _key = key;
            _stream = stream;
            _index = index;
            RestorePartialBlock();
        }

        /// <summary>Restores a snapshot, using key zero if the payload is absent or malformed.</summary>
        /// <param name="internalState">A snapshot captured by <see cref="InternalState"/>.</param>
        [JsonConstructor]
        public Philox4x32(RandomState internalState)
        {
            _index = internalState.State1;
            _stream = internalState.State2;
            _key = internalState._payload is { Length: sizeof(ulong) }
                ? BinaryPrimitives.ReadUInt64LittleEndian(internalState._payload)
                : 0;
            RestoreCommonState(internalState);
            RestorePartialBlock();
        }

        private Philox4x32(Philox4x32 source)
            : base(source)
        {
            _key = source._key;
            _stream = source._stream;
            _index = source._index;
            _block = source._block;
        }

        /// <summary>Returns a 32-bit word without generating earlier words or changing any state.</summary>
        /// <param name="key">The 64-bit Philox key.</param>
        /// <param name="stream">The upper 64 bits of the block counter.</param>
        /// <param name="index">The zero-based word index in this stream.</param>
        /// <returns>Word <c>index % 4</c> of block <c>index / 4</c>.</returns>
        public static uint Draw(ulong key, ulong stream, ulong index)
        {
            ulong blockIndex = index >> BlockShift;
            (uint First, uint Second, uint Third, uint Fourth) block = DrawBlock(
                key,
                stream,
                blockIndex
            );
            return SelectWord(block, index);
        }

        /// <summary>Returns four words in Random123 order for a full 64-bit block index.</summary>
        /// <param name="key">The 64-bit Philox key.</param>
        /// <param name="stream">The upper 64 bits of the block counter.</param>
        /// <param name="blockIndex">The lower 64 bits of the block counter.</param>
        /// <returns>All four words produced by ten Philox4x32 rounds.</returns>
        public static (uint First, uint Second, uint Third, uint Fourth) DrawBlock(
            ulong key,
            ulong stream,
            ulong blockIndex
        )
        {
            unchecked
            {
                uint first = (uint)blockIndex;
                uint second = (uint)(blockIndex >> 32);
                uint third = (uint)stream;
                uint fourth = (uint)(stream >> 32);
                uint key0 = (uint)key;
                uint key1 = (uint)(key >> 32);
                for (int round = 0; round < Rounds; ++round)
                {
                    ulong product0 = Multiplier0 * first;
                    ulong product1 = Multiplier1 * third;
                    first = (uint)(product1 >> 32) ^ second ^ key0;
                    second = (uint)product1;
                    third = (uint)(product0 >> 32) ^ fourth ^ key1;
                    fourth = (uint)product0;
                    key0 += Increment0;
                    key1 += Increment1;
                }

                return (first, second, third, fourth);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint SelectWord(
            (uint First, uint Second, uint Third, uint Fourth) block,
            ulong index
        )
        {
            return (index & LaneMask) switch
            {
                0 => block.First,
                1 => block.Second,
                2 => block.Third,
                _ => block.Fourth,
            };
        }

        /// <summary>Returns the next word, wrapping from the maximum index to zero in the same stream.</summary>
        public override uint NextUint()
        {
            ulong index = _index;
            if ((index & LaneMask) == 0)
            {
                ulong blockIndex = index >> BlockShift;
                _block = DrawBlock(_key, _stream, blockIndex);
            }

            _index = unchecked(index + 1);
            return SelectWord(_block, index);
        }

        /// <summary>Combines two consecutive words, with the first in the upper half.</summary>
        public override ulong NextUlong()
        {
            uint upper = NextUint();
            uint lower = NextUint();
            return ComposeUlong(upper, lower);
        }

        /// <inheritdoc />
        public override double NextDouble()
        {
            ulong sample = NextUlong();
            return ComposeDouble(sample);
        }

        /// <inheritdoc />
        public override IRandom Copy()
        {
            return new Philox4x32(this);
        }

        /// <inheritdoc />
        protected override void OnAfterDeserialization()
        {
            RestorePartialBlock();
        }

        private void RestorePartialBlock()
        {
            if ((_index & LaneMask) != 0)
            {
                ulong blockIndex = _index >> BlockShift;
                _block = DrawBlock(_key, _stream, blockIndex);
            }
        }
    }
}
