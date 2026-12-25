// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Tags.Helpers
{
    using System;

    /// <summary>
    /// The optional parts of an effect that make its handler keep more state than tags need.
    /// </summary>
    public enum EffectFeature
    {
        [Obsolete("Use a specific EffectFeature value instead of None.")]
        None = 0,
        Timed = 1,
        Periodic = 2,
        Behavior = 3,
        SharedCosmetic = 4,
        InstancedCosmetic = 5,
    }
}
