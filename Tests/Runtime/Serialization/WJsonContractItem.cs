// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A struct that other contracts hold.</summary>
    [WJsonContract]
    public partial struct WJsonContractItem
    {
        /// <summary>A property.</summary>
        public WJsonContractKind Kind { get; set; }

        /// <summary>A nullable system type.</summary>
        public DateTime? Expires { get; set; }

        /// <summary>A field.</summary>
        public int Count;
    }
}
