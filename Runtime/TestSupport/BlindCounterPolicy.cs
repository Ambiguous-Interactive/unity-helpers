// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.TestSupport
{
#if UNITY_INCLUDE_TESTS && UNITY_5_3_OR_NEWER
    using System;

    /// <summary>Chooses how a test responds when its allocation counters cannot measure the action.</summary>
    public enum BlindCounterPolicy
    {
        /// <summary>Represents an invalid, uninitialized choice.</summary>
        [Obsolete("Choose an explicit blind counter policy.")]
        None = 0,

        /// <summary>Fails the test with the measurement diagnostics.</summary>
        Fail = 1,

        /// <summary>Marks the test inconclusive.</summary>
        Inconclusive = 2,

        /// <summary>Marks the test ignored.</summary>
        Ignore = 3,

        /// <summary>Runs the action once and reports the unavailable reading through <see cref="AllocationMeasurement.CanSee"/>.</summary>
        Report = 4,
    }
#endif
}
