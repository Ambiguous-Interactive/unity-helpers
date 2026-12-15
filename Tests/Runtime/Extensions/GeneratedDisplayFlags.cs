// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Flags]
    [WEnumHelpers]
    internal enum GeneratedDisplayFlags
    {
        [Obsolete("Reserved zero value.")]
        None = 0,

        [EnumDisplayName("Alpha")]
        First = 1,

        [EnumDisplayName("Beta")]
        Second = 2,

        Third = 4,
    }
}
