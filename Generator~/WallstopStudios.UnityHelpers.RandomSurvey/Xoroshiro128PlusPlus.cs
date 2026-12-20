// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Adapted from xoroshiro128++ 1.0 by David Blackman and Sebastiano Vigna (2019).
// Public domain dedication and unconditional permission to use, copy, modify and distribute.
// https://prng.di.unimi.it/xoroshiro128plusplus.c

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using System.Runtime.CompilerServices;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoNotSerialized]
    internal sealed class Xoroshiro128PlusPlus : SurveyRandom
    {
        private ulong _s0;
        private ulong _s1;

        internal Xoroshiro128PlusPlus(Guid seed)
        {
            (_s0, _s1) = XoroshiroSeed(seed);
        }

        private Xoroshiro128PlusPlus(Xoroshiro128PlusPlus source)
            : base(source)
        {
            _s0 = source._s0;
            _s1 = source._s1;
        }

        public override IRandom Copy()
        {
            return new Xoroshiro128PlusPlus(this);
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
                ulong result = BitOps.RotateLeft(s0 + s1, 17) + s0;
                s1 ^= s0;
                _s0 = BitOps.RotateLeft(s0, 49) ^ s1 ^ (s1 << 21);
                _s1 = BitOps.RotateLeft(s1, 28);
                return result;
            }
        }
    }
}
