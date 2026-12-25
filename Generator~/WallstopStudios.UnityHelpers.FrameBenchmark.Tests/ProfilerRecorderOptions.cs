// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace Unity.Profiling
{
    using System;

    /// <summary>Stands in for the Unity recorder options.</summary>
    [Flags]
    internal enum ProfilerRecorderOptions
    {
        [Obsolete("Select a recorder option.")]
        None = 0,
        WrapAroundWhenCapacityReached = 1 << 3,
    }
}
