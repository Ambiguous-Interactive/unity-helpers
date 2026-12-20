// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Adapted from xoroshiro128** 1.0 by David Blackman and Sebastiano Vigna (2018).
// Public domain dedication and unconditional permission to use, copy, modify and distribute.
// https://prng.di.unimi.it/xoroshiro128starstar.c

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using System.Runtime.CompilerServices;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoNotSerialized]
    internal sealed class Xoroshiro128StarStar : SurveyRandom
    {
        private ulong _s0;
        private ulong _s1;

        internal Xoroshiro128StarStar(Guid seed)
        {
            (_s0, _s1) = XoroshiroSeed(seed);
        }

        private Xoroshiro128StarStar(Xoroshiro128StarStar source)
            : base(source)
        {
            _s0 = source._s0;
            _s1 = source._s1;
        }

        public override IRandom Copy()
        {
            return new Xoroshiro128StarStar(this);
        }

        public override uint NextUint()
        {
            return (uint)(NextUlong() >> 32);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override ulong NextUlong()
        {
            unchecked
            {
                ulong s0 = _s0;
                ulong s1 = _s1;
                ulong result = BitOps.RotateLeft(s0 * 5UL, 7) * 9UL;
                s1 ^= s0;
                _s0 = BitOps.RotateLeft(s0, 24) ^ s1 ^ (s1 << 16);
                _s1 = BitOps.RotateLeft(s1, 37);
                return result;
            }
        }
    }
}
