// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.DataStructures
{
    using System;

    /// <summary>The order in which a test removes entries.</summary>
    public enum RemovalOrder
    {
        [Obsolete("Choose an order.")]
        None = 0,
        NewestFirst = 1,
        OldestFirst = 2,
        Scattered = 3,
        Together = 4,
    }
}
