// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Adapted from xoshiro256++ 1.0 by David Blackman and Sebastiano Vigna (2019).
// Public domain dedication and unconditional permission to use, copy, modify and distribute.
// https://prng.di.unimi.it/xoshiro256plusplus.c

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using System.Runtime.CompilerServices;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoNotSerialized]
    internal sealed class Xoshiro256PlusPlus : SurveyRandom
    {
        private ulong _s0;
        private ulong _s1;
        private ulong _s2;
        private ulong _s3;

        internal Xoshiro256PlusPlus(Guid seed)
        {
            (_s0, _s1) = RandomUtilities.GuidToUInt64Pair(seed);
            _s2 = RandomSeeds.Mix64(unchecked(_s0 + 0x9E3779B97F4A7C15UL));
            _s3 = RandomSeeds.Mix64(unchecked(_s1 + 0x9E3779B97F4A7C15UL));
        }

        private Xoshiro256PlusPlus(Xoshiro256PlusPlus source)
            : base(source)
        {
            _s0 = source._s0;
            _s1 = source._s1;
            _s2 = source._s2;
            _s3 = source._s3;
        }

        public override IRandom Copy()
        {
            return new Xoshiro256PlusPlus(this);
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
                ulong result = BitOps.RotateLeft(_s0 + _s3, 23) + _s0;
                ulong t = _s1 << 17;
                _s2 ^= _s0;
                _s3 ^= _s1;
                _s1 ^= _s2;
                _s0 ^= _s3;
                _s2 ^= t;
                _s3 = BitOps.RotateLeft(_s3, 45);
                return result;
            }
        }
    }
}
