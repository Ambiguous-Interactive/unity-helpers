// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using System.Text.Json.Serialization;
    using UnityEngine;
    using WallstopStudios.UnityHelpers.Core.Helper;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>Player copy of the optional JSON demo contract.</summary>
    /// <remarks>JsonRouteInventoryTests compares the declarations.</remarks>
    [Serializable]
    [WJsonContract]
    public partial struct WJsonSampleSave : IEquatable<WJsonSampleSave>
    {
#pragma warning disable WPROTO028 // This test matches the JSON demo.
        [JsonInclude]
        public Vector3 position;

        [JsonInclude]
        public Quaternion rotation;

        [JsonInclude]
        public Color color;

        [JsonInclude]
        public Rect screenRect;
#pragma warning restore WPROTO028

        /// <summary>Compares the saved values.</summary>
        public bool Equals(WJsonSampleSave other)
        {
            return position.Equals(other.position)
                && rotation.Equals(other.rotation)
                && color.Equals(other.color)
                && screenRect.Equals(other.screenRect);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is WJsonSampleSave other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Objects.HashCode(position, rotation, color, screenRect);
        }
    }
}
