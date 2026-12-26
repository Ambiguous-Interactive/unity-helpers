// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.DataStructure.Adapters;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A save with one member of each kind that generated JSON code supports.</summary>
    [WJsonContract]
    public sealed partial class WJsonContractSave
    {
        /// <summary>A number.</summary>
        public int Level { get; set; }

        /// <summary>A number.</summary>
        public float Health { get; set; } = 100;

        /// <summary>A number.</summary>
        public ulong Seed { get; set; }

        /// <summary>A flag.</summary>
        public bool Finished { get; set; }

        /// <summary>Text under another name.</summary>
        [JsonPropertyName("display name")]
        public string DisplayName { get; set; }

        /// <summary>An enum.</summary>
        public WJsonContractKind Kind { get; set; }

        /// <summary>A system type.</summary>
        public Guid Id { get; set; }

        /// <summary>A system type.</summary>
        public TimeSpan Played { get; set; }

        /// <summary>Base64 text.</summary>
        public byte[] Thumbnail { get; set; }

        /// <summary>A Unity struct.</summary>
        public Vector3 Position { get; set; }

        /// <summary>A Unity struct.</summary>
        public Quaternion Rotation { get; set; }

        /// <summary>A Unity struct.</summary>
        public Color? Tint { get; set; }

        /// <summary>A Unity struct.</summary>
        public LayerMask Layers { get; set; }

        /// <summary>A Unity class.</summary>
        public AnimationCurve Curve { get; set; }

        /// <summary>A Unity class.</summary>
        public Gradient Sky { get; set; }

        /// <summary>A package struct.</summary>
        public WGuid PackageId { get; set; }

        /// <summary>A package struct.</summary>
        public FastVector3Int Cell { get; set; }

        /// <summary>A contract.</summary>
        public WJsonContractItem Equipped { get; set; }

        /// <summary>A list of contracts.</summary>
        public List<WJsonContractItem> Bag { get; set; } = new List<WJsonContractItem>();

        /// <summary>An array of Unity structs.</summary>
        public Vector2Int[] Visited { get; set; }

        /// <summary>A list of lists.</summary>
        public List<List<int>> Grid { get; set; }

        /// <summary>Written, and not read.</summary>
        public int BagSize => Bag?.Count ?? 0;

        /// <summary>Not JSON.</summary>
        [JsonIgnore]
        public object Cache { get; set; }

        /// <summary>A field.</summary>
        public string Note;

        [JsonInclude]
        private int _version = 3;

        /// <summary>The private field, for assertions.</summary>
        public int ReadVersion()
        {
            return _version;
        }
    }
}
