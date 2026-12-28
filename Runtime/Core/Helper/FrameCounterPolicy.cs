// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Core.Helper
{
    using System;

    /// <summary>Chooses which profiler readings enter a <see cref="FrameBenchmarkReport"/> after warm-up.</summary>
    public enum FrameCounterPolicy
    {
        /// <summary>Uses the default policy, <see cref="Latest"/>.</summary>
        [Obsolete("Choose Latest or FreshOnly.")]
        Unknown = 0,

        /// <summary>Keep the latest valid reading on every call, including repeated reads.</summary>
        Latest = 1,

        /// <summary>Keep only new readings from this window, as returned by <see cref="FrameBenchmark.TrySample"/>.</summary>
        FreshOnly = 2,
    }
}
