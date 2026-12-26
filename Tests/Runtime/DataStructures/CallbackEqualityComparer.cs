// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections.Generic;

    /// <summary>Runs a callback at each comparison, as a comparer with side effects can.</summary>
    internal sealed class CallbackEqualityComparer : IEqualityComparer<int>, IComparer<int>
    {
        public Action<int> onEquals;

        /// <inheritdoc />
        public bool Equals(int left, int right)
        {
            onEquals?.Invoke(left);
            return left == right;
        }

        /// <inheritdoc />
        public int Compare(int left, int right)
        {
            onEquals?.Invoke(left);
            return left.CompareTo(right);
        }

        /// <inheritdoc />
        public int GetHashCode(int value)
        {
            return value;
        }
    }
}
