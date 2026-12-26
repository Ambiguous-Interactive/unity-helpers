// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Exercises generated collection writes through a single root object.</summary>
    [WJsonContract]
    public sealed partial class WJsonContractCollections
    {
        /// <summary>Enum array values at the collection depth boundary.</summary>
        public WJsonContractKind[] Kinds { get; set; }

        /// <summary>Enum list values at the same boundary.</summary>
        public List<WJsonContractKind> History { get; set; }

        /// <summary>Items whose accessors may change the list during a write.</summary>
        public List<WJsonContractProbe> Items { get; set; }
    }
}
