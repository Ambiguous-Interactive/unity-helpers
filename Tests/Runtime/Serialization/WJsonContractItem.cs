// MIT License - Copyright (c) 2026 wallstop
// Full license text: https://github.com/wallstop/unity-helpers/blob/main/LICENSE

namespace WallstopStudios.UnityHelpers.Tests.Runtime.Serialization
{
    using System;
    using WallstopStudios.UnityHelpers.Core.Serialization.WallstopJson;

    /// <summary>A struct that other contracts hold.</summary>
    [WJsonContract]
    public partial struct WJsonContractItem : IEquatable<WJsonContractItem>
    {
        /// <summary>A property.</summary>
        public WJsonContractKind Kind { get; set; }

        /// <summary>A nullable system type.</summary>
        public DateTime? Expires { get; set; }

        /// <summary>A field.</summary>
        public int Count;

        /// <inheritdoc />
        public bool Equals(WJsonContractItem other)
        {
            return Kind == other.Kind && Expires == other.Expires && Count.Equals(other.Count);
        }

        /// <inheritdoc />
        public override bool Equals(object obj)
        {
            return obj is WJsonContractItem other && Equals(other);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return HashCode.Combine(Kind, Expires, Count);
        }
    }
}
