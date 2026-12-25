// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Flags]
    [WEnumHelpers]
    internal enum GeneratedAliasFlags
    {
        [Obsolete("Reserved zero value.")]
        None = 0,

        Stroll = 1,

        [EnumDisplayName("Go")]
        Walk = 1,

        [EnumDisplayName("Sprint")]
        Run = 1,

        Wait = 4,
    }
}
