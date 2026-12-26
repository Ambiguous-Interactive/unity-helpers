// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson
{
    using System;
    using System.ComponentModel;

    /// <summary>Describes one JSON member of a generated codec.</summary>
    [Flags]
    [EditorBrowsable(EditorBrowsableState.Never)]
    public enum WJsonMemberTraits
    {
        // None represents an empty set of flags, so it remains available without an obsolete warning.
        /// <summary>A property that can be read and written.</summary>
        None = 0,

        /// <summary>The member is a field.</summary>
        Field = 1 << 0,

        /// <summary>The member has no setter that System.Text.Json would call.</summary>
        ReadOnly = 1 << 1,

        /// <summary>The member is an array or a list.</summary>
        Collection = 1 << 2,

        /// <summary>The member carries <c>[JsonInclude]</c>.</summary>
        Included = 1 << 3,

        /// <summary>The member carries <c>[JsonIgnore]</c>; only its name matters.</summary>
        Ignored = 1 << 4,
    }
}
