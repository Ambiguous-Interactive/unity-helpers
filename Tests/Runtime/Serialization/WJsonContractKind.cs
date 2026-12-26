// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    /// <summary>An enum that no other test uses, so that nothing else compiles its JSON code.</summary>
    public enum WJsonContractKind
    {
        /// <summary>The default.</summary>
        [System.Obsolete("Choose a specific WJsonContractKind value.")]
        None = 0,

        /// <summary>A plain value.</summary>
        Frost = 1,

        /// <summary>A negative value.</summary>
        Cursed = -2,
    }
}
