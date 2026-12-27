// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tags
{
    using System;
    using Core.Helper;

    // Counts still belong to a detached handle until its removal loop reaches that tag.
    internal struct TagCount : IEquatable<TagCount>
    {
        internal uint total;
        internal uint tracked;

        internal TagCount(uint total, uint tracked)
        {
            this.total = total;
            this.tracked = tracked;
        }

        public bool Equals(TagCount other)
        {
            return total == other.total && tracked == other.tracked;
        }

        public override bool Equals(object obj)
        {
            return obj is TagCount other && Equals(other);
        }

        public override int GetHashCode()
        {
            return Objects.HashCode(total, tracked);
        }
    }
}
