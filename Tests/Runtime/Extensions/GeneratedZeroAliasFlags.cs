// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Flags]
    [WEnumHelpers]
    internal enum GeneratedZeroAliasFlags
    {
        [Obsolete("Reserved zero value.")]
        None = 0,

        [Obsolete("Reserved zero value.")]
        No = 0,

        First = 1,
        Second = 2,
    }
}
