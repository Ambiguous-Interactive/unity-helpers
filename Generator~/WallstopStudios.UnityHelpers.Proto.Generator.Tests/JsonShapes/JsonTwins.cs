// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

#pragma warning disable CA1708 // Two names that differ only by case are what the type is for.
    /// <summary>Two members whose names differ only by case.</summary>
    [WJsonContract]
    public partial class JsonTwins
    {
        /// <summary>The first.</summary>
        public int Twin { get; set; }

        /// <summary>The second.</summary>
        public int TWIN { get; set; }
    }
#pragma warning restore CA1708
}
