// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE
//
// Adapted from xoshiro128++ 1.0 by David Blackman and Sebastiano Vigna (2019).
// Public domain dedication and unconditional permission to use, copy, modify and distribute.
// https://prng.di.unimi.it/xoshiro128plusplus.c

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoNotSerialized]
    internal sealed class Xoshiro128PlusPlus : SurveyRandom
    {
        private uint _s0;
        private uint _s1;
        private uint _s2;
        private uint _s3;

        internal Xoshiro128PlusPlus(Guid seed)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(seed);
            if ((a | b) == 0)
            {
                a = 0x9E3779B9243F6A88UL;
                b = 0xB7E1516285A308D3UL;
            }

            _s0 = (uint)(a >> 32);
            _s1 = unchecked((uint)a);
            _s2 = (uint)(b >> 32);
            _s3 = unchecked((uint)b);
        }

        private Xoshiro128PlusPlus(Xoshiro128PlusPlus source)
            : base(source)
        {
            _s0 = source._s0;
            _s1 = source._s1;
            _s2 = source._s2;
            _s3 = source._s3;
        }

        public override IRandom Copy()
        {
            return new Xoshiro128PlusPlus(this);
        }

        public override uint NextUint()
        {
            unchecked
            {
                uint result = BitOps.RotateLeft(_s0 + _s3, 7) + _s0;
                uint t = _s1 << 9;
                _s2 ^= _s0;
                _s3 ^= _s1;
                _s1 ^= _s2;
                _s0 ^= _s3;
                _s2 ^= t;
                _s3 = BitOps.RotateLeft(_s3, 11);
                return result;
            }
        }

        public override ulong NextUlong()
        {
            return ((ulong)NextUint() << 32) | NextUint();
        }
    }
}
