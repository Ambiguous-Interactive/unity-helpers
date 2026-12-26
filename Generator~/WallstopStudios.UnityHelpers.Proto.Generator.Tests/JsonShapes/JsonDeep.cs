// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A chain, each link one level deeper, so that a small depth limit cuts it.</summary>
    [WJsonContract]
    public partial class JsonDeep
    {
        /// <summary>The next level.</summary>
        public JsonContainers Containers { get; set; }

        /// <summary>A list of the next level.</summary>
        public List<JsonAccess> Accesses { get; set; }

        /// <summary>A struct outside a list.</summary>
        public JsonPoint Origin { get; set; }

        /// <summary>A type with no members.</summary>
        public JsonNothing Nothing { get; set; }
    }
}
