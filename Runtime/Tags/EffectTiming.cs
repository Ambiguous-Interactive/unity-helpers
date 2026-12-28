// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using Core.Helper;

    // A deadline written by a nested refresh can have the same time but a different owner.
    internal readonly struct EffectTiming : IEquatable<EffectTiming>
    {
        internal readonly float startTime;
        internal readonly float duration;
        internal readonly bool hasOverride;
        internal readonly long refresh;

        internal EffectTiming(float startTime, float duration, bool hasOverride, long refresh)
        {
            this.startTime = startTime;
            this.duration = duration;
            this.hasOverride = hasOverride;
            this.refresh = refresh;
        }

        public bool Equals(EffectTiming other)
        {
            return startTime.Equals(other.startTime)
                && duration.Equals(other.duration)
                && hasOverride == other.hasOverride
                && refresh == other.refresh;
        }

        public override bool Equals(object obj)
        {
            return obj is EffectTiming other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Objects.HashCode(startTime, duration, hasOverride, refresh);
        }
    }
}
