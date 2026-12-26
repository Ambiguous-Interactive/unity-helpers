// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System.Collections.Generic;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Every accepted way to hold another value.</summary>
    [WJsonContract]
    public partial class JsonContainers
    {
        /// <summary>A container.</summary>
        public int? MaybeInt { get; set; }

        /// <summary>A container.</summary>
        public double? MaybeDouble { get; set; }

        /// <summary>A container.</summary>
        public JsonPoint? MaybePoint { get; set; }

        /// <summary>A container.</summary>
        public JsonPoint Point { get; set; }

        /// <summary>A container.</summary>
        public JsonLeaf Leaf { get; set; } = new JsonLeaf { Name = "default" };

        /// <summary>A container.</summary>
        public int[] Ints { get; set; }

        /// <summary>A container.</summary>
        public List<string> Texts { get; set; } = new List<string> { "a" };

        /// <summary>A container.</summary>
        public List<JsonLeaf> Leaves { get; set; }

        /// <summary>A container.</summary>
        public JsonPoint[] Points { get; set; }

        /// <summary>A container.</summary>
        public List<List<int>> Grid { get; set; }

        /// <summary>A container.</summary>
        public float?[] MaybeFloats { get; set; }

        /// <summary>A container.</summary>
        public JsonMood[] Moods { get; set; }

        /// <summary>A container.</summary>
        public byte[][] Blobs { get; set; }

        /// <summary>A container.</summary>
        public List<byte> Bytes;
    }
}
