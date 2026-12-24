// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;
    using System.Collections.Generic;

    /// <summary>Reports where a recovery move left a save and its sidecars.</summary>
    /// <remarks>
    /// The default value describes a refused or fully restored move: no file is away from its original name.
    /// </remarks>
    public readonly struct DurableFileRecoveryMove : IEquatable<DurableFileRecoveryMove>
    {
        /// <summary>Equality operator.</summary>
        public static bool operator ==(DurableFileRecoveryMove left, DurableFileRecoveryMove right)
        {
            return left.Equals(right);
        }

        /// <summary>Inequality operator.</summary>
        public static bool operator !=(DurableFileRecoveryMove left, DurableFileRecoveryMove right)
        {
            return !left.Equals(right);
        }

        /// <summary>Gets how many files are at their recovery names after the call.</summary>
        public int MovedCount { get; }

        /// <summary>Gets whether the call succeeded because neither the save nor any sidecar existed.</summary>
        public bool GroupWasEmpty { get; }

        /// <summary>Gets the full current paths of files a failed call could not put back, with the save first.</summary>
        /// <remarks>
        /// Empty after a success or a complete rollback. Any other file of the group is still at its original name.
        /// </remarks>
        public IReadOnlyList<string> DisplacedPaths => _displacedPaths ?? Array.Empty<string>();

        private readonly IReadOnlyList<string> _displacedPaths;

        internal DurableFileRecoveryMove(
            int movedCount,
            bool groupWasEmpty,
            string[] displacedPaths = null
        )
        {
            MovedCount = movedCount;
            GroupWasEmpty = groupWasEmpty;
            _displacedPaths = displacedPaths == null ? null : Array.AsReadOnly(displacedPaths);
        }

        /// <summary>Compares the counts and every displaced path in order.</summary>
        /// <param name="other">The result to compare with.</param>
        /// <returns>True when both results describe the same outcome.</returns>
        public bool Equals(DurableFileRecoveryMove other)
        {
            IReadOnlyList<string> paths = DisplacedPaths;
            IReadOnlyList<string> otherPaths = other.DisplacedPaths;
            int count = paths.Count;
            if (
                MovedCount != other.MovedCount
                || GroupWasEmpty != other.GroupWasEmpty
                || count != otherPaths.Count
            )
            {
                return false;
            }

            for (int index = 0; index < count; ++index)
            {
                if (!string.Equals(paths[index], otherPaths[index], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Determines whether a boxed value equals this result.</summary>
        /// <param name="obj">The boxed value to compare with.</param>
        /// <returns>True when the boxed value describes the same outcome.</returns>
        public override bool Equals(object obj)
        {
            return obj is DurableFileRecoveryMove other && Equals(other);
        }

        /// <summary>Returns a hash code for the counts and displaced paths.</summary>
        /// <returns>A hash code for this result.</returns>
        public override int GetHashCode()
        {
            int hash = Objects.HashCode(MovedCount, GroupWasEmpty);
            foreach (string path in DisplacedPaths)
            {
                hash = Objects.HashCode(hash, path);
            }

            return hash;
        }
    }
}
