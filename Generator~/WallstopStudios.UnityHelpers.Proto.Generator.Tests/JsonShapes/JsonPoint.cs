// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Proto.Generator.Tests
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A struct that mixes a field, a property and a nested nullable.</summary>
    [WJsonContract]
    public partial struct JsonPoint : IEquatable<JsonPoint>
    {
        /// <summary>A property, which comes before the fields in the JSON.</summary>
        public JsonMood? Mood { get; set; }

        /// <summary>A field.</summary>
        public int x;

        /// <summary>A field.</summary>
        public float y;

        /// <inheritdoc />
        public bool Equals(JsonPoint other)
        {
            return Mood == other.Mood && x == other.x && y.Equals(other.y);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is JsonPoint other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Mood, x, y);
        }
    }
}
