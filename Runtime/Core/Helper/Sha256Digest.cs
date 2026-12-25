// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Buffers.Binary;
    using System.Runtime.CompilerServices;
    using System.Runtime.InteropServices;

    // Secure Hash Standard (180-4), sections 4.1.2, 4.2.2, 5.1.1, 5.3.3 and 6.2.
    internal static class Sha256Digest
    {
        internal const int Size = 32;
        private const int BlockSize = 64;
        private const int DigestWords = Size / sizeof(uint);
        private const int LengthOffset = BlockSize - sizeof(ulong);

        internal static void Compute(ReadOnlySpan<byte> source, Span<byte> destination)
        {
            ReadOnlySpan<Block> constants = MemoryMarshal.Cast<uint, Block>(RoundConstants.Values);
            Span<uint> state = stackalloc uint[DigestWords]
            {
                0x6a09e667u,
                0xbb67ae85u,
                0x3c6ef372u,
                0xa54ff53au,
                0x510e527fu,
                0x9b05688cu,
                0x1f83d9abu,
                0x5be0cd19u,
            };
            Span<Block> words = stackalloc Block[1];
            Span<byte> block = MemoryMarshal.AsBytes(words);
            int length = source.Length;
            int lastFullBlock = length - BlockSize;
            int offset = 0;
            for (; offset <= lastFullBlock; offset += BlockSize)
            {
                source.Slice(offset, BlockSize).CopyTo(block);
                Compress(ref words[0], state, constants);
            }

            int remaining = length - offset;
            block.Clear();
            source.Slice(offset).CopyTo(block);
            block[remaining] = 0x80;
            if (LengthOffset <= remaining)
            {
                Compress(ref words[0], state, constants);
                block.Clear();
            }
            BinaryPrimitives.WriteUInt64BigEndian(block.Slice(LengthOffset), (ulong)length * 8);
            Compress(ref words[0], state, constants);

            for (int index = 0; index < DigestWords; ++index)
            {
                BinaryPrimitives.WriteUInt32BigEndian(
                    destination.Slice(index * sizeof(uint)),
                    state[index]
                );
            }
        }

        private static void Compress(
            ref Block words,
            Span<uint> state,
            ReadOnlySpan<Block> constants
        )
        {
            if (BitConverter.IsLittleEndian)
            {
                ReverseEndianness(ref words);
            }
            unchecked
            {
                uint a = state[0];
                uint b = state[1];
                uint c = state[2];
                uint d = state[3];
                uint e = state[4];
                uint f = state[5];
                uint g = state[6];
                uint h = state[7];

                int groups = constants.Length;
                for (int group = 0; group < groups; ++group)
                {
                    if (group != 0)
                    {
                        ExtendSchedule(ref words);
                    }

                    ref readonly Block constant = ref constants[group];
                    Round(a, b, c, ref d, e, f, g, ref h, constant.W0 + words.W0);
                    Round(h, a, b, ref c, d, e, f, ref g, constant.W1 + words.W1);
                    Round(g, h, a, ref b, c, d, e, ref f, constant.W2 + words.W2);
                    Round(f, g, h, ref a, b, c, d, ref e, constant.W3 + words.W3);
                    Round(e, f, g, ref h, a, b, c, ref d, constant.W4 + words.W4);
                    Round(d, e, f, ref g, h, a, b, ref c, constant.W5 + words.W5);
                    Round(c, d, e, ref f, g, h, a, ref b, constant.W6 + words.W6);
                    Round(b, c, d, ref e, f, g, h, ref a, constant.W7 + words.W7);
                    Round(a, b, c, ref d, e, f, g, ref h, constant.W8 + words.W8);
                    Round(h, a, b, ref c, d, e, f, ref g, constant.W9 + words.W9);
                    Round(g, h, a, ref b, c, d, e, ref f, constant.W10 + words.W10);
                    Round(f, g, h, ref a, b, c, d, ref e, constant.W11 + words.W11);
                    Round(e, f, g, ref h, a, b, c, ref d, constant.W12 + words.W12);
                    Round(d, e, f, ref g, h, a, b, ref c, constant.W13 + words.W13);
                    Round(c, d, e, ref f, g, h, a, ref b, constant.W14 + words.W14);
                    Round(b, c, d, ref e, f, g, h, ref a, constant.W15 + words.W15);
                }

                state[0] += a;
                state[1] += b;
                state[2] += c;
                state[3] += d;
                state[4] += e;
                state[5] += f;
                state[6] += g;
                state[7] += h;
            }
        }

        private static void ReverseEndianness(ref Block words)
        {
            words.W0 = BinaryPrimitives.ReverseEndianness(words.W0);
            words.W1 = BinaryPrimitives.ReverseEndianness(words.W1);
            words.W2 = BinaryPrimitives.ReverseEndianness(words.W2);
            words.W3 = BinaryPrimitives.ReverseEndianness(words.W3);
            words.W4 = BinaryPrimitives.ReverseEndianness(words.W4);
            words.W5 = BinaryPrimitives.ReverseEndianness(words.W5);
            words.W6 = BinaryPrimitives.ReverseEndianness(words.W6);
            words.W7 = BinaryPrimitives.ReverseEndianness(words.W7);
            words.W8 = BinaryPrimitives.ReverseEndianness(words.W8);
            words.W9 = BinaryPrimitives.ReverseEndianness(words.W9);
            words.W10 = BinaryPrimitives.ReverseEndianness(words.W10);
            words.W11 = BinaryPrimitives.ReverseEndianness(words.W11);
            words.W12 = BinaryPrimitives.ReverseEndianness(words.W12);
            words.W13 = BinaryPrimitives.ReverseEndianness(words.W13);
            words.W14 = BinaryPrimitives.ReverseEndianness(words.W14);
            words.W15 = BinaryPrimitives.ReverseEndianness(words.W15);
        }

        private static void ExtendSchedule(ref Block words)
        {
            unchecked
            {
                words.W0 += Sigma1(words.W14) + words.W9 + Sigma0(words.W1);
                words.W1 += Sigma1(words.W15) + words.W10 + Sigma0(words.W2);
                words.W2 += Sigma1(words.W0) + words.W11 + Sigma0(words.W3);
                words.W3 += Sigma1(words.W1) + words.W12 + Sigma0(words.W4);
                words.W4 += Sigma1(words.W2) + words.W13 + Sigma0(words.W5);
                words.W5 += Sigma1(words.W3) + words.W14 + Sigma0(words.W6);
                words.W6 += Sigma1(words.W4) + words.W15 + Sigma0(words.W7);
                words.W7 += Sigma1(words.W5) + words.W0 + Sigma0(words.W8);
                words.W8 += Sigma1(words.W6) + words.W1 + Sigma0(words.W9);
                words.W9 += Sigma1(words.W7) + words.W2 + Sigma0(words.W10);
                words.W10 += Sigma1(words.W8) + words.W3 + Sigma0(words.W11);
                words.W11 += Sigma1(words.W9) + words.W4 + Sigma0(words.W12);
                words.W12 += Sigma1(words.W10) + words.W5 + Sigma0(words.W13);
                words.W13 += Sigma1(words.W11) + words.W6 + Sigma0(words.W14);
                words.W14 += Sigma1(words.W12) + words.W7 + Sigma0(words.W15);
                words.W15 += Sigma1(words.W13) + words.W8 + Sigma0(words.W0);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static void Round(
            uint a,
            uint b,
            uint c,
            ref uint d,
            uint e,
            uint f,
            uint g,
            ref uint h,
            uint input
        )
        {
            unchecked
            {
                uint sum1 = RotateRight(e, 6) ^ RotateRight(e, 11) ^ RotateRight(e, 25);
                uint choose = (e & f) ^ (~e & g);
                uint first = h + sum1 + choose + input;
                uint sum0 = RotateRight(a, 2) ^ RotateRight(a, 13) ^ RotateRight(a, 22);
                uint majority = (a & b) ^ (a & c) ^ (b & c);
                d += first;
                h = first + sum0 + majority;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Sigma0(uint value)
        {
            return RotateRight(value, 7) ^ RotateRight(value, 18) ^ (value >> 3);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint Sigma1(uint value)
        {
            return RotateRight(value, 17) ^ RotateRight(value, 19) ^ (value >> 10);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static uint RotateRight(uint value, int count)
        {
            return (value >> count) | (value << (32 - count));
        }

        // Indexing spans instead of these fields makes hashing about twice as slow on Unity's Mono.
        private struct Block
        {
            internal uint W0;
            internal uint W1;
            internal uint W2;
            internal uint W3;
            internal uint W4;
            internal uint W5;
            internal uint W6;
            internal uint W7;
            internal uint W8;
            internal uint W9;
            internal uint W10;
            internal uint W11;
            internal uint W12;
            internal uint W13;
            internal uint W14;
            internal uint W15;
        }

        // Separate, because IL2CPP checks in each method whether a class with static fields is initialized.
        private static class RoundConstants
        {
            internal static readonly uint[] Values =
            {
                0x428a2f98u,
                0x71374491u,
                0xb5c0fbcfu,
                0xe9b5dba5u,
                0x3956c25bu,
                0x59f111f1u,
                0x923f82a4u,
                0xab1c5ed5u,
                0xd807aa98u,
                0x12835b01u,
                0x243185beu,
                0x550c7dc3u,
                0x72be5d74u,
                0x80deb1feu,
                0x9bdc06a7u,
                0xc19bf174u,
                0xe49b69c1u,
                0xefbe4786u,
                0x0fc19dc6u,
                0x240ca1ccu,
                0x2de92c6fu,
                0x4a7484aau,
                0x5cb0a9dcu,
                0x76f988dau,
                0x983e5152u,
                0xa831c66du,
                0xb00327c8u,
                0xbf597fc7u,
                0xc6e00bf3u,
                0xd5a79147u,
                0x06ca6351u,
                0x14292967u,
                0x27b70a85u,
                0x2e1b2138u,
                0x4d2c6dfcu,
                0x53380d13u,
                0x650a7354u,
                0x766a0abbu,
                0x81c2c92eu,
                0x92722c85u,
                0xa2bfe8a1u,
                0xa81a664bu,
                0xc24b8b70u,
                0xc76c51a3u,
                0xd192e819u,
                0xd6990624u,
                0xf40e3585u,
                0x106aa070u,
                0x19a4c116u,
                0x1e376c08u,
                0x2748774cu,
                0x34b0bcb5u,
                0x391c0cb3u,
                0x4ed8aa4au,
                0x5b9cca4fu,
                0x682e6ff3u,
                0x748f82eeu,
                0x78a5636fu,
                0x84c87814u,
                0x8cc70208u,
                0x90befffau,
                0xa4506cebu,
                0xbef9a3f7u,
                0xc67178f2u,
            };
        }
    }
}
