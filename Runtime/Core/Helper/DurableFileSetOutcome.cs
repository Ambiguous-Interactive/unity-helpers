// MIT License - Copyright (c) 2027 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    /// <summary>Reports the outcome of one participating file set exchange.</summary>
    public enum DurableFileSetOutcome
    {
        /// <summary>No exchange result was supplied.</summary>
        [Obsolete("Use a specific file set outcome.")]
        Unknown = 0,

        /// <summary>The new set committed. Report any warning and reopen without replaying it.</summary>
        Committed = 1,

        /// <summary>The directory or original contents changed. Read again and reconsider the update.</summary>
        Conflict = 2,

        /// <summary>Invalid input, cancellation or an unavailable worker prevented the exchange from starting.</summary>
        Rejected = 3,

        /// <summary>The exchange failed and recovery verified the entire original set.</summary>
        RolledBack = 4,

        /// <summary>Access or recovery failed. Preserve the directory and reopen before any decision.</summary>
        RecoveryRequired = 5,
    }
}
