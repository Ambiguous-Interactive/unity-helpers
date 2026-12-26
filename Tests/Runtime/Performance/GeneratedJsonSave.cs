// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Performance
{
    using System;
    using System.Collections.Generic;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Ten members shaped like a real save.</summary>
    [WJsonContract]
    public sealed partial class GeneratedJsonSave
    {
        /// <summary>A number.</summary>
        public int Level { get; set; }

        /// <summary>A number.</summary>
        public float Health { get; set; }

        /// <summary>A flag.</summary>
        public bool TutorialComplete { get; set; }

        /// <summary>Text.</summary>
        public string DisplayName { get; set; }

        /// <summary>An enum.</summary>
        public DayOfWeek Day { get; set; }

        /// <summary>A Unity struct.</summary>
        public Vector3 Position { get; set; }

        /// <summary>The part that makes a save large.</summary>
        public List<int> UnlockedAbilities { get; set; }

        /// <summary>A number.</summary>
        public long PlayTimeSeconds { get; set; }

        /// <summary>A number.</summary>
        public int Currency { get; set; }

        /// <summary>A nested object.</summary>
        public GeneratedJsonItem Equipped { get; set; }
    }
}
