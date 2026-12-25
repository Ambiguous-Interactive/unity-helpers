// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Pool.TestTypes
{
    using System;

    /// <summary>Names the global pool registry operation a test runs.</summary>
    public enum PoolRegistryPass
    {
        [Obsolete("Choose a registry operation.")]
        None = 0,
        Maintenance = 1,
        Budget = 2,
        PurgeAll = 3,
        ForceFullPurgeAll = 4,
    }
}
