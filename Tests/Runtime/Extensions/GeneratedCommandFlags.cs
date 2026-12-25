// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Extensions
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Attributes;

    [Flags]
    [WEnumHelpers]
    internal enum GeneratedCommandFlags
    {
        [Obsolete("Reserved zero value.")]
        None = 0,

        [EnumDisplayName("Interact")]
        Talk = 1,

        [EnumDisplayName("HoldDrop")]
        Pickup = 512,
    }
}
