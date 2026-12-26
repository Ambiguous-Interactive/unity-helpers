// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System.Collections.Generic;
    using System.Text.Json.Serialization;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Accessors, attributes and names that decide what System.Text.Json sees.</summary>
    [WJsonContract]
    public partial class JsonAccess
    {
        /// <summary>A constant, which is never JSON.</summary>
        public const int Constant = 3;

        /// <summary>A static member, which is never JSON.</summary>
        public static int Shared { get; set; }

        /// <summary>Written and never read.</summary>
        public int Doubled => 2 * Stored;

        /// <summary>Written and never read.</summary>
        public string PrivateSet { get; private set; } = "private set";

        /// <summary>A read-only list, which stays in the JSON when read-only members do not.</summary>
        public List<int> Fixed { get; } = new List<int> { 1, 2 };

        /// <summary>A renamed member with a name that has to be escaped.</summary>
        [JsonPropertyName("sto\"red <é>")]
        public int Stored { get; set; }

        /// <summary>The empty name.</summary>
        [JsonPropertyName("")]
        public int Nameless { get; set; }

        /// <summary>A C# keyword as a name.</summary>
        public int @class { get; set; }

        /// <summary>Written last.</summary>
        [JsonPropertyOrder(5)]
        public int Last { get; set; }

        /// <summary>Written first.</summary>
        [JsonPropertyOrder(-5)]
        public int First { get; set; }

        /// <summary>Left out.</summary>
        [JsonIgnore]
        public object Ignored { get; set; }

        [JsonInclude]
        internal string Hidden { get; private set; }

        /// <summary>A read-only field.</summary>
        public readonly int Frozen = 9;

        /// <summary>A plain field.</summary>
        public string Field;

        [JsonInclude]
        private int _secret;

        private int _unseen = 4;

        /// <summary>Uses the private fields, so that the compiler does not warn about them.</summary>
        public int Sum()
        {
            return _secret + _unseen;
        }
    }
}
