// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System.Text.Json.Serialization;

#pragma warning disable CA1069, CA1708 // The alias and the casing are what the enum is for.
    /// <summary>An enum with an alias, a gap, a negative value and a renamed member.</summary>
    public enum JsonMood
    {
        /// <summary>The default.</summary>
        [System.Obsolete("Choose a specific JsonMood value.")]
        None = 0,

        /// <summary>A plain name.</summary>
        Calm = 1,

        /// <summary>The same value under a second name.</summary>
        Serene = 1,

        /// <summary>A negative value.</summary>
        Grim = -7,

        /// <summary>A name that needs escaping under the default encoder.</summary>
        [JsonStringEnumMemberName("très <vif>")]
        Vivid = 40,

        /// <summary>A name that differs from another one only by case.</summary>
        CALM = 41,
    }
#pragma warning restore CA1069, CA1708
}
