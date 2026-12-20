// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.RandomSurvey
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Random;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopProto;

    [WProtoNotSerialized]
    internal abstract class SurveyRandom : AbstractRandom
    {
        public sealed override RandomState InternalState =>
            throw new NotSupportedException(
                "These host candidates have no save format. Use Copy for replay."
            );

        protected SurveyRandom() { }

        protected SurveyRandom(SurveyRandom source)
        {
            // The base constructor allocates private GUID scratch for each independent stream.
            _cachedGaussian = source._cachedGaussian;
            _bitBuffer = source._bitBuffer;
            _bitCount = source._bitCount;
            _byteBuffer = source._byteBuffer;
            _byteCount = source._byteCount;
        }

        protected static (ulong, ulong) XoroshiroSeed(Guid seed)
        {
            (ulong a, ulong b) = RandomUtilities.GuidToUInt64Pair(seed);
            return (a | b) == 0 ? (0x9E3779B97F4A7C15UL, 0xD1B54A32D192ED03UL) : (a, b);
        }
    }
}
