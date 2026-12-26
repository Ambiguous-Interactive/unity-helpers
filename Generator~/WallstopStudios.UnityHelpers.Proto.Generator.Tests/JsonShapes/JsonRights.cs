// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;

    /// <summary>A flags enum over the widest unsigned type.</summary>
    [Flags]
    public enum JsonRights : ulong
    {
        // None represents an empty set of flags, so it remains available without an obsolete warning.
        /// <summary>Nothing.</summary>
        None = 0,

        /// <summary>The lowest bit.</summary>
        Read = 1,

        /// <summary>The second bit.</summary>
        Write = 2,

        /// <summary>A named combination.</summary>
        Both = Read | Write,

        /// <summary>The highest bit.</summary>
        Top = 1UL << 63,
    }
}
