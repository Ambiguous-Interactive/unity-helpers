// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;
    using System.Collections.Generic;

    /// <summary>
    /// Compares entries by name without a null check, as many handwritten comparers do.
    /// </summary>
    public sealed class NameOnlyComparer : IEqualityComparer<SavedEntry>
    {
        /// <summary>How many hash codes a collection asked for.</summary>
        public int HashCount { get; private set; }

        /// <inheritdoc />
        public bool Equals(SavedEntry left, SavedEntry right)
        {
            return string.Equals(left.Name, right.Name, StringComparison.Ordinal);
        }

        /// <inheritdoc />
        public int GetHashCode(SavedEntry entry)
        {
            ++HashCount;
            return StringComparer.Ordinal.GetHashCode(entry.Name);
        }
    }
}
