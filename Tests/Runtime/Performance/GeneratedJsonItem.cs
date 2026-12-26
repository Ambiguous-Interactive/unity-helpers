// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Performance
{
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>The nested object of the measured save.</summary>
    [WJsonContract]
    public sealed partial class GeneratedJsonItem
    {
        /// <summary>The item.</summary>
        public string ItemId { get; set; }

        /// <summary>How many there are.</summary>
        public int Quantity { get; set; }

        /// <summary>The wear.</summary>
        public float Durability { get; set; }
    }
}
