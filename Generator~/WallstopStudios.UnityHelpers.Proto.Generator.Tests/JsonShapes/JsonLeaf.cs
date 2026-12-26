// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A leaf class.</summary>
    [WJsonContract]
    public partial class JsonLeaf
    {
        /// <summary>A name.</summary>
        public string Name { get; set; }

        /// <summary>A number with an initializer that a missing member has to keep.</summary>
        public int Weight = 12;
    }
}
